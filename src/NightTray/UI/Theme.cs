using System.Drawing.Text;
using Microsoft.Win32;

namespace NightTray.UI;

/// <summary>Colors for the flyout, custom controls, tray icon, and tray menu.</summary>
internal sealed class ThemePalette
{
    public bool IsLight { get; init; }

    public Color PanelTop { get; init; }

    public Color PanelBottom { get; init; }

    public Color PanelBorder { get; init; }

    public Color Divider { get; init; }

    public Color TextPrimary { get; init; }

    public Color TextSecondary { get; init; }

    public Color TextTertiary { get; init; }

    public Color TextMuted { get; init; }

    public Color AccentStart { get; init; }

    public Color AccentEnd { get; init; }

    public Color AccentText { get; init; }

    public Color SliderTrack { get; init; }

    public Color SliderThumbCore { get; init; }

    public Color SliderThumbCoreHover { get; init; }

    public Color SwitchOffTrack { get; init; }

    public Color SwitchOffThumb { get; init; }

    public Color SwitchOnThumb { get; init; }

    public Color ButtonHover { get; init; }

    public Color ButtonPressed { get; init; }

    public Color FocusRing { get; init; }

    public Color TrayOff { get; init; }

    public Color TrayOnStart { get; init; }

    public Color TrayOnMid { get; init; }

    public Color TrayOnEnd { get; init; }

    public Color TrayOnStand { get; init; }

    public Color MenuBackground { get; init; }

    public Color MenuBorder { get; init; }

    public Color MenuText { get; init; }

    public Color MenuSecondary { get; init; }

    public Color MenuHover { get; init; }

    public Color MenuPressed { get; init; }

    public Color MenuSeparator { get; init; }

    public Color TooltipBackground { get; init; }

    public Color TooltipText { get; init; }

    public static ThemePalette Dark { get; } = new()
    {
        IsLight = false,
        PanelTop = Color.FromArgb(0x24, 0x24, 0x26),
        PanelBottom = Color.FromArgb(0x1C, 0x1C, 0x1F),
        PanelBorder = Color.FromArgb(0x45, 0x45, 0x4A),
        Divider = Color.FromArgb(0x39, 0x39, 0x3D),
        TextPrimary = Color.FromArgb(0xF5, 0xF5, 0xF7),
        TextSecondary = Color.FromArgb(0xB3, 0xB3, 0xB9),
        TextTertiary = Color.FromArgb(0x8A, 0x8A, 0x92),
        TextMuted = Color.FromArgb(0x85, 0x85, 0x8E),
        AccentStart = Color.FromArgb(0xFF, 0xD2, 0x7D),
        AccentEnd = Color.FromArgb(0xFF, 0x9E, 0x45),
        AccentText = Color.FromArgb(0xFF, 0xC4, 0x6B),
        SliderTrack = Color.FromArgb(0x46, 0x46, 0x4C),
        SliderThumbCore = Color.FromArgb(0xFF, 0xA5, 0x4E),
        SliderThumbCoreHover = Color.FromArgb(0xFF, 0xBA, 0x6C),
        SwitchOffTrack = Color.FromArgb(0x58, 0x58, 0x5E),
        SwitchOffThumb = Color.FromArgb(0xEC, 0xEC, 0xEF),
        SwitchOnThumb = Color.White,
        ButtonHover = Color.FromArgb(0x30, 0x30, 0x34),
        ButtonPressed = Color.FromArgb(0x3B, 0x3B, 0x40),
        FocusRing = Color.FromArgb(0xFF, 0xC4, 0x6B),
        TrayOff = Color.FromArgb(0xF4, 0xF5, 0xF7),
        TrayOnStart = Color.FromArgb(0xFF, 0x95, 0x32),
        TrayOnMid = Color.FromArgb(0xFF, 0xD7, 0x84),
        TrayOnEnd = Color.FromArgb(0xFF, 0xF3, 0xCC),
        TrayOnStand = Color.FromArgb(0xD4, 0xD8, 0xE0),
        MenuBackground = Color.FromArgb(0x2A, 0x2A, 0x2E),
        MenuBorder = Color.FromArgb(0x4A, 0x4A, 0x50),
        MenuText = Color.FromArgb(0xF2, 0xF2, 0xF4),
        MenuSecondary = Color.FromArgb(0x9A, 0x9A, 0xA2),
        MenuHover = Color.FromArgb(0x3A, 0x3A, 0x40),
        MenuPressed = Color.FromArgb(0x44, 0x44, 0x4B),
        MenuSeparator = Color.FromArgb(0x3C, 0x3C, 0x42),
        TooltipBackground = Color.FromArgb(0x2D, 0x2D, 0x31),
        TooltipText = Color.FromArgb(0xF4, 0xF4, 0xF6),
    };

