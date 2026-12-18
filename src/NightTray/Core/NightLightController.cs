using System.Diagnostics;
using Timer = System.Threading.Timer;

namespace NightTray.Core;

/// <summary>
/// Serializes Night Light operations for the tray application. UI changes and external refreshes
/// run on a dedicated worker thread so a preview hold never blocks the message loop and external
/// reads cannot overwrite newer user writes. A continuous adjustment (mouse drag, keyboard, or
/// wheel) keeps preview on and clears it shortly after input goes quiet; an explicit finish clears
/// it immediately. External changes, from Windows Settings or Quick Settings, are observed through
/// registry notifications plus a slow safety poll.
/// </summary>
public sealed class NightLightController : IDisposable
{
    private const string UnsupportedMessage = "Night light isn't available on this PC.";

    private const double DefaultDebounceMilliseconds = 450;
    private const double DefaultPreviewHoldMilliseconds = 65;
    private const double ExternalQuietMilliseconds = 180;
    private const int DefaultHealthyPollMilliseconds = 30_000;
    private const int DefaultFallbackPollMilliseconds = 2_000;
    private const int DefaultRecoveryPollMilliseconds = 20_000;
    private const int DefaultPreviewRetryDelayMilliseconds = 250;
    private const int MaxPreviewCleanupRetries = 3;

    private readonly NightLightHandle _handle;
    private readonly SynchronizationContext? _syncContext;
    private readonly Action<ulong, ulong>? _persistFloors;
    private readonly bool _observeRegistry;
    private readonly Func<Action, Action, IDisposable> _watcherFactory;
    private readonly long _debounceTicks;
    private readonly long _previewHoldTicks;
    private readonly long _quietTicks;
    private readonly int _healthyPollMs;
    private readonly int _fallbackPollMs;
    private readonly int _recoveryPollMs;
    private readonly int _previewRetryDelayMs;

    private readonly object _stateGate = new();
    private NightLightSnapshot _snapshot = NightLightSnapshot.Unsupported;
    private string? _lastError;
    private volatile bool _supported;

    private readonly object _adjustGate = new();
    private bool _adjustmentRequested;
    private long _lastAdjustmentInputTicks;

    private readonly object _watcherGate = new();
    private IDisposable? _watcher;
    private readonly Timer? _pollTimer;

    private readonly object _queueGate = new();
    private readonly Queue<Action?> _queue = new();
    private readonly AutoResetEvent _workAvailable = new(false);
    private readonly Thread _worker;
    private volatile bool _disposed;

    // Worker-only state: mutated and read exclusively on _worker after construction.
    private bool _workerAdjustmentStarted;
    private bool _workerOwnsPreview;
    private long _workerPreviewGeneration;
    private int _workerPreviewRetryCount;
    private long _workerPreviewStartTicks;

    private long _lastOwnWriteTicks;
    private readonly Timer _debounceTimer;
    private readonly Timer _resyncTimer;
    private readonly Timer _previewRetryTimer;
    private int _resyncPending;
    private int _externalRefreshQueued;
    private long _pendingRetryGeneration;

    public NightLightController(
        NightLightHandle handle,
        Action<ulong, ulong>? persistFloors = null,
        bool observeRegistry = false,
        SynchronizationContext? syncContext = null,
        TimeSpan? adjustmentDebounce = null,
        TimeSpan? previewHold = null,
        TimeSpan? healthyPollInterval = null,
        TimeSpan? fallbackPollInterval = null,
        TimeSpan? recoveryPollInterval = null,
        TimeSpan? previewRetryDelay = null)
        : this(
            handle,
            persistFloors,
            observeRegistry,
            syncContext,
            adjustmentDebounce,
            previewHold,
            healthyPollInterval,
            fallbackPollInterval,
            recoveryPollInterval,
            previewRetryDelay,
            watcherFactory: null)
    {
    }

