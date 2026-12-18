namespace NightTray.Core;

/// <summary>
/// Read/modify/write access to Night Light's two registry records, including the timestamp rules
/// Windows uses to decide which write wins.
/// </summary>
/// <remarks>
/// Settings and state timestamps are whole Unix seconds. Windows Settings advances its timestamp
/// by two seconds per write, and explorer ignores a settings write whose timestamp does not exceed
/// the highest it has applied. This handle therefore tracks the highest timestamp it has written
/// for each record and stamps later writes at least two seconds above it. The registry value can be
/// lowered by another writer, so the in-memory floor matters even when the stored time goes down.
/// A new handle can optionally apply a larger startup margin (699 seconds) for its first settings
/// write when no persisted floor from a previous run is available. All writes through one handle
/// are serialized.
/// </remarks>
public sealed class NightLightHandle
{
    public const ulong ModifiedStepSeconds = 2;
    public const ulong StartupMarginSeconds = 699;

    private const int ReadAttempts = 3;

    private readonly INightLightStore _store;
    private readonly Func<DateTimeOffset> _clock;
    private readonly bool _startupMargin;
    private readonly object _gate = new();

    private ulong _settingsWritten;
    private ulong _stateWritten;

    public NightLightHandle(
        INightLightStore store,
        Func<DateTimeOffset>? clock = null,
        bool startupMargin = false,
        ulong settingsTimestampFloor = 0,
        ulong stateTimestampFloor = 0)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _startupMargin = startupMargin;
        _settingsWritten = settingsTimestampFloor;
        _stateWritten = stateTimestampFloor;
    }

    public ulong HighestSettingsTimestamp
    {
        get
        {
            lock (_gate)
            {
                return _settingsWritten;
            }
        }
    }

    public ulong HighestStateTimestamp
    {
        get
        {
            lock (_gate)
            {
                return _stateWritten;
            }
        }
    }

    public SettingsRecord ReadSettings()
    {
        lock (_gate)
        {
            return ReadSettingsCore();
        }
    }

    public StateRecord ReadState()
    {
        lock (_gate)
        {
            return ReadStateCore();
        }
    }

    public NightLightSnapshot ReadSnapshot()
    {
        lock (_gate)
        {
            var settings = ReadSettingsCore();
            var state = ReadStateCore();
            return new NightLightSnapshot(
                state.IsUsable,
                state.IsUsable && state.IsActive,
                StrengthMapping.EffectiveKelvin(settings),
                settings.IsPreviewing);
        }
    }

    /// <summary>
    /// Turns Night Light on or off, recording a manual transition. Writes only the state record.
    /// Calls for the current state do not write.
    /// </summary>
    public bool SetActive(bool active)
    {
        lock (_gate)
        {
            var state = ReadStateCore();
            if (!state.IsUsable)
            {
                throw new NightLightException(
                    NightLightErrorKind.Unsupported,
                    "Night light isn't available on this PC.");
            }

            if (state.IsActive == active)
            {
                return false;
            }

            state.SetActive(active);
            var now = _clock();
            state.MarkManualTransition(now);
            WriteStateCore(state, now);
            return true;
        }
    }

    /// <summary>Starts a held preview without changing the temperature. Always writes settings.</summary>
    public bool StartPreview()
    {
        lock (_gate)
        {
            var settings = ReadSettingsCore();
            bool wasPreviewing = settings.IsPreviewing;
            settings.SetPreviewing(true);
            WriteSettingsCore(settings);
            return wasPreviewing;
        }
    }

    /// <summary>
    /// Writes a temperature with preview on, as a slider drag does. Always writes settings.
    /// </summary>
    public bool PreviewTemperature(int kelvin)
    {
        ValidateKelvin(kelvin);

        lock (_gate)
        {
            var settings = ReadSettingsCore();
            bool wasPreviewing = settings.IsPreviewing;
            settings.SetColorTemperature(kelvin);
            settings.SetPreviewing(true);
            WriteSettingsCore(settings);
            return wasPreviewing;
        }
    }

    /// <summary>Turns preview off while keeping the stored temperature. Always writes settings.</summary>
    public bool EndPreview()
    {
        lock (_gate)
        {
            var settings = ReadSettingsCore();
            bool wasPreviewing = settings.IsPreviewing;
            settings.SetPreviewing(false);
            WriteSettingsCore(settings);
            return wasPreviewing;
        }
    }

    /// <summary>Turns preview off only when it is on, avoiding an unnecessary timestamp advance.</summary>
    public bool EndPreviewIfNeeded()
    {
        lock (_gate)
        {
            var settings = ReadSettingsCore();
            if (!settings.IsPreviewing)
            {
                return false;
            }

            settings.SetPreviewing(false);
            WriteSettingsCore(settings);
            return true;
        }
    }

    /// <summary>Stores a temperature without changing preview. Skips an unchanged temperature.</summary>
    public bool SetTemperature(int kelvin)
    {
        ValidateKelvin(kelvin);

        lock (_gate)
        {
            var settings = ReadSettingsCore();
            if (settings.ColorTemperatureKelvin == kelvin)
            {
                return false;
            }

            settings.SetColorTemperature(kelvin);
            WriteSettingsCore(settings);
            return true;
        }
    }

    private SettingsRecord ReadSettingsCore()
    {
        for (int attempt = 1; ; attempt++)
        {
            byte[] data;
            try
            {
                data = _store.Read(NightLightRegistryRecord.Settings);
            }
            catch (NightLightException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new NightLightException(
                    NightLightErrorKind.Registry,
                    "Could not read Night light settings from the registry.",
                    ex);
            }

            try
            {
                return SettingsRecord.FromBytes(data);
            }
            catch (BondFormatException) when (attempt < ReadAttempts)
            {
                // A value can be replaced between the size query and the data read. Try again.
            }
            catch (BondFormatException ex)
            {
                throw new NightLightException(
                    NightLightErrorKind.Decode,
                    "Could not decode Night light settings from the registry.",
                    ex);
            }
        }
    }

    private StateRecord ReadStateCore()
    {
        for (int attempt = 1; ; attempt++)
        {
            byte[] data;
            try
            {
                data = _store.Read(NightLightRegistryRecord.State);
            }
            catch (NightLightException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new NightLightException(
                    NightLightErrorKind.Registry,
                    "Could not read Night light state from the registry.",
                    ex);
            }

            try
            {
                return StateRecord.FromBytes(data);
            }
            catch (BondFormatException) when (attempt < ReadAttempts)
            {
                // A value can be replaced between the size query and the data read. Try again.
            }
            catch (BondFormatException ex)
            {
                throw new NightLightException(
                    NightLightErrorKind.Decode,
                    "Could not decode Night light state from the registry.",
                    ex);
            }
        }
    }

    private void WriteSettingsCore(SettingsRecord settings)
    {
        ulong step = _startupMargin && _settingsWritten == 0
            ? StartupMarginSeconds
            : ModifiedStepSeconds;
        ulong atLeast = AddSaturating(_settingsWritten, ModifiedStepSeconds);
        var now = _clock();
        ulong modified = settings.Stamp(now, step, atLeast);

        byte[] data;
        try
        {
            data = settings.ToBytes();
        }
        catch (BondFormatException ex)
        {
            throw new NightLightException(
                NightLightErrorKind.Encode,
                "Could not encode Night light settings.",
                ex);
        }

        _store.Write(NightLightRegistryRecord.Settings, data);
        _settingsWritten = modified;
    }

    private void WriteStateCore(StateRecord state, DateTimeOffset now)
    {
        ulong atLeast = AddSaturating(_stateWritten, ModifiedStepSeconds);
        ulong modified = state.Stamp(now, ModifiedStepSeconds, atLeast);

        byte[] data;
        try
        {
            data = state.ToBytes();
        }
        catch (BondFormatException ex)
        {
            throw new NightLightException(
                NightLightErrorKind.Encode,
                "Could not encode Night light state.",
                ex);
        }

        _store.Write(NightLightRegistryRecord.State, data);
        _stateWritten = modified;
    }

    private static void ValidateKelvin(int kelvin)
    {
        if (kelvin is < SettingsRecord.MinimumKelvin or > SettingsRecord.MaximumKelvin)
        {
            throw new NightLightException(
                NightLightErrorKind.InvalidInput,
                $"color temperature {kelvin}K is outside {SettingsRecord.MinimumKelvin}K-{SettingsRecord.MaximumKelvin}K");
        }
    }

    private static ulong AddSaturating(ulong left, ulong right)
    {
        return ulong.MaxValue - left < right ? ulong.MaxValue : left + right;
    }
}