    public static ThemePalette Light { get; } = new()
    {
        IsLight = true,
        PanelTop = Color.FromArgb(0xFB, 0xFB, 0xFC),
        PanelBottom = Color.FromArgb(0xF1, 0xF1, 0xF3),
        PanelBorder = Color.FromArgb(0xCE, 0xCE, 0xD4),
        Divider = Color.FromArgb(0xE2, 0xE2, 0xE7),
        TextPrimary = Color.FromArgb(0x1B, 0x1B, 0x1F),
        TextSecondary = Color.FromArgb(0x5C, 0x5C, 0x65),
        TextTertiary = Color.FromArgb(0x77, 0x77, 0x81),
        TextMuted = Color.FromArgb(0x74, 0x74, 0x7E),
        AccentStart = Color.FromArgb(0xF6, 0xBD, 0x6F),
        AccentEnd = Color.FromArgb(0xE9, 0x8A, 0x2E),
        AccentText = Color.FromArgb(0xB9, 0x6A, 0x1A),
        SliderTrack = Color.FromArgb(0xD5, 0xD5, 0xDB),
        SliderThumbCore = Color.FromArgb(0xE2, 0x86, 0x2A),
        SliderThumbCoreHover = Color.FromArgb(0xF0, 0x9A, 0x3C),
        SwitchOffTrack = Color.FromArgb(0xC5, 0xC5, 0xCC),
        SwitchOffThumb = Color.FromArgb(0xFA, 0xFA, 0xFB),
        SwitchOnThumb = Color.White,
        ButtonHover = Color.FromArgb(0xE9, 0xE9, 0xEE),
        ButtonPressed = Color.FromArgb(0xDC, 0xDC, 0xE3),
        FocusRing = Color.FromArgb(0xC8, 0x75, 0x1F),
        TrayOff = Color.FromArgb(0x1E, 0x1F, 0x24),
        TrayOnStart = Color.FromArgb(0xC9, 0x61, 0x0B),
        TrayOnMid = Color.FromArgb(0xEF, 0x98, 0x28),
        TrayOnEnd = Color.FromArgb(0xF2, 0xA5, 0x35),
        TrayOnStand = Color.FromArgb(0x48, 0x4A, 0x54),
        MenuBackground = Color.FromArgb(0xFC, 0xFC, 0xFD),
        MenuBorder = Color.FromArgb(0xC8, 0xC8, 0xD0),
        MenuText = Color.FromArgb(0x1C, 0x1C, 0x20),
        MenuSecondary = Color.FromArgb(0x66, 0x66, 0x6F),
        MenuHover = Color.FromArgb(0xEC, 0xEC, 0xF1),
        MenuPressed = Color.FromArgb(0xE0, 0xE0, 0xE7),
        MenuSeparator = Color.FromArgb(0xDF, 0xDF, 0xE5),
        TooltipBackground = Color.FromArgb(0xF9, 0xF9, 0xFA),
        TooltipText = Color.FromArgb(0x1C, 0x1C, 0x20),
    };

    public static ThemePalette For(bool isLight) => isLight ? Light : Dark;

    public Color WithAlpha(Color color, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), color);
}

/// <summary>Reads window and taskbar theme preferences and loads the matching palette.</summary>
internal static class ThemeSettings
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool IsAppLightTheme() => ForcedLightTheme() ?? (ReadDword("AppsUseLightTheme") != 0);

    public static bool IsSystemLightTheme() => ForcedLightTheme() ?? (ReadDword("SystemUsesLightTheme") != 0);

    public static ThemePalette LoadAppPalette() => ThemePalette.For(IsAppLightTheme());

    public static ThemePalette LoadSystemPalette() => ThemePalette.For(IsSystemLightTheme());

    private static bool? ForcedLightTheme()
    {
        // Diagnostic override for UI verification without changing the user's Windows theme.
        string? value = Environment.GetEnvironmentVariable("NIGHTTRAY_THEME");
        if (string.Equals(value, "light", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    private static int ReadDword(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
            return key?.GetValue(name) is int value ? value : 0;
        }
        catch
        {
            return 0;
        }
    }
}

/// <summary>Fonts used by the flyout. Point sizes keep them DPI independent.</summary>
internal sealed class UiFonts : IDisposable
{
    private static readonly HashSet<string> InstalledFamilies = LoadInstalledFamilies();

    public UiFonts()
    {
        Display = Create("Segoe UI Variable Display", 11.5f, FontStyle.Bold);
        TitleSmall = Create("Segoe UI Variable Text", 9.5f, FontStyle.Bold);
        Value = Create("Segoe UI Variable Display", 14.5f, FontStyle.Bold);
        Body = Create("Segoe UI Variable Text", 10.5f, FontStyle.Regular);
        Caption = Create("Segoe UI Variable Text", 7.75f, FontStyle.Regular);
        Version = Create("Segoe UI Variable Text", 6.75f, FontStyle.Regular);
        Footer = Create("Segoe UI Variable Text", 8f, FontStyle.Regular);
        Menu = Create("Segoe UI Variable Text", 9.75f, FontStyle.Regular);
        MenuBold = Create("Segoe UI Variable Text", 9.75f, FontStyle.Bold);
        Glyph = Create("Segoe Fluent Icons", 11f, FontStyle.Regular, "Segoe MDL2 Assets");
        GlyphLarge = Create("Segoe Fluent Icons", 12.5f, FontStyle.Regular, "Segoe MDL2 Assets");
    }

    public Font Display { get; }

    public Font TitleSmall { get; }

    public Font Value { get; }

    public Font Body { get; }

    public Font Caption { get; }

    public Font Version { get; }

    public Font Footer { get; }

    public Font Menu { get; }

    public Font MenuBold { get; }

    public Font Glyph { get; }

    public Font GlyphLarge { get; }

    public void Dispose()
    {
        Display.Dispose();
        TitleSmall.Dispose();
        Value.Dispose();
        Body.Dispose();
        Caption.Dispose();
        Version.Dispose();
        Footer.Dispose();
        Menu.Dispose();
        MenuBold.Dispose();
        Glyph.Dispose();
        GlyphLarge.Dispose();
    }

    private static Font Create(string family, float size, FontStyle style, string? fallback = null)
    {
        if (!InstalledFamilies.Contains(family))
        {
            family = fallback is not null && InstalledFamilies.Contains(fallback) ? fallback : "Segoe UI";
        }

        return new Font(family, size, style, GraphicsUnit.Point);
    }

    private static HashSet<string> LoadInstalledFamilies()
    {
        var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var collection = new InstalledFontCollection();
            foreach (var family in collection.Families)
            {
                families.Add(family.Name);
            }
        }
        catch
        {
            families.Add("Segoe UI");
        }

        return families;
    }
}