    internal NightLightController(
        NightLightHandle handle,
        Action<ulong, ulong>? persistFloors,
        bool observeRegistry,
        SynchronizationContext? syncContext,
        TimeSpan? adjustmentDebounce,
        TimeSpan? previewHold,
        TimeSpan? healthyPollInterval,
        TimeSpan? fallbackPollInterval,
        TimeSpan? recoveryPollInterval,
        TimeSpan? previewRetryDelay,
        Func<Action, Action, IDisposable>? watcherFactory)
    {
        _handle = handle ?? throw new ArgumentNullException(nameof(handle));
        _persistFloors = persistFloors;
        _observeRegistry = observeRegistry;
        _syncContext = syncContext;
        _watcherFactory = watcherFactory ?? ((onChanged, onFailed) => new RegistryWatcher(onChanged, onFailed));

        TimeSpan debounce = adjustmentDebounce ?? TimeSpan.FromMilliseconds(DefaultDebounceMilliseconds);
        TimeSpan hold = previewHold ?? TimeSpan.FromMilliseconds(DefaultPreviewHoldMilliseconds);
        _debounceTicks = ToStopwatchTicks(debounce);
        _previewHoldTicks = ToStopwatchTicks(hold);
        _quietTicks = ToStopwatchTicks(TimeSpan.FromMilliseconds(ExternalQuietMilliseconds));
        _healthyPollMs = ToTimerMilliseconds(healthyPollInterval, DefaultHealthyPollMilliseconds);
        _fallbackPollMs = ToTimerMilliseconds(fallbackPollInterval, DefaultFallbackPollMilliseconds);
        _recoveryPollMs = ToTimerMilliseconds(recoveryPollInterval, DefaultRecoveryPollMilliseconds);
        _previewRetryDelayMs = ToTimerMilliseconds(previewRetryDelay, DefaultPreviewRetryDelayMilliseconds);

        string? startupError = null;
        try
        {
            var initial = _handle.ReadSnapshot();
            if (initial.Supported)
            {
                if (initial.Previewing)
                {
                    // A previous instance may have exited mid-preview. Never leave a hidden tint active.
                    if (_handle.EndPreviewIfNeeded())
                    {
                        Interlocked.Exchange(ref _lastOwnWriteTicks, Stopwatch.GetTimestamp());
                        PersistFloors();
                    }

                    initial = _handle.ReadSnapshot();
                }

                _snapshot = initial;
                _supported = initial.Supported;
                if (!initial.Supported)
                {
                    startupError = UnsupportedMessage;
                }
            }
            else
            {
                _snapshot = initial;
                _supported = false;
                startupError = UnsupportedMessage;
            }
        }
        catch (NightLightException ex) when (ex.Kind is NightLightErrorKind.NotFound or NightLightErrorKind.Unsupported)
        {
            _snapshot = NightLightSnapshot.Unsupported;
            _supported = false;
            startupError = UnsupportedMessage;
        }
        catch (NightLightException ex)
        {
            _snapshot = NightLightSnapshot.Unsupported;
            _supported = false;
            startupError = Describe(ex);
        }
        catch (Exception ex)
        {
            _snapshot = NightLightSnapshot.Unsupported;
            _supported = false;
            startupError = Describe(ex);
        }

        _lastError = startupError;

        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "NightTray.Worker",
        };
        _worker.Start();

        _debounceTimer = new Timer(OnAdjustmentDebounce, null, Timeout.Infinite, Timeout.Infinite);
        _resyncTimer = new Timer(OnResyncTimer, null, Timeout.Infinite, Timeout.Infinite);
        _previewRetryTimer = new Timer(OnPreviewRetryTimer, null, Timeout.Infinite, Timeout.Infinite);

