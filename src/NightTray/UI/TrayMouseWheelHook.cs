using System.Runtime.InteropServices;

namespace NightTray.UI;

/// <summary>
/// Transient low-level mouse wheel hook. It is installed only while the pointer is known to be
/// over the visible tray icon, consumes a notch only inside that icon's bounds, and is removed as
/// soon as the pointer leaves. The Shell does not forward WM_MOUSEWHEEL to notification icons.
/// </summary>
internal sealed class TrayMouseWheelHook : IDisposable
{
    private const int WhMouseLowLevel = 14;
    private const uint WmMouseWheel = 0x020A;

    private readonly Action<int> _onWheelNotches;
    private readonly LowLevelMouseProc _proc;
    private IntPtr _hook;
    private Rectangle _armedBounds;
    private bool _armed;
    private readonly WheelDeltaAccumulator _wheel = new();

    public TrayMouseWheelHook(Action<int> onWheelNotches)
    {
        _onWheelNotches = onWheelNotches ?? throw new ArgumentNullException(nameof(onWheelNotches));
        _proc = HookCallback;
    }

    public bool IsArmed => _armed;

    public void Arm(Rectangle iconBounds)
    {
        if (iconBounds.Width <= 0 || iconBounds.Height <= 0)
        {
            return;
        }

        if (_hook == IntPtr.Zero)
        {
            _hook = SetWindowsHookExW(
                WhMouseLowLevel,
                _proc,
                GetModuleHandleW(null),
                0);

            if (_hook == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                UiLog.Error($"Could not install the tray mouse wheel hook (Win32 error {error})");
                return;
            }
        }

        if (!_armed || _armedBounds != iconBounds)
        {
            _wheel.Reset();
        }

        _armedBounds = iconBounds;
        _armed = true;
    }

    public void Disarm()
    {
        _armed = false;
        _wheel.Reset();

        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        Disarm();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (uint)wParam == WmMouseWheel && _armed)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (_armedBounds.Contains(info.pt.X, info.pt.Y))
            {
                int delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                int notches = _wheel.Accumulate(delta);
                if (notches != 0)
                {
                    try
                    {
                        _onWheelNotches(notches);
                    }
                    catch (Exception ex)
                    {
                        UiLog.Error("Tray wheel handler failed", ex);
                    }
                }

                // Consume the notch so the window under the taskbar does not scroll.
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(
        int idHook,
        LowLevelMouseProc lpfn,
        IntPtr hMod,
        uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hhk,
        int nCode,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);
}
