# Night Tray verification record

## v1.1.1 release candidate · 21 December 2026

The current checks cover the .NET 10 build, automated tests and isolated WinForms behavior.
The installed Night Tray instance was swapped separately for live tray checks; the automated test
suite and isolated render checks did not change live Night light, startup or uninstall registry
values.

### Build and tests

The Release build completed with **0 warnings and 0 errors**. The console suite passed
**53 of 53 tests**. To repeat the build and suite from the source directory, run the following
commands in PowerShell.

```powershell
dotnet build NightTray.sln -c Release
dotnet run --project tests\NightTray.Tests\NightTray.Tests.csproj -c Release
```

Tests use an in-memory Night light store and a fake registry watcher factory for all settings,
state, recovery and watcher-failure checks without touching the host registry. They cover binary
round trips, unknown fields and schedules, malformed records, availability, strength mapping,
timestamp persistence, preview cleanup and retries, recovery, failed writes, serialized refreshes,
rapid relative adjustments, fallback polling, wheel delta accumulation, tray callback middle-click
routing, toggle animation snapping/reversal/reduced motion, accessibility state and values,
monochrome slider endpoints, app-tile rendering across palettes and edge dimensions, native-DPI
tray lamp icon rendering and on/off differentiation, version label formatting and
unavailable/close flyout snapping.

### Isolated UI and artwork checks

A temporary Windows Forms harness used the Release assembly with in-memory records, registry
observation disabled and local dark/light theme overrides. It created hidden controls without
starting the application's entry point, registering a tray icon or sending input to the desktop.

- The [on panel](images/panel-on.png) shows Night Tray `v1.1.1` in warm amber at 58%. The
  [off panel](images/panel-off.png) shows Night Tray `v1.1.1` in monochrome at 44%. Both were
  rendered at 192 DPI (536 × 300 pixels, 268 × 150 logical pixels), alongside matching light-theme
  renders. Visual inspection confirmed smooth anti-aliased on/off bedside lamp header tiles,
  centered header with version label, switch, slider, endpoints, mouse hints and gear. Rendering
  caused no writes to the in-memory store.
- Both on and off tray lamp glyphs were inspected across native DPI sizes (16, 20, 24, 32, 48 and
  64 pixels) against light and dark taskbar backgrounds, confirming crisp full-frame outlines when
  off and lit amber shades when on. The 512 px application PNG and all nine embedded ICO frames
  from 16 to 256 px were also inspected.
- Previous isolated checks on the same message filter, wheel accumulator and logger remained intact
  and covered by the automated suite.

The temporary harness is separate from the console suite. These renders show UI state only.
They cannot demonstrate how the physical display looks with Night light enabled.

### Live checks still needed for this candidate

Repeat the following on a dedicated Windows profile with Night light available. Record the
original strength, state and schedule first, and restore them afterwards.

- Exercise install, upgrade (including Start Menu shortcut icon refresh via `SHChangeNotify`),
  startup preferences, clean exit, relaunch and uninstall. Check the standalone ZIP separately.
- Try the lamp pinned and in overflow. Check hover, middle-click (single toggle, rapid
  double-click, while a menu is open, when unavailable and after Explorer restart), rapid
  scrolling, leaving during a scroll, Explorer restart and clicking away from both menus. Confirm
  that scrolling over the overflow chevron or an unavailable icon reaches the underlying
  application.
- Drag, release, scroll and toggle while checking Windows Settings. Confirm the on/off monochrome
  and wireframe-to-lit lamp transition runs smoothly in both dark and light themes and respects
  Windows reduced-motion settings. Change strength from Settings and confirm the next tray scroll
  starts from that value. Check the display itself for lingering preview after turning Night light
  off or exiting.
- Check keyboard navigation and scaled text, corners, tooltip, native-DPI tray icon refresh and
  menu positioning on monitors with different DPI settings. Exercise both system and application
  themes.

## Historical live checks · Windows 11 Enterprise 24H2

These observations came from **earlier installed and development builds** on Windows 11 build
26100, using one 3840 × 2160 display at 200% scaling. The installed build also reported version
1.0.0. These runs predate the current .NET 10 changes. The test suite at the time passed 24 of
24 tests.

| Earlier check | Observed result |
| --- | --- |
| Per-user installation | The executable, Start Menu shortcut, startup and Installed apps entries were created. The moon stayed pinned across restarts after it was moved out of overflow. |
| Flyout and menus | Tray clicks opened and closed the flyout. Escape and outside clicks dismissed it. After the dismissal fix, an outside click closed the tray menu after about 200 ms and the flyout after 120–150 ms. |
| Drag and release | A drag from 74% through 70% to 58% left the preview flag set at 2790 K and 3426 K while held. Release cleared preview and kept 3426 K with Night light on. |
| Windows Settings | The native page showed **Turn off now** and strength 58 after the drag. Other runs confirmed 55% readback, a change to 70% from Settings and an external switch to off. |
| Tray wheel | Two upward notches over the pinned icon took the value from 70% to 74% (2578 K), enabled Night light and updated the tooltip. Preview cleared afterwards. |
| Theme and formatting | Dark mode and a process-local light theme override were exercised. Kelvin values appeared without thousands separators. |
| Exit and restoration | The exit command shut down the installed process and relaunch restored the icon. The machine was returned to off at 44% (4168 K) with its schedule preserved. |

The historical observations used native Settings readback and registry field checks. The images
linked above were regenerated separately from the release candidate with synthetic inputs.
