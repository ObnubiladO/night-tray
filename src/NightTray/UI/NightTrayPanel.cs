using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using NightTray.Core;
using Timer = System.Windows.Forms.Timer;

namespace NightTray.UI;

/// <summary>
/// The tray flyout. It contains the Night Light on/off switch and the continuous strength slider.
/// The panel closes when it loses focus, stays anchored to the taskbar corner, and keeps its
/// displayed state in sync with changes made in Windows Settings or Quick Settings.
/// </summary>
internal sealed class NightTrayPanel : Form, IMessageFilter
{
    private const int LogicalWidth = 268;
    private const int LogicalHeight = 150;
    private const int WmMouseWheel = 0x020A;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmRButtonDoubleClick = 0x0206;

    private static readonly string AppVersionLabel = LoadAppVersionLabel();

    private readonly NightLightController _controller;
    private readonly Func<Rectangle?>? _trayIconBoundsProvider;
    private readonly UiFonts _fonts = new();
    private readonly ToggleSwitch _toggle;
    private readonly NightLightSlider _slider;
    private readonly GlyphButton _settingsButton;
    private readonly Timer _reconcileTimer;
    private readonly Timer _reactivateTimer;
    private readonly bool _filterInstalled;

    private ThemePalette _theme;
    private string? _error;
    private bool _active;
    private bool _previewing;
    private bool _supported;
    private bool _hasPendingActive;
    private bool _pendingActive;
    private long _pendingActiveUntil;
    private long _userStrengthUntil;
    private Point? _anchorPoint;
    private bool _positioning;
    private long _activationGraceUntil;
    private int _reactivateAttempts;

    public NightTrayPanel(NightLightController controller, Func<Rectangle?>? trayIconBoundsProvider = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _trayIconBoundsProvider = trayIconBoundsProvider;

        _theme = ThemeSettings.LoadAppPalette();
        var snapshot = controller.CurrentSnapshot;
        _error = controller.LastError;
        _supported = snapshot.Supported;
        _active = snapshot.Active;
        _previewing = snapshot.Previewing;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint,
            true);

        Text = "Night Tray";
        Font = _fonts.Body;
        Icon = LoadWindowIcon();

        _toggle = new ToggleSwitch
        {
            Theme = _theme,
            TabIndex = 0,
            AccessibleName = "Night light",
        };

        _slider = new NightLightSlider
        {
            Theme = _theme,
            TabIndex = 1,
            Value = snapshot.StrengthPercent,
        };

        _settingsButton = new GlyphButton
        {
            Theme = _theme,
            GlyphFont = _fonts.Glyph,
            Glyph = "\uE713",
            TabIndex = 2,
            AccessibleName = "Night Tray settings",
        };

        Controls.Add(_toggle);
        Controls.Add(_slider);
        Controls.Add(_settingsButton);

        _toggle.Toggled += OnToggleToggled;
        _toggle.ProgressChanged += OnToggleProgressChanged;
        _slider.UserValueChanged += OnSliderUserValueChanged;
        _slider.DragEnded += OnSliderDragEnded;
        _settingsButton.Click += OnSettingsButtonClick;

        _controller.SnapshotChanged += OnControllerSnapshotChanged;
        _controller.ErrorChanged += OnControllerErrorChanged;

        _reconcileTimer = new Timer { Interval = 120 };
        _reconcileTimer.Tick += OnReconcileTick;

        _reactivateTimer = new Timer { Interval = 70 };
        _reactivateTimer.Tick += OnReactivateTick;

        Application.AddMessageFilter(this);
        _filterInstalled = true;

