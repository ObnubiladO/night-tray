using System.Diagnostics;
using NightTray.Core;
using Timer = System.Windows.Forms.Timer;

namespace NightTray.UI;

// The tray icon's mouse wheel is handled by a transient low-level hook while the pointer is over
// the icon. The hover watcher below detects when the pointer leaves, and the controller turns each
// wheel step into the same low-latency adjustment used by the flyout slider.

/// <summary>
/// Owns the tray icon, the flyout, and the serialized Night Light controller. Keeps the tray
/// presentation in sync with both the flyout and external changes from Windows Settings.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly EventWaitHandle _showEvent;
    private readonly EventWaitHandle _exitEvent;
    private readonly ManualResetEvent _stopListener = new(false);
    private readonly NightLightController _controller;
    private readonly NightTrayPanel _panel;
    private readonly TrayIcon _trayIcon;
    private readonly TrayTooltipForm _trayTooltip;
    private readonly TrayMouseWheelHook _trayWheelHook;
    private readonly SynchronizationContext _uiContext;
    private readonly Font _menuFont;
    private readonly Font _menuBoldFont;
    private readonly Timer _tooltipTimer;
    private readonly Timer _hoverTimer;
    private readonly Thread _showListener;

    private volatile bool _disposed;
    private bool _exiting;
    private bool _systemLight;
    private int _trayIconSize;
    private bool _trayOn;
    private bool _trayMenuOpen;
    private bool _trayHovered;
    private Rectangle _hoverBounds;
    private string _pendingTooltip = string.Empty;

    public TrayApplicationContext(EventWaitHandle showEvent, EventWaitHandle exitEvent, bool startHidden)
    {
        _showEvent = showEvent ?? throw new ArgumentNullException(nameof(showEvent));
        _exitEvent = exitEvent ?? throw new ArgumentNullException(nameof(exitEvent));
        if (SynchronizationContext.Current is null)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }

        _uiContext = SynchronizationContext.Current ??
                     throw new InvalidOperationException("Night Tray requires a UI synchronization context.");

        UiLog.Info("Night Tray starting");

        var floors = new TimestampFloorFile(TimestampFloorFile.DefaultPath);
        var handle = new NightLightHandle(
            new RegistryNightLightStore(),
            startupMargin: true,
            settingsTimestampFloor: floors.Settings,
            stateTimestampFloor: floors.State);
        _controller = new NightLightController(
            handle,
            persistFloors: floors.Save,
            observeRegistry: true,
            syncContext: _uiContext);

        _tooltipTimer = new Timer { Interval = 140 };
        _tooltipTimer.Tick += OnTooltipTimerTick;

        _hoverTimer = new Timer { Interval = 80 };
        _hoverTimer.Tick += OnHoverTimerTick;

        _trayWheelHook = new TrayMouseWheelHook(OnTrayWheelNotches);

        _trayIcon = new TrayIcon();
        _trayTooltip = new TrayTooltipForm();
        _panel = new NightTrayPanel(_controller, () => _trayIcon.IconBounds);
        _menuFont = new Font("Segoe UI Variable Text", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        _menuBoldFont = new Font("Segoe UI Variable Text", 9.75f, FontStyle.Bold, GraphicsUnit.Point);

        _panel.SettingsRequested += ShowSettingsMenu;
        _panel.VisibleChanged += OnPanelVisibleChanged;
        _controller.SnapshotChanged += OnControllerSnapshotChanged;
        _controller.ErrorChanged += OnControllerErrorChanged;
        _trayIcon.Activated += OnTrayActivated;
        _trayIcon.MiddleClicked += OnTrayMiddleClicked;
        _trayIcon.ContextMenuRequested += OnTrayContextMenuRequested;
        _trayIcon.TaskbarRestarted += OnTaskbarRestarted;
        _trayIcon.SettingChanged += OnSystemSettingChanged;
        _trayIcon.DisplayMetricsChanged += OnDisplayMetricsChanged;
        _trayIcon.HoverMoved += OnTrayHoverMoved;

        _systemLight = ThemeSettings.IsSystemLightTheme();
        _trayIconSize = NativeMethods.GetSmallTrayIconSize(_trayIcon.HiddenWindowHandle);
        var initial = _controller.CurrentSnapshot;
        _trayOn = initial.Supported && initial.Active;
        _pendingTooltip = BuildTooltip(initial);
        _trayIcon.SetIcon(NightArt.CreateTrayIcon(_trayOn, ThemePalette.For(_systemLight), _trayIconSize));
        _trayIcon.SetToolTip(_pendingTooltip);
        _trayIcon.Show();

        _showListener = new Thread(ShowListenerLoop)
        {
            IsBackground = true,
            Name = "NightTray.ShowListener",
        };
        _showListener.Start();

        UiLog.Info(
            $"Ready. Supported={initial.Supported} Active={initial.Active} Kelvin={initial.Kelvin} Error={_controller.LastError}");

        if (!startHidden)
        {
            _uiContext.Post(_ =>
            {
                if (!_disposed)
                {
                    _panel.OpenPanel(null);
                }
            }, null);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_exiting)
        {
            _exiting = true;
            Cleanup();
        }

        base.Dispose(disposing);
    }

    private void OnTrayActivated()
    {
        if (_disposed)
        {
            return;
        }

        UiLog.Info("Tray icon activated");
        Point anchor = Cursor.Position;
        bool wasVisible = _panel.Visible;

        // Keep any active tray-hover session alive here. It owns the transient wheel hook, which
        // must keep working while the flyout is open. The panel's VisibleChanged handler handles
        // hiding or restoring the tooltip.
        _uiContext.Post(_ =>
        {
            if (_disposed)
            {
                return;
            }

            if (wasVisible)
            {
                // If the click itself already deactivated and hid the panel, leave it hidden.
                if (_panel.Visible)
                {
                    _panel.ClosePanel();
                }
            }
            else
            {
                _panel.OpenPanel(anchor);
            }
        }, null);
    }

    private void OnTrayMiddleClicked()
    {
        if (_disposed || _trayMenuOpen || _panel.IsMenuOpen)
        {
            return;
        }

        UiLog.Info("Tray icon middle-clicked");
        _uiContext.Post(_ =>
        {
            if (!_disposed && !_trayMenuOpen && !_panel.IsMenuOpen && _controller.CurrentSnapshot.Supported)
            {
                _ = _controller.ToggleAsync();
            }
        }, null);
    }

    private void OnTrayContextMenuRequested()
    {
        if (_disposed || _trayMenuOpen)
        {
            return;
        }

        EndTrayHover();
        if (_panel.Visible)
        {
            _panel.ClosePanel();
        }

        _trayMenuOpen = true;
        var (menu, _) = BuildMenu(fromPanel: false);
        menu.Closed += (_, _) =>
        {
            _trayMenuOpen = false;

            // Never dispose a ToolStripDropDown from inside its own Closed event: the base class
            // still works with the window after raising Closed. Let the current message finish.
            if (!_disposed)
            {
                _uiContext.Post(_ => menu.Dispose(), null);
            }
        };

        // A popup shown by a background process does not receive activation, so clicks outside
        // it would go to whatever window is actually foreground and the menu would stay open.
        // NotifyIcon.ShowContextMenu does the same handoff before showing its context menu.
        bool foreground = NativeMethods.SetForegroundWindow(_trayIcon.HiddenWindowHandle);
        UiLog.Info($"Tray menu foreground={foreground}");
        menu.Show(Cursor.Position);
    }

    private void OnTrayHoverMoved(Rectangle bounds)
    {
        if (_disposed || _trayMenuOpen || _panel.IsMenuOpen)
        {
            return;
        }

        // Only a shell mouse-move proves this is our icon, not the overflow chevron.
        if (_controller.CurrentSnapshot.Supported && (!_trayWheelHook.IsArmed || _hoverBounds != bounds))
        {
            _trayWheelHook.Arm(bounds);
        }

        if (_trayHovered && _hoverBounds == bounds)
        {
            return;
        }

        _hoverBounds = bounds;
        _trayHovered = true;
        _panel.RefreshThemeFromSystem();
        _hoverTimer.Stop();
        _hoverTimer.Start();
        ShowTrayTooltipIfEligible();
    }

    private void OnPanelVisibleChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_panel.Visible)
        {
            _trayTooltip.HideTooltip();
        }
        else if (_trayHovered)
        {
            ShowTrayTooltipIfEligible();
        }
    }

    private void ShowTrayTooltipIfEligible()
    {
        if (_disposed || !_trayHovered || _panel.Visible || _trayMenuOpen || _panel.IsMenuOpen)
        {
            return;
        }

        if (!_hoverBounds.Contains(Cursor.Position))
        {
            return;
        }

        _trayTooltip.ShowFor(_hoverBounds, _pendingTooltip, _panel.Palette);
    }

    private void OnHoverTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || !_trayHovered)
        {
            _hoverTimer.Stop();
            return;
        }

        if (!NativeMethods.GetCursorPos(out NativeMethods.POINT cursor))
        {
            EndTrayHover();
            return;
        }

        // Use the freshly queried icon rectangle, not just the rectangle captured on entry. That
        // way closing the overflow flyout (or moving the icon) retires the hover even if the
        // pointer itself never moves again.
        Rectangle? current = _trayIcon.IconBounds;
        if (current != _hoverBounds || !_hoverBounds.Contains(cursor.X, cursor.Y))
        {
            EndTrayHover();
        }
    }

    private void EndTrayHover()
    {
        if (!_trayHovered)
        {
            return;
        }

        _trayHovered = false;
        _hoverTimer.Stop();
        _trayWheelHook.Disarm();
        _trayTooltip.HideTooltip();
    }

    private void OnTrayWheelNotches(int notches)
    {
        // The hook already validated the pointer. Leaving before dispatch must not
        // discard accepted input. The worker applies deltas in order against the
        // latest snapshot, including flyout edits, external changes and failed writes.
        _uiContext.Post(state =>
        {
            if (!_disposed && _controller.CurrentSnapshot.Supported)
            {
                _ = _controller.AdjustByAsync(notches * NightLightSlider.WheelStep);
            }
        }, null);
    }

    private void OnTaskbarRestarted()
    {
        if (_disposed)
        {
            return;
        }

        UiLog.Info("Taskbar restarted; refreshing tray presentation");
        EndTrayHover();
        RefreshTheme();
    }

    private void OnSystemSettingChanged(string? area)
    {
        if (_disposed)
        {
            return;
        }

        RefreshTheme();
    }

    private void OnDisplayMetricsChanged()
    {
        if (_disposed)
        {
            return;
        }

        RefreshTheme();
    }

    private void RefreshTheme()
    {
        bool light = ThemeSettings.IsSystemLightTheme();
        int iconSize = NativeMethods.GetSmallTrayIconSize(_trayIcon.HiddenWindowHandle);
        if (light != _systemLight || iconSize != _trayIconSize)
        {
            _systemLight = light;
            _trayIconSize = iconSize;
            UpdateTrayIcon();
        }

        if (!_panel.IsDisposed)
        {
            _panel.RefreshThemeFromSystem();
            if (_trayHovered)
            {
                _trayTooltip.UpdateText(_pendingTooltip, _panel.Palette);
            }
        }
    }

    private void OnControllerSnapshotChanged(NightLightSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (!snapshot.Supported)
        {
            _trayWheelHook.Disarm();
        }

        bool on = snapshot.Supported && snapshot.Active;
        if (on != _trayOn)
        {
            _trayOn = on;
            UpdateTrayIcon();
        }

        _pendingTooltip = BuildTooltip(snapshot);

        // The visible custom tooltip must track wheel adjustments at the speed of the registry
        // writes. The timer below is only there to coalesce Shell_NotifyIcon tooltip updates; if
        // the custom tooltip waited for it, fast wheel input would arrive in 140 ms chunks.
        if (_trayHovered)
        {
            _trayTooltip.UpdateText(_pendingTooltip, _panel.Palette);
        }

        if (!_tooltipTimer.Enabled)
        {
            _tooltipTimer.Start();
        }
    }

    private void OnControllerErrorChanged(string? message)
    {
        if (_disposed)
        {
            return;
        }

        if (message is not null)
        {
            UiLog.Error("Night light operation failed: " + message);
        }
    }

    private void OnTooltipTimerTick(object? sender, EventArgs e)
    {
        _tooltipTimer.Stop();
        if (_disposed)
        {
            return;
        }

        _trayIcon.SetToolTip(_pendingTooltip);
        if (_trayHovered)
        {
            _trayTooltip.UpdateText(_pendingTooltip, _panel.Palette);
        }
    }

    private void UpdateTrayIcon()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var icon = NightArt.CreateTrayIcon(_trayOn, ThemePalette.For(_systemLight), _trayIconSize);
            _trayIcon.SetIcon(icon);
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not update tray icon", ex);
        }
    }

    private static string BuildTooltip(NightLightSnapshot snapshot)
    {
        if (!snapshot.Supported)
        {
            return "Night Tray — Night light unavailable";
        }

        if (snapshot.Active)
        {
            return $"Night Tray — Night light on · {StrengthMapping.FormatPercent(snapshot.StrengthPercent)} · {StrengthMapping.FormatKelvin(snapshot.Kelvin)}";
        }

        return $"Night Tray — off · {StrengthMapping.FormatPercent(snapshot.StrengthPercent)}";
    }

    private void ShowSettingsMenu()
    {
        if (_disposed || _panel.IsDisposed || _panel.IsMenuOpen)
        {
            return;
        }

        _panel.IsMenuOpen = true;
        var (menu, wasInvoked) = BuildMenu(fromPanel: true);

        // Closed fires while the drop-down is still unwinding. Handle it on the next message so
        // disposing the menu and re-activating the panel cannot interfere with that unwinding.
        menu.Closed += (_, _) =>
        {
            if (!_disposed)
            {
                _uiContext.Post(_ => OnSettingsMenuClosed(menu, wasInvoked), null);
            }
        };

        Control anchor = _panel.SettingsButton;
        var preferred = menu.GetPreferredSize(Size.Empty);
        float scale = anchor.DeviceDpi / 96f;
        var offset = new Point(
            anchor.Width - preferred.Width,
            -preferred.Height - (int)Math.Round(6f * scale));
        menu.Show(anchor, offset);
    }

    private void OnSettingsMenuClosed(ContextMenuStrip menu, Func<bool> wasInvoked)
    {
        bool invoked = wasInvoked();

        if (!_panel.IsDisposed)
        {
            _panel.IsMenuOpen = false;
            if (_panel.Visible)
            {
                if (invoked || _panel.Bounds.Contains(Cursor.Position))
                {
                    _panel.Reactivate();
                }
                else
                {
                    _panel.ClosePanel();
                }
            }
        }

        menu.Dispose();
    }

    private (ContextMenuStrip Menu, Func<bool> WasInvoked) BuildMenu(bool fromPanel)
    {
        _panel.RefreshThemeFromSystem();
        ThemePalette palette = _panel.Palette;
        bool invoked = false;

        var menu = new ContextMenuStrip
        {
            Renderer = new NightMenuRenderer(palette),
            ShowImageMargin = false,
            ShowCheckMargin = true,
            AutoClose = true,
            DropShadowEnabled = true,
            BackColor = palette.MenuBackground,
            ForeColor = palette.MenuText,
            Font = _menuFont,
            Padding = new Padding(4, 4, 4, 4),
        };

        menu.Opened += (_, _) =>
        {
            if (menu.IsDisposed || menu.Width <= 0 || menu.Height <= 0)
            {
                return;
            }

            float scale = menu.DeviceDpi / 96f;
            using var path = NightArt.RoundedRectangle(
                new RectangleF(0, 0, menu.Width, menu.Height),
                8f * scale);
            menu.Region = new Region(path);
            menu.Invalidate();
        };

        var snapshot = _controller.CurrentSnapshot;

        void Wire(ToolStripItem item, Action action)
        {
            item.Click += (_, _) =>
            {
                invoked = true;
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    UiLog.Error("Menu action failed", ex);
                }
            };
        }

        if (!fromPanel)
        {
            var openItem = new ToolStripMenuItem("Open Night Tray")
            {
                Font = _menuBoldFont,
            };
            Wire(openItem, () => _panel.OpenPanel(Cursor.Position));
            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());
        }

        var nightLightItem = new ToolStripMenuItem("Night light")
        {
            Checked = snapshot.Supported && snapshot.Active,
            Enabled = snapshot.Supported,
        };
        Wire(nightLightItem, () => _ = _controller.ToggleAsync());
        menu.Items.Add(nightLightItem);

        var windowsSettingsItem = new ToolStripMenuItem("Open Windows Night light settings…");
        Wire(windowsSettingsItem, () =>
        {
            _panel.ClosePanel();
            OpenWindowsNightLightSettings();
        });
        menu.Items.Add(windowsSettingsItem);

        var startupItem = new ToolStripMenuItem("Start with Windows")
        {
            Checked = StartupRegistration.IsEnabled(),
        };
        Wire(startupItem, () =>
        {
            bool enable = !StartupRegistration.IsEnabled();
            StartupRegistration.SetEnabled(enable);
            UiLog.Info($"Start with Windows {(enable ? "enabled" : "disabled")}");
        });
        menu.Items.Add(startupItem);

        menu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem("Exit");
        Wire(exitItem, () => _uiContext.Post(_ => ExitApplication(), null));
        menu.Items.Add(exitItem);

        return (menu, () => invoked);
    }

    private static void OpenWindowsNightLightSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:nightlight")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not open Windows Night light settings", ex);
        }
    }

    private void ShowListenerLoop()
    {
        WaitHandle[] handles = [_stopListener, _showEvent, _exitEvent];
        while (!_disposed)
        {
            int signaled;
            try
            {
                signaled = WaitHandle.WaitAny(handles, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                UiLog.Error("Control listener failed", ex);
                break;
            }

            if (_disposed || signaled == 0)
            {
                break;
            }

            if (signaled == 1)
            {
                _uiContext.Post(_ =>
                {
                    if (!_disposed)
                    {
                        _panel.OpenPanel(null);
                    }
                }, null);
            }
            else if (signaled == 2)
            {
                _uiContext.Post(_ =>
                {
                    if (!_disposed)
                    {
                        ExitApplication();
                    }
                }, null);
            }
        }
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        UiLog.Info("Exit requested");
        Cleanup();
        ExitThread();
    }

    private void Cleanup()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopListener.Set();
        _showListener.Join();
        _stopListener.Dispose();

        _controller.SnapshotChanged -= OnControllerSnapshotChanged;
        _controller.ErrorChanged -= OnControllerErrorChanged;
        _panel.SettingsRequested -= ShowSettingsMenu;
        _panel.VisibleChanged -= OnPanelVisibleChanged;
        _trayIcon.Activated -= OnTrayActivated;
        _trayIcon.MiddleClicked -= OnTrayMiddleClicked;
        _trayIcon.ContextMenuRequested -= OnTrayContextMenuRequested;
        _trayIcon.TaskbarRestarted -= OnTaskbarRestarted;
        _trayIcon.SettingChanged -= OnSystemSettingChanged;
        _trayIcon.DisplayMetricsChanged -= OnDisplayMetricsChanged;
        _trayIcon.HoverMoved -= OnTrayHoverMoved;

        _trayHovered = false;
        _hoverTimer.Stop();
        _trayWheelHook.Dispose();
        _tooltipTimer.Stop();

        try
        {
            _panel.AllowClose = true;
            _panel.ClosePanel();
            _panel.Close();
            _panel.Dispose();
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not close the flyout", ex);
        }

        try
        {
            _trayIcon.Dispose();
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not remove the tray icon", ex);
        }

        try
        {
            _trayTooltip.HideTooltip();
            _trayTooltip.Dispose();
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not close the tray tooltip", ex);
        }

        try
        {
            _controller.Dispose();
        }
        catch (Exception ex)
        {
            UiLog.Error("Could not stop the Night light controller", ex);
        }

        _tooltipTimer.Dispose();
        _hoverTimer.Dispose();
        _menuFont.Dispose();
        _menuBoldFont.Dispose();
    }
}
