using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace NightTray.UI;

/// <summary>
/// Owns a notification-area icon backed by a hidden top-level window. Version 4 shell
/// notifications provide clean left-click, middle-click, and context-menu events; the window also
/// receives TaskbarCreated and setting-change broadcasts so the icon survives Explorer restarts.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8001; // WM_APP + 1
    private const uint TrayIconId = 1;
    private const uint WmContextMenu = 0x007B;
    private const uint WmMouseMove = 0x0200;
    private const uint WmMButtonUp = 0x0208;
    private const uint NinSelect = 0x0400; // WM_USER + 0
    private const uint NinKeySelect = 0x0401; // WM_USER + 1
    private const int WmSettingChange = 0x001A;
    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;
    private const uint NotifyIconVersion4 = 4;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;

    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifGuid = 0x20;

    private static readonly Guid IconGuid = CreateIconGuid();

    private readonly TrayMessageWindow _window;
    private readonly uint _taskbarCreatedMessage;
    private readonly System.Windows.Forms.Timer _retryTimer;
    private readonly System.Windows.Forms.Timer _placementTimer;
    private int _placementAttemptsLeft;

    private Icon? _icon;
    private string _toolTip = "Night Tray";
    private bool _visibleRequested;
    private bool _added;
    private bool _disposed;
    private Rectangle? _lastHoverBounds;
    private Rectangle _lastLoggedBounds;
    private long _lastHoverBoundsQuery;

    public TrayIcon()
    {
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
        _window = new TrayMessageWindow(this);
        _window.EnsureHandle();
        _retryTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _retryTimer.Tick += (_, _) => RetryAdd();

        _placementTimer = new System.Windows.Forms.Timer { Interval = 100 };
        _placementTimer.Tick += (_, _) => ProcessPlacementAttempt();
        _window.HandleCreated += (_, _) => RestoreIcon();
    }

    public event Action? Activated;

    public event Action? MiddleClicked;

    public event Action? ContextMenuRequested;

    public event Action? TaskbarRestarted;

    public event Action<string?>? SettingChanged;

    public event Action? DisplayMetricsChanged;

    /// <summary>Raised while the pointer is over the visible tray icon, with its screen bounds.</summary>
    public event Action<Rectangle>? HoverMoved;

    public Rectangle? IconBounds
    {
        get
        {
            if (_disposed || !TryQueryIconBounds(out Rectangle bounds))
            {
                return null;
            }

            if (UiLog.IsEnabled && bounds != _lastLoggedBounds)
            {
                _lastLoggedBounds = bounds;
                UiLog.Info($"Tray icon bounds: {bounds}");
            }

            return bounds;
        }
    }

    public IntPtr HiddenWindowHandle => _window.Handle;

    public void Show()
    {
        if (_disposed)
        {
            return;
        }

        _visibleRequested = true;
        bool ready = _added ? UpdateShellIconAndTip() : TryAddIcon();
        if (!ready)
        {
            _retryTimer.Start();
        }
    }

    public void SetIcon(Icon icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (_disposed)
        {
            icon.Dispose();
            return;
        }

        var old = _icon;
        _icon = icon;
        if (_added && !UpdateShellIconAndTip())
        {
            _retryTimer.Start();
        }

        old?.Dispose();
    }

    public void SetToolTip(string toolTip)
    {
        _toolTip = toolTip ?? string.Empty;
        if (_added && !UpdateShellIconAndTip())
        {
            _retryTimer.Start();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _retryTimer.Stop();
        _retryTimer.Dispose();
        _placementTimer.Stop();
        _placementTimer.Dispose();

        if (_added)
        {
            var data = CreateData(0);
            Shell_NotifyIconW(NimDelete, ref data);
            _added = false;
        }

        _window.Hide();
        _window.Dispose();
        _icon?.Dispose();
        _icon = null;
    }

    internal bool ProcessWindowMessage(ref Message m)
    {
        if (m.Msg == (int)CallbackMessage)
        {
            HandleCallback(m.WParam, m.LParam);
            return true;
        }

        if (_taskbarCreatedMessage != 0 && m.Msg == (int)_taskbarCreatedMessage)
        {
            HandleTaskbarCreated();
            return true;
        }

        if (m.Msg == WmSettingChange)
        {
            string? area = m.LParam == IntPtr.Zero ? null : Marshal.PtrToStringUni(m.LParam);
            try
            {
                SettingChanged?.Invoke(area);
            }
            catch
            {
                // Never let a subscriber break the window procedure.
            }
        }
        else if (m.Msg is WmDisplayChange or WmDpiChanged)
        {
            try
            {
                DisplayMetricsChanged?.Invoke();
            }
            catch
            {
                // Never let a subscriber break the window procedure.
            }
        }

        return false;
    }

    private void HandleCallback(IntPtr wParam, IntPtr lParam)
    {
        if (_disposed)
        {
            return;
        }

        int notification = (int)((long)lParam & 0xFFFF);
        if (UiLog.IsEnabled)
        {
            UiLog.Info($"Tray callback event=0x{notification:X4}");
        }

        switch ((uint)notification)
        {
            case NinSelect:
            case NinKeySelect:
                Activated?.Invoke();
                break;
            case WmMButtonUp:
                MiddleClicked?.Invoke();
                break;
            case WmContextMenu:
                ContextMenuRequested?.Invoke();
                break;
            case WmMouseMove:
                HandleHoverMove();
                break;
        }
    }

    private void HandleHoverMove()
    {
        // The Shell sends this only while the pointer is over the actual icon. Querying the
        // icon rectangle can return a stand-in (the overflow chevron) while the icon is hidden,
        // so never arm anything based on the rectangle alone.
        long now = Stopwatch.GetTimestamp();
        if (_lastHoverBoundsQuery == 0 ||
            now - _lastHoverBoundsQuery >= Stopwatch.Frequency / 4)
        {
            _lastHoverBoundsQuery = now;
            _lastHoverBounds = IconBounds;
        }

        if (_lastHoverBounds is not Rectangle bounds || !NativeMethods.GetCursorPos(out NativeMethods.POINT cursor))
        {
            return;
        }

        if (!bounds.Contains(cursor.X, cursor.Y))
        {
            return;
        }

        try
        {
            HoverMoved?.Invoke(bounds);
        }
        catch (Exception ex)
        {
            UiLog.Error("Tray hover handler failed", ex);
        }
    }

    private void HandleTaskbarCreated()
    {
        if (_disposed || !_visibleRequested)
        {
            return;
        }

        UiLog.Info("TaskbarCreated received");
        RestoreIcon();
        TaskbarRestarted?.Invoke();
    }

    private void RestoreIcon()
    {
        if (_disposed || !_visibleRequested)
        {
            return;
        }

        _added = false;
        if (!TryAddIcon())
        {
            _retryTimer.Start();
        }
    }

    private void RetryAdd()
    {
        if (_disposed || _added || !_visibleRequested)
        {
            _retryTimer.Stop();
            return;
        }

        if (TryAddIcon())
        {
            _retryTimer.Stop();
        }
    }

    private bool TryAddIcon()
    {
        _lastHoverBoundsQuery = 0;
        var data = CreateData(NifMessage | NifIcon | NifTip);
        if (!Shell_NotifyIconW(NimAdd, ref data))
        {
            UiLog.Error($"Shell_NotifyIcon(NIM_ADD) failed (Win32 error {Marshal.GetLastWin32Error()})");
            return false;
        }

        _added = true;
        var version = CreateData(0);
        version.uVersion = NotifyIconVersion4;
        if (!Shell_NotifyIconW(NimSetVersion, ref version))
        {
            UiLog.Error($"Shell_NotifyIcon(NIM_SETVERSION) failed (Win32 error {Marshal.GetLastWin32Error()})");
        }

        // NIM_ADD already supplied the icon and tip. Reapply them after switching versions.
        UpdateShellIconAndTip(allowReadd: false);
        StartPlacementAttempts();
        return true;
    }

    private void StartPlacementAttempts()
    {
        _placementAttemptsLeft = 30;
        _placementTimer.Stop();
        _placementTimer.Start();
    }

    private void ProcessPlacementAttempt()
    {
        if (_disposed || !_added)
        {
            _placementAttemptsLeft = 0;
            _placementTimer.Stop();
            return;
        }

        if (TrayPromotion.TryPromote(IconGuid))
        {
            _placementAttemptsLeft = 0;
            _placementTimer.Stop();
            return;
        }

        _placementAttemptsLeft--;
        if (_placementAttemptsLeft <= 0)
        {
            _placementTimer.Stop();
        }
    }

    private bool UpdateShellIconAndTip(bool allowReadd = true)
    {
        if (_disposed || !_added)
        {
            return false;
        }

        // Without NIF_SHOWTIP the Shell suppresses its stock tooltip in version 4 mode. That lets
        // the icon callback receive mouse-move hover messages, which gate our own tooltip and the
        // transient mouse wheel hook. The text still goes into szTip for accessibility and as a
        // fallback if the Shell chooses to show a tooltip.
        var data = CreateData(NifIcon | NifTip);
        if (Shell_NotifyIconW(NimModify, ref data))
        {
            return true;
        }

        if (!allowReadd)
        {
            return false;
        }

        _added = false;
        return TryAddIcon();
    }

    private NOTIFYICONDATAW CreateData(uint flags)
    {
        return new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _window.Handle,
            uID = TrayIconId,
            uFlags = flags | NifGuid,
            uCallbackMessage = CallbackMessage,
            hIcon = _icon?.Handle ?? IntPtr.Zero,
            szTip = Truncate(_toolTip, 127),
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            uVersion = 0,
            guidItem = IconGuid,
        };
    }

    private bool TryQueryIconBounds(out Rectangle bounds)
    {
        bounds = default;
        if (!_added)
        {
            return false;
        }

        var identifier = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = _window.Handle,
            uID = TrayIconId,
            guidItem = IconGuid,
        };

        int hr = Shell_NotifyIconGetRect(ref identifier, out RECT rect);
        if (hr != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
        {
            return false;
        }

        bounds = new Rectangle(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return true;
    }

    private static Guid CreateIconGuid()
    {
        // A Shell notification icon that uses a GUID is tied by Explorer to the executable that
        // registered it. Deriving the GUID from the executable path keeps it stable across
        // in-place updates and restarts while ensuring that a copy installed elsewhere (or a
        // development build) gets its own identity instead of colliding with the old one.
        string? path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Application.ExecutablePath;
        }

        string key = "NightTray.TrayIcon.v1:" + path.Trim().ToLowerInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        byte[] bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50); // RFC 4122 version 5-style marker
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(bytes);
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    private static extern int Shell_NotifyIconGetRect(
        ref NOTIFYICONIDENTIFIER identifier,
        out RECT iconLocation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private sealed class TrayMessageWindow : Form
    {
        private readonly TrayIcon _owner;

        public TrayMessageWindow(TrayIcon owner)
        {
            _owner = owner;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            Size = new Size(1, 1);
            Text = "NightTray.Hidden";
            ControlBox = false;
            MinimizeBox = false;
            MaximizeBox = false;
        }

        public void EnsureHandle()
        {
            if (!IsHandleCreated)
            {
                CreateHandle();
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!IsHandleCreated)
            {
                CreateHandle();
            }

            base.SetVisibleCore(false);
        }

        protected override void WndProc(ref Message m)
        {
            if (_owner.ProcessWindowMessage(ref m))
            {
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }
    }
}
