# Night Tray

Control Windows Night light from the system tray. Click the moon to open a compact flyout, drag
the slider to preview a warmer or cooler screen, then release to keep the value. You can also
scroll over the moon to adjust strength or middle-click it to toggle Night light without opening
the flyout.

| Night light on | Night light off |
| --- | --- |
| ![Night Tray flyout with Night light on at 58%](docs/images/panel-on.png) | ![Night Tray flyout in monochrome with Night light off at 44%](docs/images/panel-off.png) |

## Run the portable release

1. Download `NightTray-v1.1.0-win-x64.zip` from the project's GitHub Releases page.
2. Extract it to a folder you want to keep and run `NightTray.exe`. The ZIP contains the
   self-contained executable, documentation and license notices. It needs no separate .NET
   installation and includes no install or uninstall scripts.
3. If the moon is hidden, open the tray overflow (`^`) and drag it next to the clock. You can
   also use **Settings → Personalization → Taskbar → Other system tray icons**.

**Compatibility and trust.** The release targets Windows 11 x64 with Night light available.
The executable is unsigned, so Windows may show an unknown-publisher warning. Download it from a
source you trust. Night Tray reads and writes **undocumented per-user Windows registry values**.
A Windows update, display driver or device policy can make these controls unavailable or change
their behavior. See [verification and limitations](docs/VERIFICATION.md) for what was tested.

Night Tray runs as the current user. Portable mode still changes your Windows Night light settings
and saves local data. To remove the portable copy, turn off **Start with Windows** if you enabled it,
choose **Exit** from the tray menu and delete the extracted folder. Your Night light settings remain
in Windows.

## Controls

| Action | Result |
| --- | --- |
| Left-click the moon | Open or close the flyout |
| Middle-click the moon | Toggle Night light |
| Hover over the moon with the flyout closed | Show status and strength, plus kelvin when on |
| Scroll over the moon | Adjust strength by 2 percentage points per notch |
| Right-click the moon | Open the tray menu |
| Click the flyout switch or right-click anywhere in the flyout | Toggle Night light |
| Drag the slider or click its track | Preview the selected strength and keep it on release |
| Scroll anywhere in the flyout | Adjust strength by 2 percentage points per notch |
| Click the gear | Open the settings menu |
| Tab, then Space or Enter on the switch | Move focus and toggle Night light |
| Arrow keys with the slider focused | Adjust by 1 percentage point |
| Page Up / Page Down, Home / End with the slider focused | Adjust by 10 points or jump to 0% / 100% |
| Escape or click outside | Close the flyout |
| Launch `NightTray.exe` again | Open the running instance's flyout |
| `NightTray.exe --startup` or `--hidden` | Start with the flyout closed |
| `NightTray.exe --exit` | Ask the running instance to shut down |

Changing strength turns Night light on if it was off. The slider runs from **0% (6500 K)** to
**100% (1200 K)** in steps of 53 K per percentage point. The footer shows *Scroll: adjust* and
*Right-click: on/off*. An error or availability message takes their place when needed.

Both menus let you toggle Night light, open Windows Night light settings, change **Start with
Windows** or exit. The tray menu also opens the flyout. The flyout follows the Windows app theme,
shifts between warm amber when on and monochrome when off, and the tray glyph follows the taskbar
theme. Controls scale with each monitor's DPI.

## Build and install from source

Use Windows 11 and the **.NET 10 SDK** with Windows Desktop support. Both projects target
`net10.0-windows`. The console test suite needs no external test framework.

```powershell
dotnet build NightTray.sln -c Release
dotnet run --project tests\NightTray.Tests\NightTray.Tests.csproj -c Release
.\publish.ps1
```