        _toggle.SetOn(_supported && _active, animate: false);
        _toggle.Enabled = _supported;
        _slider.Enabled = _supported;
        _slider.ActiveAmount = _supported ? _toggle.Progress : 0f;
    }

    public event Action? SettingsRequested;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsMenuOpen { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AllowClose { get; set; }

    internal Control SettingsButton => _settingsButton;

    internal ToggleSwitch ToggleControl => _toggle;

    internal NightLightSlider SliderControl => _slider;

    internal ThemePalette Palette => _theme;

    public void TogglePanel(Point? anchor = null)
    {
        UiLog.Info($"TogglePanel visible={Visible}");
        if (Visible)
        {
            ClosePanel();
        }
        else
        {
            OpenPanel(anchor);
        }
    }

    public void OpenPanel(Point? anchor = null)
    {
        if (IsDisposed)
        {
            return;
        }

        UiLog.Info($"OpenPanel anchor={anchor}");
        _anchorPoint = anchor;
        RefreshThemeFromSystem();
        _error = _controller.LastError;
        ApplySnapshot(_controller.CurrentSnapshot, force: true);

        // Create the handle here so DPI and layout are settled before the panel is positioned.
        _ = Handle;
        ApplyDpiMetrics();
        PositionNearTray();

        _activationGraceUntil = Stopwatch.GetTimestamp() + (long)(0.65 * Stopwatch.Frequency);
        _reactivateAttempts = 0;

        if (!Visible)
        {
            Show();
        }

        Reactivate();
        _reactivateTimer.Stop();
        _reactivateTimer.Start();
        Invalidate();
        UiLog.Info($"OpenPanel done visible={Visible} focus={ContainsFocus} bounds={Bounds}");
    }

    public void ClosePanel()
    {
        if (IsDisposed)
        {
            return;
        }

        UiLog.Info("ClosePanel");
        _slider.CancelDrag();
        if (Visible)
        {
            Hide();
        }

        _hasPendingActive = false;
        _toggle.SetOn(_supported && _active, animate: false);
        _slider.ActiveAmount = _supported ? _toggle.Progress : 0f;
    }

    public void Reactivate()
    {
        if (IsDisposed || !Visible)
        {
            return;
        }

        Activate();
        NativeMethods.BringToForeground(Handle);

        // Opening the flyout should not make a control look pressed or focused until the user
        // navigates with Tab or the keyboard.
        ActiveControl = null;
    }

    public void RefreshThemeFromSystem()
    {
        var theme = ThemeSettings.LoadAppPalette();
        if (theme.IsLight == _theme.IsLight)
        {
            return;
        }

        _theme = theme;
        _toggle.Theme = theme;
        _slider.Theme = theme;
        _settingsButton.Theme = theme;
        BackColor = theme.PanelBottom;
        Invalidate();
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (!Visible || IsDisposed)
        {
            return false;
        }

        if (m.Msg is WmRButtonDown or WmRButtonDoubleClick or WmRButtonUp)
        {
            if (!_supported || IsMenuOpen || _slider.IsDragging || !IsMessageInsidePanel(m))
            {
                return false;
            }

            // Keep the entire gesture out of child controls. A delivered down can
            // capture the mouse and synthesize a Click on release (e.g. the gear).
            if (m.Msg == WmRButtonUp)
            {
                _toggle.ToggleFromUser();
            }

            return true;
        }

        if (m.Msg != WmMouseWheel || !_slider.Enabled || IsMenuOpen)
        {
            return false;
        }

        int x = unchecked((short)((long)m.LParam & 0xFFFF));
        int y = unchecked((short)(((long)m.LParam >> 16) & 0xFFFF));
        if (!Bounds.Contains(x, y))
        {
            return false;
        }

        int delta = unchecked((short)(((long)m.WParam >> 16) & 0xFFFF));
        _slider.ApplyWheelDelta(delta);
        return true;
    }

    private bool IsMessageInsidePanel(Message m)
    {
        int x = unchecked((short)((long)m.LParam & 0xFFFF));
        int y = unchecked((short)(((long)m.LParam >> 16) & 0xFFFF));
        var screenPoint = new NativeMethods.POINT { X = x, Y = y };
        if (!NativeMethods.ClientToScreen(m.HWnd, ref screenPoint))
        {
            return false;
        }

        return Bounds.Contains(screenPoint.X, screenPoint.Y);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDpiMetrics();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiMetrics();
        if (Visible)
        {
            PositionNearTray();
        }

        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (IsHandleCreated && !_positioning)
        {
            UpdateRoundedRegion();
            LayoutChildren();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!Visible || IsMenuOpen || _slider.IsDragging)
        {
            return;
        }

        // Hovering or clicking a notification icon can make the taskbar take foreground for a
        // moment. If the pointer is still on our tray icon, treat that as activation churn rather
        // than a click-away, and take focus back. A tray click that is intended to close the panel
        // is handled explicitly by the tray icon's activation callback.
        Rectangle? trayIconBounds = _trayIconBoundsProvider?.Invoke();
        if (trayIconBounds is Rectangle iconBounds && iconBounds.Contains(Cursor.Position))
        {
            UiLog.Info("Deactivate while pointer is on the tray icon; keeping panel open");
            long nowTicks = Stopwatch.GetTimestamp();
            _activationGraceUntil = Math.Max(_activationGraceUntil, nowTicks + (long)(0.5 * Stopwatch.Frequency));
            _reactivateAttempts = 0;
            _reactivateTimer.Stop();
            _reactivateTimer.Start();
            return;
        }

        if (UiLog.IsEnabled)
        {
            UiLog.Info($"Panel deactivated; hiding (foreground={NativeMethods.DescribeWindow(NativeMethods.GetForegroundWindow())})");
        }

        ClosePanel();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !AllowClose)
        {
            e.Cancel = true;
            ClosePanel();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            ClosePanel();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        using var brush = new LinearGradientBrush(
            ClientRectangle,
            _theme.PanelTop,
            _theme.PanelBottom,
            90f);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        int width = ClientSize.Width;
        float activeAmount = _supported ? _toggle.Progress : 0f;

        // App tile mirroring the bedside lamp's lit/wireframe state transition.
        var tile = new RectangleF(S(14), S(9), S(30), S(30));
        NightArt.DrawAppTile(g, tile, S(8), _theme.IsLight, activeAmount);

        // App title and discreet version label centered vertically with the tile and toggle.
        const string titleText = "Night Tray";
        int headerTextWidth = width - S(122);
        var titleRect = new Rectangle(S(52), S(9), headerTextWidth, S(30));
        TextRenderer.DrawText(
            g,
            titleText,
            _fonts.Display,
            titleRect,
            _theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (!string.IsNullOrEmpty(AppVersionLabel))
        {
            const TextFormatFlags measureFlags =
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            Size titleSize = TextRenderer.MeasureText(g, titleText, _fonts.Display, new Size(headerTextWidth, S(30)), measureFlags);
            int versionLeft = titleRect.Left + titleSize.Width + S(5);
            int versionWidth = titleRect.Right - versionLeft;
            if (versionWidth > S(16))
            {
                var versionRect = new Rectangle(versionLeft, S(18), versionWidth, S(16));
                TextRenderer.DrawText(
                    g,
                    AppVersionLabel,
                    _fonts.Version,
                    versionRect,
                    _theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        // Strength label and large percentage value.
        var strengthRow = new Rectangle(S(14), S(44), width - S(28), S(28));
        TextRenderer.DrawText(
            g,
            "Strength",
            _fonts.TitleSmall,
            strengthRow,
            _theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(
            g,
            StrengthMapping.FormatPercent(_slider.Value),
            _fonts.Value,
            strengthRow,
            _theme.TextPrimary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        // Slider end labels.
        var captionRow = new Rectangle(S(14), S(97), width - S(28), S(15));
        TextRenderer.DrawText(
            g,
            "Cool · 6500 K",
            _fonts.Caption,
            captionRow,
            _theme.TextTertiary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(
            g,
            "Warm · 1200 K",
            _fonts.Caption,
            captionRow,
            _theme.TextTertiary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        float s = DeviceDpi / 96f;

        // Footer: status messages for errors/unsupported hardware/external preview, otherwise input hints.
        bool showExternalPreview = _error is null && _supported && _previewing && !_active;
        bool showStatus = _error is not null || !_supported || showExternalPreview;
        if (showStatus)
        {
            string footerText = BuildStatusMessage();
            bool highlight = _supported && (_error is not null || showExternalPreview);
            Color dotColor = highlight ? _theme.AccentEnd : _theme.TextTertiary;
            float dotRadius = 2.75f * s;
            float dotCenterX = S(18);
            float dotCenterY = S(128);
            using (var dotBrush = new SolidBrush(dotColor))
            {
                g.FillEllipse(dotBrush, dotCenterX - dotRadius, dotCenterY - dotRadius, dotRadius * 2f, dotRadius * 2f);
            }

            var footerRect = new Rectangle(S(27), S(116), width - S(27) - S(14) - S(24) - S(8), S(24));
            TextRenderer.DrawText(
                g,
                footerText,
                _fonts.Footer,
                footerRect,
                _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else
        {
            DrawFooterHints(g, activeAmount);
        }

        // Border on top, matching the rounded region.
        using var borderPath = NightArt.RoundedRectangle(
            new RectangleF(0.5f * s, 0.5f * s, ClientSize.Width - s, ClientSize.Height - s),
            S(9) - 0.5f * s);
        using var borderPen = new Pen(_theme.PanelBorder, Math.Max(1f, s));
        g.DrawPath(borderPen, borderPath);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toggle.ProgressChanged -= OnToggleProgressChanged;
            _controller.SnapshotChanged -= OnControllerSnapshotChanged;
            _controller.ErrorChanged -= OnControllerErrorChanged;
            if (_filterInstalled)
            {
                Application.RemoveMessageFilter(this);
            }

            _reconcileTimer.Stop();
            _reconcileTimer.Dispose();
            _reactivateTimer.Stop();
            _reactivateTimer.Dispose();
        }

        base.Dispose(disposing);

        if (disposing)
        {
            _fonts.Dispose();
        }
    }

    private void ApplyDpiMetrics()
    {
        int width = S(LogicalWidth);
        int height = S(LogicalHeight);
        if (ClientSize.Width != width || ClientSize.Height != height)
        {
            ClientSize = new Size(width, height);
        }

        UpdateRoundedRegion();
        LayoutChildren();
    }

    private void UpdateRoundedRegion()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        using var path = NightArt.RoundedRectangle(ClientRectangle, S(9));
        Region = new Region(path);
    }

    private void LayoutChildren()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        int width = ClientSize.Width;
        _toggle.Bounds = new Rectangle(width - S(14) - S(48), S(10), S(48), S(28));
        _slider.Bounds = new Rectangle(S(14), S(69), width - S(28), S(29));
        _settingsButton.Bounds = new Rectangle(width - S(14) - S(24), S(116), S(24), S(24));
    }

    private void PositionNearTray()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        Screen screen = _anchorPoint is Point anchor
            ? Screen.FromPoint(anchor)
            : Screen.PrimaryScreen ?? Screen.AllScreens[0];

        Rectangle bounds = screen.Bounds;
        Rectangle work = screen.WorkingArea;
        int margin = S(12);

        int x;
        int y;
        if (work.Bottom < bounds.Bottom)
        {
            // Bottom taskbar.
            x = work.Right - Width - margin;
            y = work.Bottom - Height - S(8);
        }
        else if (work.Top > bounds.Top)
        {
            // Top taskbar.
            x = work.Right - Width - margin;
            y = work.Top + S(8);
        }
        else if (work.Left > bounds.Left)
        {
            // Left taskbar.
            x = work.Left + S(8);
            y = work.Bottom - Height - margin;
        }
        else if (work.Right < bounds.Right)
        {
            // Right taskbar.
            x = work.Right - Width - S(8);
            y = work.Bottom - Height - margin;
        }
        else
        {
            // Auto-hidden taskbar or no reserved strip.
            x = bounds.Right - Width - margin;
            y = bounds.Bottom - Height - margin;
        }

        int minX = work.Left + S(4);
        int maxX = Math.Max(minX, work.Right - Width - S(4));
        int minY = work.Top + S(4);
        int maxY = Math.Max(minY, work.Bottom - Height - S(4));
        _positioning = true;
        try
        {
            Location = new Point(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
        }
        finally
        {
            _positioning = false;
        }
    }

    private string BuildStatusMessage()
    {
        if (_error is not null)
        {
            return _error;
        }

        if (!_supported)
        {
            return "Night light isn't available on this PC";
        }

        if (_previewing && !_active)
        {
            return "Previewing Night light";
        }

        return string.Empty;
    }

    private void DrawFooterHints(Graphics g, float activeAmount)
    {
        const string scrollHint = "Scroll: adjust";
        const string rightClickHint = "Right-click: on/off";
        const TextFormatFlags textFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        const TextFormatFlags measureFlags =
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        Size scrollSize = TextRenderer.MeasureText(g, scrollHint, _fonts.Caption, new Size(4096, 1024), measureFlags);
        Size rightClickSize = TextRenderer.MeasureText(g, rightClickHint, _fonts.Caption, new Size(4096, 1024), measureFlags);
        int iconWidth = S(13);
        int iconHeight = S(17);
        int footerTop = S(116);
        int footerHeight = S(24);
        int iconTop = footerTop + (footerHeight - iconHeight) / 2;
        int iconTextGap = S(3);
        int groupGap = S(8);
        int x = S(14);

        NightArt.DrawScrollHintIcon(g, new RectangleF(x, iconTop, iconWidth, iconHeight), _theme, activeAmount);
        x += iconWidth + iconTextGap;
        TextRenderer.DrawText(
            g,
            scrollHint,
            _fonts.Caption,
            new Rectangle(x, footerTop, scrollSize.Width + S(2), footerHeight),
            _theme.TextSecondary,
            textFlags);
        x += scrollSize.Width + groupGap;

        NightArt.DrawRightClickHintIcon(g, new RectangleF(x, iconTop, iconWidth, iconHeight), _theme, activeAmount);
        x += iconWidth + iconTextGap;
        TextRenderer.DrawText(
            g,
            rightClickHint,
            _fonts.Caption,
            new Rectangle(x, footerTop, rightClickSize.Width + S(2), footerHeight),
            _theme.TextSecondary,
            textFlags);
    }

    private void SetPendingActive(bool target)
    {
        _pendingActive = target;
        _hasPendingActive = true;
        _pendingActiveUntil = Stopwatch.GetTimestamp() +
                             (long)(2.0 * Stopwatch.Frequency);
    }

    private void OnToggleToggled(object? sender, EventArgs e)
    {
        if (!_supported)
        {
            return;
        }

        bool target = _toggle.IsOn;
        _active = target;
        SetPendingActive(target);
        _ = _controller.SetActiveAsync(target);
        Invalidate();
    }

    private void OnToggleProgressChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        _slider.ActiveAmount = _supported ? _toggle.Progress : 0f;
        Invalidate();
    }

    private void OnSliderUserValueChanged(int value)
    {
        if (!_supported)
        {
            return;
        }

        _userStrengthUntil = Stopwatch.GetTimestamp() + (long)(0.15 * Stopwatch.Frequency);

        if (!_active)
        {
            _active = true;
            _toggle.SetOn(true, animate: true);
            SetPendingActive(true);
        }

        _ = _controller.BeginOrContinueAdjustmentAsync(value);
        Invalidate();
    }

    private void OnSliderDragEnded(object? sender, EventArgs e)
    {
        _userStrengthUntil = 0;
        _ = _controller.FinishAdjustmentNowAsync();
        ScheduleReconcile();
    }

    private void OnSettingsButtonClick(object? sender, EventArgs e)
    {
        SettingsRequested?.Invoke();
    }

    private void OnControllerSnapshotChanged(NightLightSnapshot snapshot)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => ApplySnapshot(snapshot)));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        ApplySnapshot(snapshot);
    }

    private void OnControllerErrorChanged(string? message)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action<string?>(OnControllerErrorChanged), message);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        _error = message;
        if (message is not null)
        {
            _hasPendingActive = false;
            _userStrengthUntil = 0;
            // OnSliderDragEnded schedules a reconcile pass from the controller snapshot after capture ends.
            if (!_slider.IsDragging)
            {
                ApplySnapshot(_controller.CurrentSnapshot, force: true);
            }
        }

        Invalidate();
    }

    private void ApplySnapshot(NightLightSnapshot snapshot, bool force = false)
    {
        if (!force && _slider.IsDragging)
        {
            return;
        }

        _supported = snapshot.Supported;

        bool holdStrength = false;
        if (!force && _userStrengthUntil != 0 && Stopwatch.GetTimestamp() < _userStrengthUntil)
        {
            if (snapshot.StrengthPercent == _slider.Value)
            {
                _userStrengthUntil = 0;
            }
            else
            {
                holdStrength = true;
            }
        }
        else
        {
            _userStrengthUntil = 0;
        }

        bool active = snapshot.Active;
        if (!snapshot.Supported)
        {
            _hasPendingActive = false;
        }
        else if (_hasPendingActive)
        {
            if (snapshot.Active == _pendingActive)
            {
                _hasPendingActive = false;
            }
            else if (Stopwatch.GetTimestamp() < _pendingActiveUntil)
            {
                active = _pendingActive;
            }
            else
            {
                _hasPendingActive = false;
            }
        }

        _active = active;
        _previewing = snapshot.Previewing;
        if (!holdStrength)
        {
            _slider.Value = snapshot.StrengthPercent;
        }

        _toggle.SetOn(_supported && _active, animate: Visible && _supported);
        _toggle.Enabled = _supported;
        _slider.Enabled = _supported;
        _slider.ActiveAmount = _supported ? _toggle.Progress : 0f;
        Invalidate();
    }

    private void OnReconcileTick(object? sender, EventArgs e)
    {
        _reconcileTimer.Stop();
        if (IsDisposed || _slider.IsDragging)
        {
            return;
        }

        ApplySnapshot(_controller.CurrentSnapshot, force: true);
    }

    private void OnReactivateTick(object? sender, EventArgs e)
    {
        _reactivateTimer.Stop();
        if (IsDisposed || !Visible)
        {
            _reactivateAttempts = 0;
            return;
        }

        if (NativeMethods.GetForegroundWindow() == Handle)
        {
            _reactivateAttempts = 0;
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_reactivateAttempts >= 8 || (now >= _activationGraceUntil && _reactivateAttempts >= 2))
        {
            UiLog.Info("Could not keep the panel active; hiding");
            ClosePanel();
            return;
        }

        if (now >= _activationGraceUntil + (long)(0.4 * Stopwatch.Frequency))
        {
            UiLog.Info("Could not activate the panel; hiding");
            ClosePanel();
            return;
        }

        _reactivateAttempts++;
        Reactivate();
        _reactivateTimer.Start();
    }

    private void ScheduleReconcile()
    {
        _reconcileTimer.Stop();
        _reconcileTimer.Start();
    }

    private int S(float logicalPixels)
    {
        return (int)Math.Round(logicalPixels * DeviceDpi / 96.0);
    }

    private static string LoadAppVersionLabel()
    {
        Assembly assembly = typeof(NightTrayPanel).Assembly;
        string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return FormatVersionLabel(info, assembly.GetName().Version);
    }

    internal static string FormatVersionLabel(string? informationalVersion, Version? assemblyVersion)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            int plus = informationalVersion.IndexOf('+');
            string clean = (plus >= 0 ? informationalVersion[..plus] : informationalVersion).Trim();
            if (!string.IsNullOrEmpty(clean))
            {
                return clean.StartsWith('v') || clean.StartsWith('V') ? clean : "v" + clean;
            }
        }

        return assemblyVersion is null
            ? string.Empty
            : $"v{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(0, assemblyVersion.Build)}";
    }

    private static Icon LoadWindowIcon()
    {
        try
        {
            using var stream = typeof(NightTrayPanel).Assembly.GetManifestResourceStream("NightTray.Assets.night-tray.ico");
            if (stream is not null)
            {
                return new Icon(stream);
            }
        }
        catch
        {
            // Fall through to the system icon.
        }

        return SystemIcons.Application;
    }
}
