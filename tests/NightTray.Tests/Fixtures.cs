namespace NightTray.Tests;

/// <summary>
/// Known-good CloudStore values taken from the published reverse-engineered Night Light format
/// examples (Windows 11 builds 26100 and 26300) plus the live values of this PC at development time.
/// </summary>
internal static class Fixtures
{
    public const string SettingsSetHours = """
        43420100 0A020100 2A 06ECA0F4BE06 2A 2B0E26
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 CF28CC2B CA320E132E1700 CA3C0E072E0C00 00
        00 00 00
        """;

    public const string SettingsLive = """
        43420100 0A020100 2A 06EFD487D606 2A 2B0E21
        43420100 CA140E1500 CA1E0E0700 CF28C435 CA320E132E1100 CA3C0E062E2600 00
        00 00 00
        """;

    public const string SettingsPreviewing = """
        43420100 0A020100 2A 06ECA0F4BE06 2A 2B0E29
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 CF28CC2B CA320E132E1700 CA3C0E072E0C00 C24601 00
        00 00 00
        """;

    public const string SettingsTemperatureOutOfRange = """
        43420100 0A020100 2A 06ECA0F4BE06 2A 2B0E26
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 CF28B06D CA320E132E1700 CA3C0E072E0C00 00
        00 00 00
        """;

    public const string SettingsWithUnknownFields = """
        43420100 0A020100 2A 06ECA0F4BE06 2A 0605 2B0E29
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 CF28CC2B D02D0A CA320E132E1700 CA3C0E072E0C00 00
        00 4201 00 4607 00
        """;

    public const string SettingsWithUnknownFields3400 = """
        43420100 0A020100 2A 06ECA0F4BE06 2A 0605 2B0E29
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 CF289035 D02D0A CA320E132E1700 CA3C0E072E0C00 00
        00 4201 00 4607 00
        """;

    public const string SettingsTemperatureAsInt32 = """
        43420100 0A020100 2A 06ECA0F4BE06 2A 2B0E26
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 D028CC2B CA320E132E1700 CA3C0E072E0C00 00
        00 00 00
        """;

    public const string SettingsModifiedAsInt64 = """
        43420100 0A020100 2A 11ECA0F4BE06 2A 2B0E26
        43420100 0201 C20A00 CA140E012E0F00 CA1E00 CF28CC2B CA320E132E1700 CA3C0E072E0C00 00
        00 00 00
        """;

    public const string SettingsWithoutTemperature = """
        43420100 0A020100 2A 06E8DAFBF905 2A 2B0E15
        43420100 CA140E1500 CA1E0E0700 CA3200 CA3C00 00
        00 00 00
        """;

    public const string SettingsWithoutTemperatureSetTo3400 = """
        43420100 0A020100 2A 06E8DAFBF905 2A 2B0E19
        43420100 CA140E1500 CA1E0E0700 CF289035 CA3200 CA3C00 00
        00 00 00
        """;

    public const string StateInactive = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E13
        43420100 D00A02 C614A9F6E2D3EFEAE6ED01 00
        00 00 00
        """;

    public const string StateActive = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E15
        43420100 1000 D00A02 C614A9F6E2D3EFEAE6ED01 00
        00 00 00
        """;

    public const string StateLive = """
        43420100 0A020100 2A 069DED93CE06 2A 2B0E13
        43420100 D00A02 C614B09FD1E6F89FAFEE01 00
        00 00 00
        """;

    public const string StateUnusable = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E16
        43420100 D00A02 C614A9F6E2D3EFEAE6ED01 C21E00 00
        00 00 00
        """;

    public const string StateUsableExplicit = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E16
        43420100 D00A02 C614A9F6E2D3EFEAE6ED01 C21E01 00
        00 00 00
        """;

    public const string StateWithUnknownField = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E15
        43420100 A201 D00A02 C614A9F6E2D3EFEAE6ED01 00
        00 00 00
        """;

    public const string StateWithUnknownFieldActive = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E17
        43420100 1000 A201 D00A02 C614A9F6E2D3EFEAE6ED01 00
        00 00 00
        """;

    public const string StateStatusAsBool = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E15
        43420100 0200 D00A02 C614A9F6E2D3EFEAE6ED01 00
        00 00 00
        """;

    public const string StateActiveScheduled = """
        43420100 0A020100 2A 068995FCBE06 2A 2B0E12
        43420100 1000 C614A9F6E2D3EFEAE6ED01 00
        00 00 00
        """;

    public const string LiveSettingsFromThisPc = """
        43-42-01-00-0A-02-01-00-2A-06-94-9B-8F-D9-06-2A-2B-0E-1B-43-42-01-00-CA-14-0E-15-2E-2D-00-CA-1E-0E-08-00-CF-28-90-41-CA-32-00-CA-3C-00-00-00-00-00
        """;

    public const string LiveStateFromThisPc = """
        43-42-01-00-0A-02-01-00-2A-06-B9-9A-8F-D9-06-2A-2B-0E-13-43-42-01-00-D0-0A-02-C6-14-8B-D1-B3-DC-D3-C3-E3-EE-01-00-00-00-00
        """;
}