`publish.ps1` runs the tests by default, restores the requested runtime packs and creates
`dist\publish\NightTray.exe` and the portable ZIP in `dist\`. It prints SHA-256 hashes for both.
Use `-SkipTests` to skip a repeat test run or `-RuntimeFrameworkVersion` to request a specific
runtime patch. Publishing may need network access for runtime packs.

For a per-user installation, run `.\install.ps1` from the source directory after publishing.
It copies Night Tray to `%LOCALAPPDATA%\Programs\NightTray`, adds a Start Menu shortcut and an
Installed apps entry, and launches the app. A fresh install enables startup by default. Upgrades
preserve the existing startup preference. Use `-NoStartup` or `-EnableStartup` to override it,
`-NoLaunch` to skip launching, or `-InstallDir <path>` to choose a dedicated folder.

Uninstall through **Settings → Apps → Installed apps** or run `uninstall.ps1` **from the installed
folder**. The uninstaller keeps local data by default. Its `-RemoveUserData` option also removes
`%LOCALAPPDATA%\NightTray`, which is shared by installed and portable copies.

## Local data and diagnostics

Night Tray uses `%LOCALAPPDATA%\NightTray\` for the following files.

| File | When written | Retention |
| --- | --- | --- |
| `timestamps.txt` | Saves the highest settings and state timestamps written by the app | Updated across runs |
| `crash.log` | Unhandled exceptions, even when diagnostic logging is off | 64 KiB |
| `night-tray.log` | Routine diagnostics only when launched with `NIGHTTRAY_LOG=1` | 256 KiB |

Each log starts over when the next entry would exceed its limit. There are no backup copies.
The crash log records the time, exception context, type, message and stack trace when available.
It omits raw registry records. Diagnostics omit other windows' titles. Exception messages and
stack traces can contain local paths, so review logs before sharing them. You can delete the logs
while Night Tray is closed.

**Start with Windows** writes a per-user `Run` entry pointing to the current executable with
`--startup`. Turn it off before moving a portable copy. The tray icon's identity depends on the
executable path. Night Tray requests visibility through `HKCU\Control Panel\NotifyIconSettings`
only if Windows has no saved visibility choice for that icon.

## How it works

Windows stores Night light settings and state in two `Data` values of type `REG_BINARY` under
the current user's CloudStore.

```text
HKCU\Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\
  default$windows.data.bluelightreduction.settings\windows.data.bluelightreduction.settings
  default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreductionstate
```

The C# codec reads Bond CompactBinary v1 records inside CloudStore envelopes. It retains schedule
blocks and unknown fields while editing the temperature (settings field 40), preview flag (70),
on/off status (state field 0), manual transition cause (10) and transition time (20). An explicit
false usability flag (state field 30) disables the controls. Older records can omit this flag.

- **Live preview.** A worker serializes adjustments, toggles and external refreshes. It enables
  Night light if needed and writes the temperature with preview active. Releasing the slider
  requests cleanup after a minimum 65 ms preview. Pausing input for about 450 ms also ends an
  adjustment. Turning Night light off, exiting normally and starting up all attempt to clear
  preview. Cleanup retries are bounded. A crash or failed registry access can leave a preview
  active. If the tint persists, check Night light in Windows Settings.
- **Synchronization.** Registry notifications pick up changes from Windows Settings, Quick
  Settings and the schedule. A safety poll runs every 30 seconds with a healthy watcher, or
  every 2 seconds if the watcher fails. While unavailable, Night Tray retries about every 20
  seconds. External reads pause briefly around the app's own changes.
- **Timestamps.** Normal writes use at least the current time, the stored timestamp plus two
  seconds and the last timestamp written for that record plus two seconds. The first settings
  write without a saved timestamp uses a 699-second margin against the stored value. This helps
  Windows recognize rapid changes even if another writer lowered the stored timestamp.
- **Tray input.** The shell sends version 4 notifications to a hidden window. A shell hover
  message and available Night light controls are required to arm a temporary low-level mouse
  hook. It handles wheel input inside the icon bounds. A rectangle alone can refer to the
  overflow chevron. The hook disarms on hover exit or loss of availability. The shell's
  `TaskbarCreated` message triggers icon registration again after Explorer restarts.

## Source and credits

The codec, registry access and controller live in `src/NightTray/Core`. The WinForms controls,
tray integration and artwork live in `src/NightTray/UI`. Run `python tools/make_icons.py` with
Pillow installed to regenerate the executable icon and PNG.

- [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray) by Xander Frangos inspired the
  flyout and scrolling controls. Microsoft PowerToys PowerDisplay inspired the tray hover guard.
- [kvnxiao/win-nightlight-cli](https://github.com/kvnxiao/win-nightlight-cli) provided the
  [registry format research](https://github.com/kvnxiao/win-nightlight-cli/blob/main/docs/nightlight-registry-format.md),
  [Bond format notes](https://github.com/kvnxiao/win-nightlight-cli/blob/main/docs/bond-compact-binary-v1.md)
  and published test fixtures. See [third-party notices](THIRD-PARTY-NOTICES.md) for MIT
  attribution and license text.

Night Tray is copyright (C) 2026 ObnubiladO and distributed under the [GNU General Public License v3.0](LICENSE).
