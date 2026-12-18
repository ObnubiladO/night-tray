using Microsoft.Win32;

namespace NightTray.UI;

/// <summary>
/// Windows 11 keeps each notification icon's visibility in
/// HKCU\Control Panel\NotifyIconSettings. A newly registered GUID icon gets an entry there
/// shortly after it is added. On the first run only (no IsPromoted value yet), Night Tray asks
/// Windows to show its icon next to the clock. If the user later moves it to the overflow menu,
/// Windows stores IsPromoted=0 and this code leaves that choice alone.
/// </summary>
internal static class TrayPromotion
{
    private const string SettingsPath = @"Control Panel\NotifyIconSettings";

    public static bool TryPromote(Guid iconGuid)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(SettingsPath, writable: false);
            if (root is null)
            {
                return false;
            }

            foreach (string name in root.GetSubKeyNames())
            {
                using var entry = root.OpenSubKey(name, writable: true);
                if (entry is null)
                {
                    continue;
                }

                if (entry.GetValue("IconGuid") is not string text || !Guid.TryParse(text, out Guid entryGuid) || entryGuid != iconGuid)
                {
                    continue;
                }

                if (entry.GetValue("IsPromoted") is null)
                {
                    entry.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                    UiLog.Info($"Requested promotion for tray icon {iconGuid}");
                }

                return true;
            }
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not inspect notification icon settings", ex);
        }

        return false;
    }
}