        if (_observeRegistry)
        {
            _pollTimer = new Timer(_ => HandleExternalSignal(), null, Timeout.Infinite, Timeout.Infinite);
            if (_supported)
            {
                EnsureWatcherAndPollForSupported();
            }
            else
            {
                SetPollInterval(_recoveryPollMs);
            }
        }
    }

    public event Action<NightLightSnapshot>? SnapshotChanged;

    public event Action<string?>? ErrorChanged;

    public NightLightSnapshot CurrentSnapshot
    {
        get
        {
            lock (_stateGate)
            {
                return _snapshot;
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_stateGate)
            {
                return _lastError;
            }
        }
    }

    public bool IsSupported => _supported;

    /// <summary>Turns Night Light on or off and clears any active preview owned by this controller.</summary>
    public Task SetActiveAsync(bool active)
    {
        lock (_adjustGate)
        {
            CancelAdjustmentLocked();
            return QueueOperation(() => SetActiveCore(active));
        }
    }

    public Task ToggleAsync()
    {
        lock (_adjustGate)
        {
            CancelAdjustmentLocked();
            return QueueOperation(ToggleCore);
        }
    }

    /// <summary>
    /// Starts or continues a continuous strength adjustment. The first successful call of a gesture
    /// makes Night Light active if needed and turns preview on; later calls update the temperature
    /// with preview still on. Preview ends automatically after the debounce interval without input,
    /// unless <see cref="FinishAdjustmentNowAsync"/> is called first.
    /// </summary>
    public Task BeginOrContinueAdjustmentAsync(int percent)
    {
        int kelvin = StrengthMapping.KelvinFromStrength(percent);

        lock (_adjustGate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            _adjustmentRequested = true;
            _lastAdjustmentInputTicks = Stopwatch.GetTimestamp();

            Task task = QueueOperation(() => ApplyAdjustmentStepCore(kelvin));

            int delay = Math.Max(1, (int)Math.Ceiling(TicksToMilliseconds(_debounceTicks)));
            _debounceTimer.Change(delay, Timeout.Infinite);
            return task;
        }
    }

    /// <summary>Finishes an adjustment immediately, as releasing the mouse does.</summary>
    public Task FinishAdjustmentNowAsync()
    {
        lock (_adjustGate)
        {
            _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (_disposed || !_adjustmentRequested)
            {
                return Task.CompletedTask;
            }

            _adjustmentRequested = false;
            _lastAdjustmentInputTicks = 0;
            return QueueOperation(EndAdjustmentCore);
        }
    }

    public Task AdjustByAsync(int deltaPercent)
    {
        if (deltaPercent == 0)
        {
            return Task.CompletedTask;
        }

        lock (_adjustGate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            _adjustmentRequested = true;
            _lastAdjustmentInputTicks = Stopwatch.GetTimestamp();

            Task task = QueueOperation(() =>
            {
                if (!EnsureSupported())
                {
                    return false;
                }

                int current;
                if (!_workerAdjustmentStarted)
                {
                    // Starting a new relative gesture: read authoritative settings/state so recent
                    // external changes made before a watcher refresh are never overwritten.
                    var authoritative = _handle.ReadSnapshot();
                    if (!authoritative.Supported)
                    {
                        HandleBecameUnusable(authoritative);
                        return false;
                    }

                    PublishSnapshot(authoritative);
                    current = authoritative.StrengthPercent;
                }
                else
                {
                    current = CurrentSnapshot.StrengthPercent;
                }

                int target = Math.Clamp(
                    current + deltaPercent,
                    StrengthMapping.MinimumStrength,
                    StrengthMapping.MaximumStrength);
                if (target == current)
                {
                    return false;
                }

                return ApplyAdjustmentStepCore(StrengthMapping.KelvinFromStrength(target));
            });

            int delay = Math.Max(1, (int)Math.Ceiling(TicksToMilliseconds(_debounceTicks)));
            _debounceTimer.Change(delay, Timeout.Infinite);
            return task;
        }
    }

    /// <summary>Requests an immediate serialized refresh from the backing store.</summary>
    public Task RefreshNowAsync()
    {
        return QueueOperation(() =>
        {
            RefreshExternalCore(ignoreQuietWindow: true);
            return false; // RefreshExternalCore manages error state itself.
        }, reportErrors: false);
    }

    public void Dispose()
    {
        lock (_queueGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queue.Enqueue(null);
            _workAvailable.Set();
        }

        // Do not dispose the debounce, resync, and retry timers: their callbacks may already be
        // running and can safely observe _disposed before touching them again.
        _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        _resyncTimer.Change(Timeout.Infinite, Timeout.Infinite);
        _previewRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);

        IDisposable? watcherToDispose;
        lock (_watcherGate)
        {
            _pollTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _pollTimer?.Dispose();
            watcherToDispose = _watcher;
            _watcher = null;
        }

        watcherToDispose?.Dispose();

        lock (_adjustGate)
        {
            _adjustmentRequested = false;
            _lastAdjustmentInputTicks = 0;
        }

        bool workerExited = !_worker.IsAlive ||
                            _worker == Thread.CurrentThread ||
                            _worker.Join(TimeSpan.FromSeconds(2));
        if (!workerExited)
        {
            // Do not race final registry cleanup or dispose _workAvailable while the worker thread
            // is still active; startup on the next launch will clear any leftover preview.
            return;
        }

        // Normal exit must not leave a preview tint behind if it happened during an adjustment.
        if (_supported)
        {
            try
            {
                _handle.EndPreviewIfNeeded();
            }
            catch
            {
                // Next startup performs the same cleanup.
            }
        }

        // Persist any timestamps written during this run (including mid-adjustment writes).
        PersistFloors();

        _workAvailable.Dispose();
    }

    private bool ApplyAdjustmentStepCore(int kelvin)
    {
        if (!EnsureSupported())
        {
            return false;
        }

        // Always verify usability before writing so mid-gesture availability loss cannot perform
        // another settings write or leave worker gesture state inconsistent.
        var state = _handle.ReadState();
        if (!state.IsUsable)
        {
            HandleBecameUnusable();
            return false;
        }

        if (!_workerAdjustmentStarted)
        {
            bool activated = false;
            if (!state.IsActive)
            {
                _handle.SetActive(true);
                activated = true;
            }

            try
            {
                _handle.PreviewTemperature(kelvin);
            }
            catch
            {
                if (activated)
                {
                    MarkOwnWrite();
                    PersistFloors();
                }

                throw;
            }

            _workerAdjustmentStarted = true;
            _workerOwnsPreview = true;
            _workerPreviewGeneration++;
            _workerPreviewRetryCount = 0;
            _workerPreviewStartTicks = Stopwatch.GetTimestamp();
            _previewRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);

            MarkOwnWrite();
            PersistFloors();
            var firstSnapshot = _handle.ReadSnapshot();
            if (!firstSnapshot.Supported)
            {
                HandleBecameUnusable(firstSnapshot);
                return false;
            }

            PublishSnapshot(firstSnapshot);
            return true;
        }

        _handle.PreviewTemperature(kelvin);
        _workerOwnsPreview = true;
        _workerPreviewGeneration++;
        _workerPreviewRetryCount = 0;
        _previewRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);

        MarkOwnWrite();
        var updated = _handle.ReadSnapshot();
        if (!updated.Supported)
        {
            HandleBecameUnusable(updated);
            return false;
        }

        PublishSnapshot(updated);
        return true;
    }

    private bool EndAdjustmentCore()
    {
        if (!EnsureSupported())
        {
            return false;
        }

        if (!_workerAdjustmentStarted && !_workerOwnsPreview)
        {
            // No gesture or owned preview existed; do not clear an unrelated error.
            return false;
        }

        if (_workerPreviewStartTicks != 0)
        {
            long elapsed = Stopwatch.GetTimestamp() - _workerPreviewStartTicks;
            if (elapsed < _previewHoldTicks)
            {
                double remainingMs = TicksToMilliseconds(_previewHoldTicks - elapsed);
                if (remainingMs > 0)
                {
                    Thread.Sleep((int)Math.Ceiling(remainingMs));
                }
            }
        }

        try
        {
            bool wrote = _handle.EndPreviewIfNeeded();
            ClearWorkerPreviewOwnership();

            if (wrote)
            {
                MarkOwnWrite();
            }

            var latest = _handle.ReadSnapshot();
            if (!latest.Supported)
            {
                HandleBecameUnusable(latest);
                return false;
            }

            PublishSnapshot(latest);
            PersistFloors();
            return true;
        }
        catch
        {
            _workerAdjustmentStarted = false;
            if (_workerOwnsPreview)
            {
                SchedulePreviewCleanupRetry(_workerPreviewGeneration);
            }

            throw;
        }
    }

    private bool ToggleCore()
    {
        if (!EnsureSupported())
        {
            return false;
        }

        StateRecord state;
        try
        {
            state = _handle.ReadState();
        }
        catch
        {
            // ToggleAsync already cancelled debounce; never strand an owned preview if ReadState fails.
            CleanupOwnedPreviewBestEffort();
            throw;
        }

        if (!state.IsUsable)
        {
            HandleBecameUnusable();
            return false;
        }

        return SetActiveCore(!state.IsActive);
    }

    private bool SetActiveCore(bool active)
    {
        if (!EnsureSupported())
        {
            return false;
        }

        bool shouldClearPreview = !active || _workerAdjustmentStarted || _workerOwnsPreview;
        bool anyWrote = false;
        Exception? firstError = null;

        try
        {
            anyWrote |= _handle.SetActive(active);
        }
        catch (NightLightException ex) when (ex.Kind == NightLightErrorKind.Unsupported)
        {
            HandleBecameUnusable();
            return false;
        }
        catch (Exception ex)
        {
            firstError = ex;
        }

        if (shouldClearPreview)
        {
            try
            {
                bool previewCleared = _handle.EndPreviewIfNeeded();
                anyWrote |= previewCleared;
                ClearWorkerPreviewOwnership();
            }
            catch (Exception ex)
            {
                firstError ??= ex;
                _workerAdjustmentStarted = false;
                if (_workerOwnsPreview)
                {
                    SchedulePreviewCleanupRetry(_workerPreviewGeneration);
                }
            }
        }

        if (anyWrote)
        {
            MarkOwnWrite();
            PersistFloors();
        }

        if (firstError is not null)
        {
            throw firstError;
        }

        if (anyWrote || shouldClearPreview)
        {
            var latest = _handle.ReadSnapshot();
            if (!latest.Supported)
            {
                HandleBecameUnusable(latest);
                return false;
            }

            PublishSnapshot(latest);
        }

        return true;
    }

    private void CleanupOwnedPreviewBestEffort()
    {
        if (!_workerAdjustmentStarted && !_workerOwnsPreview)
        {
            return;
        }

        try
        {
            bool wrote = _handle.EndPreviewIfNeeded();
            ClearWorkerPreviewOwnership();
            if (wrote)
            {
                MarkOwnWrite();
                PersistFloors();
            }
        }
        catch
        {
            _workerAdjustmentStarted = false;
            if (_workerOwnsPreview)
            {
                SchedulePreviewCleanupRetry(_workerPreviewGeneration);
            }
        }
    }

    private bool RetryPreviewCleanupCore(long generation)
    {
        if (!_supported || !_workerOwnsPreview || generation != _workerPreviewGeneration)
        {
            return false;
        }

        _workerPreviewRetryCount++;
        try
        {
            bool wrote = _handle.EndPreviewIfNeeded();
            ClearWorkerPreviewOwnership();

            if (wrote)
            {
                MarkOwnWrite();
            }

            var latest = _handle.ReadSnapshot();
            if (!latest.Supported)
            {
                HandleBecameUnusable(latest);
                return false;
            }

            PublishSnapshot(latest);
            PersistFloors();
            return true;
        }
        catch
        {
            if (_workerPreviewRetryCount < MaxPreviewCleanupRetries)
            {
                SchedulePreviewCleanupRetry(_workerPreviewGeneration);
            }

            throw;
        }
    }

    private void RefreshExternalCore(bool ignoreQuietWindow)
    {
        if (_disposed)
        {
            return;
        }

        if (!ignoreQuietWindow && _supported && !IsExternallyQuiet())
        {
            ScheduleResync();
            return;
        }

        try
        {
            var snapshot = _handle.ReadSnapshot();
            if (snapshot.Supported)
            {
                bool recovered = !_supported;

                // If availability just returned (after a transient startup error or mid-gesture
                // unavailability) with a leftover preview flag still set, clear it like startup does.
                if (recovered && snapshot.Previewing && !_workerAdjustmentStarted)
                {
                    try
                    {
                        if (_handle.EndPreviewIfNeeded())
                        {
                            MarkOwnWrite();
                            PersistFloors();
                        }

                        snapshot = _handle.ReadSnapshot();
                        if (!snapshot.Supported)
                        {
                            HandleBecameUnusable(snapshot);
                            return;
                        }
                    }
                    catch (Exception cleanupEx)
                    {
                        _workerOwnsPreview = true;
                        _workerPreviewGeneration++;
                        _workerPreviewRetryCount = 0;
                        SchedulePreviewCleanupRetry(_workerPreviewGeneration);
                        PublishSnapshot(snapshot);
                        SetError(Describe(cleanupEx), forceNotify: false);
                        if (_observeRegistry)
                        {
                            EnsureWatcherAndPollForSupported();
                        }

                        return;
                    }
                }

                // If another writer cleared a preview whose retries had exhausted, reconcile ownership.
                if (!snapshot.Previewing && _workerOwnsPreview && !_workerAdjustmentStarted)
                {
                    ClearWorkerPreviewOwnership();
                }

                PublishSnapshot(snapshot);
                if (!_workerOwnsPreview)
                {
                    ClearErrorIfAny();
                }

                if (recovered && _observeRegistry)
                {
                    EnsureWatcherAndPollForSupported();
                }
            }
            else
            {
                HandleBecameUnusable(snapshot);
            }
        }
        catch (NightLightException ex) when (ex.Kind is NightLightErrorKind.NotFound or NightLightErrorKind.Unsupported)
        {
            HandleBecameUnavailable(UnsupportedMessage);
        }
        catch (Exception ex)
        {
            SetError(Describe(ex), forceNotify: false);
        }
    }

    private void ClearWorkerPreviewOwnership()
    {
        _workerAdjustmentStarted = false;
        _workerOwnsPreview = false;
        _workerPreviewStartTicks = 0;
        _workerPreviewRetryCount = 0;
        _previewRetryTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void ResetGestureStateForUnavailability()
    {
        ClearWorkerPreviewOwnership();
        _workerPreviewGeneration++;
        lock (_adjustGate)
        {
            CancelAdjustmentLocked();
        }
    }

    private void HandleBecameUnusable(NightLightSnapshot? knownSnapshot = null)
    {
        ResetGestureStateForUnavailability();

        NightLightSnapshot snapshot;
        if (knownSnapshot is NightLightSnapshot value)
        {
            snapshot = value;
        }
        else
        {
            try
            {
                snapshot = _handle.ReadSnapshot();
            }
            catch
            {
                snapshot = NightLightSnapshot.Unsupported;
            }
        }

        PublishSnapshot(snapshot with { Supported = false });
        SetError(UnsupportedMessage, forceNotify: false);
        StopWatcherAndScheduleRecovery();
    }

    private void HandleBecameUnavailable(string message)
    {
        ResetGestureStateForUnavailability();
        PublishSnapshot(NightLightSnapshot.Unsupported);
        SetError(message, forceNotify: false);
        StopWatcherAndScheduleRecovery();
    }

    private void TryReconcileSnapshotSafe()
    {
        try
        {
            var snapshot = _handle.ReadSnapshot();
            if (!snapshot.Supported)
            {
                ResetGestureStateForUnavailability();
                PublishSnapshot(snapshot);
                StopWatcherAndScheduleRecovery();
                return;
            }

            if (!snapshot.Previewing && _workerOwnsPreview && !_workerAdjustmentStarted)
            {
                ClearWorkerPreviewOwnership();
            }

            PublishSnapshot(snapshot);
        }
        catch
        {
            // Keep the original operation error; reconciliation is best-effort.
        }
    }

    private void MarkOwnWrite()
    {
        Interlocked.Exchange(ref _lastOwnWriteTicks, Stopwatch.GetTimestamp());
    }

    private bool EnsureSupported()
    {
        if (_supported)
        {
            return true;
        }

        SetError(LastError ?? UnsupportedMessage, forceNotify: false);
        return false;
    }

    private Task QueueOperation(Func<bool> action, bool reportErrors = true)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_queueGate)
        {
            if (_disposed)
            {
                completion.TrySetResult();
                return completion.Task;
            }

            _queue.Enqueue(() =>
            {
                try
                {
                    if (action())
                    {
                        ClearErrorIfAny();
                    }

                    completion.TrySetResult();
                }
                catch (Exception ex)
                {
                    if (reportErrors)
                    {
                        TryReconcileSnapshotSafe();
                        SetError(Describe(ex), forceNotify: true);
                    }

                    completion.TrySetResult();
                }
            });

            _workAvailable.Set();
        }

        return completion.Task;
    }

    private void QueueExternalRefresh()
    {
        if (Interlocked.Exchange(ref _externalRefreshQueued, 1) != 0)
        {
            return;
        }

        lock (_queueGate)
        {
            if (_disposed)
            {
                Interlocked.Exchange(ref _externalRefreshQueued, 0);
                return;
            }

            _queue.Enqueue(() =>
            {
                Interlocked.Exchange(ref _externalRefreshQueued, 0);
                RefreshExternalCore(ignoreQuietWindow: false);
            });

            _workAvailable.Set();
        }
    }

    private void WorkerLoop()
    {
        while (true)
        {
            _workAvailable.WaitOne();

            while (true)
            {
                Action? action;
                lock (_queueGate)
                {
                    if (_queue.Count == 0)
                    {
                        break;
                    }

                    action = _queue.Dequeue();
                }

                if (action is null)
                {
                    return;
                }

                action();
            }
        }
    }

    private void CancelAdjustmentLocked()
    {
        _adjustmentRequested = false;
        _lastAdjustmentInputTicks = 0;
        _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void OnAdjustmentDebounce(object? state)
    {
        if (_disposed)
        {
            return;
        }

        lock (_adjustGate)
        {
            if (_disposed || !_adjustmentRequested)
            {
                return;
            }

            long elapsed = Stopwatch.GetTimestamp() - _lastAdjustmentInputTicks;
            if (elapsed < _debounceTicks)
            {
                int remaining = Math.Max(1, (int)Math.Ceiling(TicksToMilliseconds(_debounceTicks - elapsed)));
                _debounceTimer.Change(remaining, Timeout.Infinite);
                return;
            }

            _adjustmentRequested = false;
            _lastAdjustmentInputTicks = 0;
            QueueOperation(EndAdjustmentCore);
        }
    }

    private void SchedulePreviewCleanupRetry(long generation)
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Exchange(ref _pendingRetryGeneration, generation);
        _previewRetryTimer.Change(_previewRetryDelayMs, Timeout.Infinite);
    }

    private void OnPreviewRetryTimer(object? state)
    {
        if (_disposed)
        {
            return;
        }

        long generation = Interlocked.Read(ref _pendingRetryGeneration);
        QueueOperation(() => RetryPreviewCleanupCore(generation));
    }

    private void PublishSnapshot(NightLightSnapshot snapshot)
    {
        bool changed;
        lock (_stateGate)
        {
            changed = _snapshot != snapshot;
            _snapshot = snapshot;
            _supported = snapshot.Supported;
        }

        if (changed)
        {
            Post(() => SnapshotChanged?.Invoke(snapshot));
        }
    }

    private void SetError(string? message, bool forceNotify)
    {
        bool changed;
        lock (_stateGate)
        {
            changed = _lastError != message;
            _lastError = message;
        }

        if (changed || (forceNotify && message is not null))
        {
            Post(() => ErrorChanged?.Invoke(message));
        }
    }

    private void ClearErrorIfAny()
    {
        if (LastError is not null)
        {
            SetError(null, forceNotify: false);
        }
    }

    private void OnRegistryChanged()
    {
        HandleExternalSignal();
    }

    private void OnWatcherFailed()
    {
        if (_disposed)
        {
            return;
        }

        IDisposable? failedWatcher;
        lock (_watcherGate)
        {
            if (_disposed)
            {
                return;
            }

            failedWatcher = _watcher;
            _watcher = null;
            if (_supported)
            {
                _pollTimer?.Change(_fallbackPollMs, _fallbackPollMs);
            }
        }

        failedWatcher?.Dispose();
    }

    private void EnsureWatcherAndPollForSupported()
    {
        if (!_observeRegistry || _disposed)
        {
            return;
        }

        lock (_watcherGate)
        {
            if (_disposed)
            {
                return;
            }

            if (_watcher is null)
            {
                try
                {
                    _watcher = _watcherFactory(OnRegistryChanged, OnWatcherFailed);
                }
                catch (NightLightException)
                {
                    // Polling below still keeps external Windows Settings changes in sync.
                    _watcher = null;
                }
            }

            int interval = _watcher is not null ? _healthyPollMs : _fallbackPollMs;
            _pollTimer?.Change(interval, interval);
        }
    }

    private void StopWatcherAndScheduleRecovery()
    {
        if (!_observeRegistry || _disposed)
        {
            return;
        }

        IDisposable? watcherToDispose;
        lock (_watcherGate)
        {
            if (_disposed)
            {
                return;
            }

            watcherToDispose = _watcher;
            _watcher = null;
            _pollTimer?.Change(_recoveryPollMs, _recoveryPollMs);
        }

        watcherToDispose?.Dispose();
    }

    private void SetPollInterval(int intervalMs)
    {
        lock (_watcherGate)
        {
            if (!_disposed)
            {
                _pollTimer?.Change(intervalMs, intervalMs);
            }
        }
    }

    private void HandleExternalSignal()
    {
        if (_disposed)
        {
            return;
        }

        if (_supported && !IsExternallyQuiet())
        {
            ScheduleResync();
            return;
        }

        QueueExternalRefresh();
    }

    private bool IsExternallyQuiet()
    {
        lock (_adjustGate)
        {
            if (_adjustmentRequested)
            {
                return false;
            }
        }

        long last = Interlocked.Read(ref _lastOwnWriteTicks);
        return last == 0 || Stopwatch.GetTimestamp() - last >= _quietTicks;
    }

    private void ScheduleResync()
    {
        if (!_disposed && Interlocked.Exchange(ref _resyncPending, 1) == 0)
        {
            _resyncTimer.Change(180, Timeout.Infinite);
        }
    }

    private void OnResyncTimer(object? state)
    {
        if (_disposed)
        {
            return;
        }

        if (_supported && !IsExternallyQuiet())
        {
            _resyncTimer.Change(180, Timeout.Infinite);
            return;
        }

        Interlocked.Exchange(ref _resyncPending, 0);
        QueueExternalRefresh();
    }

    private void PersistFloors()
    {
        if (_persistFloors is null)
        {
            return;
        }

        ulong settings = _handle.HighestSettingsTimestamp;
        ulong state = _handle.HighestStateTimestamp;
        if (settings == 0 && state == 0)
        {
            return;
        }

        try
        {
            _persistFloors(settings, state);
        }
        catch
        {
            // Persisting floors is an optimization; registry timestamps still protect writes.
        }
    }

    private void Post(Action action)
    {
        if (_syncContext is null)
        {
            action();
            return;
        }

        try
        {
            _syncContext.Post(static state => ((Action)state!).Invoke(), action);
        }
        catch
        {
            // The UI may be shutting down.
        }
    }

    private static string Describe(Exception ex)
    {
        return ex switch
        {
            NightLightException { Kind: NightLightErrorKind.NotFound or NightLightErrorKind.Unsupported } =>
                UnsupportedMessage,
            NightLightException nightLight => nightLight.Message,
            _ => $"Something went wrong: {ex.Message}",
        };
    }

    private static long ToStopwatchTicks(TimeSpan duration)
    {
        return (long)Math.Round(duration.TotalMilliseconds * Stopwatch.Frequency / 1000.0);
    }

    private static double TicksToMilliseconds(long ticks)
    {
        return ticks * 1000.0 / Stopwatch.Frequency;
    }

    private static int ToTimerMilliseconds(TimeSpan? duration, int fallbackMs)
    {
        if (duration is null)
        {
            return fallbackMs;
        }

        return Math.Max(1, (int)Math.Ceiling(duration.Value.TotalMilliseconds));
    }
}
