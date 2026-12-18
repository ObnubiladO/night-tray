using System.Globalization;

namespace NightTray.Core;

/// <summary>
/// Maps the Windows Night Light strength slider (0-100%) to the registry color temperature.
/// The Settings slider moves 53 K per percentage point: 0% is 6500 K (neutral) and 100% is
/// 1200 K (warmest). This matches the values Windows writes for 44% (4168 K) and 70% (2790 K).
/// </summary>
public static class StrengthMapping
{
    public const int NeutralKelvin = 6500;
    public const int WarmestKelvin = 1200;
    public const int KelvinPerPercent = 53;
    public const int MinimumStrength = 0;
    public const int MaximumStrength = 100;

    public static int KelvinFromStrength(int percent)
    {
        percent = Math.Clamp(percent, MinimumStrength, MaximumStrength);
        return NeutralKelvin - (percent * KelvinPerPercent);
    }

    public static int StrengthFromKelvin(int kelvin)
    {
        double value = (NeutralKelvin - kelvin) / (double)KelvinPerPercent;
        return Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), MinimumStrength, MaximumStrength);
    }

    public static int ClampKelvin(int kelvin)
    {
        return Math.Clamp(kelvin, WarmestKelvin, NeutralKelvin);
    }

    public static int EffectiveKelvin(SettingsRecord settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // An absent temperature means Windows applies its default; treat that as neutral.
        return ClampKelvin(settings.ColorTemperatureKelvin ?? NeutralKelvin);
    }

    public static string FormatKelvin(int kelvin)
    {
        return $"{kelvin.ToString("0", CultureInfo.InvariantCulture)} K";
    }

    public static string FormatPercent(int percent)
    {
        return $"{percent.ToString(CultureInfo.InvariantCulture)}%";
    }
}
