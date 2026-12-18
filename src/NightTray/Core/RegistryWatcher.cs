using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NightTray.Core;

/// <summary>
/// Watches both Night Light registry values with RegNotifyChangeKeyValue on a background thread.
/// Notifications only say that a key changed; the callback reads the current values.
/// </summary>
public sealed class RegistryWatcher : IDisposable
{
    private const int KeyNotify = 0x0010;
    private const int KeyWow6464Key = 0x0100;
    private const int RegNotifyChangeLastSet = 0x0000_0004;
    private const int RegNotifyThreadAgnostic = 0x1000_0000;

    private static readonly IntPtr HkeyCurrentUser = new(unchecked((int)0x80000001));

    private readonly Action _onChanged;
    private readonly Action? _onFailed;
    private readonly ManualResetEvent _stopEvent = new(false);
    private readonly ManualResetEvent _settingsEvent = new(false);
    private readonly ManualResetEvent _stateEvent = new(false);
    private SafeRegistryHandle? _settingsKey;
    private SafeRegistryHandle? _stateKey;
    private readonly Thread? _thread;
    private int _disposed;

    /// <summary>
    /// Opens both Night Light keys and registers for changes. The callback runs on the watcher
    /// thread for each notification, with registration rearmed before the callback.
    /// </summary>
    public RegistryWatcher(Action onChanged, Action? onFailed = null)
    {
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        _onFailed = onFailed;

        try
        {
            _settingsKey = OpenKey(NightLightRegistryPaths.SettingsValuePath);
            _stateKey = OpenKey(NightLightRegistryPaths.StateValuePath);

            Rearm(_settingsKey, _settingsEvent, "settings");
            Rearm(_stateKey, _stateEvent, "state");

            _thread = new Thread(WaitLoop)
            {
                IsBackground = true,
                Name = "NightTray.RegistryWatcher",
            };
            _thread.Start();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_thread is null)
        {
            DisposeWatchResources();
            _stopEvent.Dispose();
            return;
        }

        try
        {
            _stopEvent.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        bool exited = !_thread.IsAlive || _thread == Thread.CurrentThread || _thread.Join(TimeSpan.FromSeconds(2));
        if (exited)
        {
            _stopEvent.Dispose();
        }
    }

    private void WaitLoop()
    {
        bool failed = false;
        try
        {
            // Keep the stop event at index 0 so shutdown takes precedence over simultaneous registry signals.
            WaitHandle[] handles = [_stopEvent, _settingsEvent, _stateEvent];
            while (Volatile.Read(ref _disposed) == 0)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                {
                    break;
                }

                if (signaled == 1)
                {
                    _settingsEvent.Reset();
                    if (_settingsKey is null || !TryRearm(_settingsKey, _settingsEvent))
                    {
                        failed = true;
                        break;
                    }

                    Notify();
                }
                else if (signaled == 2)
                {
                    _stateEvent.Reset();
                    if (_stateKey is null || !TryRearm(_stateKey, _stateEvent))
                    {
                        failed = true;
                        break;
                    }

                    Notify();
                }
                else
                {
                    failed = true;
                    break;
                }
            }
        }
        catch
        {
            failed = Volatile.Read(ref _disposed) == 0;
        }
        finally
        {
            DisposeWatchResources();
        }

        if (failed && Volatile.Read(ref _disposed) == 0)
        {
            try
            {
                _onFailed?.Invoke();
            }
            catch
            {
                // Watcher failure notification must not crash the background thread.
            }
        }
    }

    private void DisposeWatchResources()
    {
        var settingsKey = Interlocked.Exchange(ref _settingsKey, null);
        settingsKey?.Dispose();

        var stateKey = Interlocked.Exchange(ref _stateKey, null);
        stateKey?.Dispose();

        _settingsEvent.Dispose();
        _stateEvent.Dispose();
    }

    private void Notify()
    {
        try
        {
            _onChanged();
        }
        catch
        {
            // A failed read must not kill the watcher; the next change tries again.
        }
    }

    private static bool TryRearm(SafeRegistryHandle key, ManualResetEvent notifyEvent)
    {
        int status = RegNotifyChangeKeyValue(
            key,
            false,
            RegNotifyChangeLastSet | RegNotifyThreadAgnostic,
            notifyEvent.SafeWaitHandle,
            true);
        return status == 0;
    }

    private static void Rearm(SafeRegistryHandle key, ManualResetEvent notifyEvent, string name)
    {
        int status = RegNotifyChangeKeyValue(
            key,
            false,
            RegNotifyChangeLastSet | RegNotifyThreadAgnostic,
            notifyEvent.SafeWaitHandle,
            true);
        if (status != 0)
        {
            throw new NightLightException(
                NightLightErrorKind.Registry,
                $"Could not watch Night light {name} changes: {new Win32Exception(status).Message}");
        }
    }

    private static SafeRegistryHandle OpenKey(string path)
    {
        int status = RegOpenKeyExW(HkeyCurrentUser, path, 0, KeyNotify | KeyWow6464Key, out SafeRegistryHandle key);
        if (status != 0)
        {
            key.Dispose();
            bool missing = status == 2;
            throw new NightLightException(
                missing ? NightLightErrorKind.NotFound : NightLightErrorKind.Registry,
                missing
                    ? "Night light registry keys were not found on this PC."
                    : $"Could not open a Night light registry key: {new Win32Exception(status).Message}");
        }

        return key;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(
        IntPtr hKey,
        string lpSubKey,
        uint ulOptions,
        int samDesired,
        out SafeRegistryHandle phkResult);

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(
        SafeRegistryHandle hKey,
        [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
        int dwNotifyFilter,
        SafeWaitHandle hEvent,
        [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous);
}
