using System.Security;
using Microsoft.Win32;

namespace NightTray.Core;

public enum NightLightRegistryRecord
{
    Settings,
    State,
}

/// <summary>Storage abstraction for the raw Night Light registry values.</summary>
public interface INightLightStore
{
    byte[] Read(NightLightRegistryRecord record);

    void Write(NightLightRegistryRecord record, byte[] data);
}

public static class NightLightRegistryPaths
{
    public const string SettingsValuePath =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.settings\windows.data.bluelightreduction.settings";

    public const string StateValuePath =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    public const string ValueName = "Data";

    public static string For(NightLightRegistryRecord record)
    {
        return record == NightLightRegistryRecord.Settings ? SettingsValuePath : StateValuePath;
    }
}

/// <summary>Reads and writes the current user's Night Light values under HKCU.</summary>
public sealed class RegistryNightLightStore : INightLightStore
{
    private static readonly RegistryView View = RegistryView.Registry64;

    public byte[] Read(NightLightRegistryRecord record)
    {
        string path = NightLightRegistryPaths.For(record);
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View);
            using var key = baseKey.OpenSubKey(path, writable: false);
            if (key is null)
            {
                throw new NightLightException(
                    NightLightErrorKind.NotFound,
                    $"Night light {record.ToString().ToLowerInvariant()} key was not found");
            }

            if (key.GetValue(NightLightRegistryPaths.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not byte[] data)
            {
                throw new NightLightException(
                    NightLightErrorKind.NotFound,
                    $"Night light {record.ToString().ToLowerInvariant()} value was not found");
            }

            return data;
        }
        catch (NightLightException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            throw new NightLightException(
                NightLightErrorKind.Registry,
                $"Could not read Night light {record.ToString().ToLowerInvariant()} state: {ex.Message}",
                ex);
        }
    }

    public void Write(NightLightRegistryRecord record, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        string path = NightLightRegistryPaths.For(record);
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View);
            using var key = baseKey.OpenSubKey(path, writable: true);
            if (key is null)
            {
                throw new NightLightException(
                    NightLightErrorKind.NotFound,
                    $"Night light {record.ToString().ToLowerInvariant()} key was not found");
            }

            key.SetValue(NightLightRegistryPaths.ValueName, data, RegistryValueKind.Binary);
        }
        catch (NightLightException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            throw new NightLightException(
                NightLightErrorKind.Registry,
                $"Could not write Night light {record.ToString().ToLowerInvariant()} state: {ex.Message}",
                ex);
        }
    }
}

/// <summary>UI-facing snapshot of the current Night Light state.</summary>
public readonly record struct NightLightSnapshot(bool Supported, bool Active, int Kelvin, bool Previewing)
{
    public static NightLightSnapshot Unsupported { get; } = new(false, false, StrengthMapping.NeutralKelvin, false);

    public int StrengthPercent => StrengthMapping.StrengthFromKelvin(Kelvin);
}
