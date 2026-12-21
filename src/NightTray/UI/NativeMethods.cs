using System.Runtime.InteropServices;
using System.Text;

namespace NightTray.UI;

internal static class NativeMethods
{
    private const int SwShow = 5;
    private const uint SpiGetClientAreaAnimation = 0x1042;
    private const int SmCxSmallIcon = 49;
    private const int DefaultDpi = 96;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    /// <summary>
    /// Returns the shell's small icon size in physical pixels for the taskbar's current DPI.
    /// Rendering the tray icon directly at this size avoids Explorer downscaling blur.
    /// </summary>
    public static int GetSmallTrayIconSize(IntPtr fallbackWindow)
    {
        try
        {
            uint dpi = 0;
            IntPtr taskbar = FindWindowW("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero)
            {
                dpi = GetDpiForWindow(taskbar);
            }

            if (dpi == 0 && fallbackWindow != IntPtr.Zero)
            {
                dpi = GetDpiForWindow(fallbackWindow);
            }

            if (dpi == 0)
            {
                dpi = GetDpiForSystem();
            }

            if (dpi == 0)
            {
                dpi = DefaultDpi;
            }

            int size = GetSystemMetricsForDpi(SmCxSmallIcon, dpi);
            if (size > 0)
            {
                return Math.Clamp(size, 16, 128);
            }
        }
        catch
        {
            // Fall back to WinForms system metrics below.
        }

        return Math.Clamp(SystemInformation.SmallIconSize.Width, 16, 128);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint uiAction,
        uint uiParam,
        [MarshalAs(UnmanagedType.Bool)] out bool pvParam,
        uint fWinIni);

    /// <summary>Returns whether Windows client-area animations (reduced motion off) are enabled.</summary>
    public static bool AreClientAreaAnimationsEnabled()
    {
        return !SystemParametersInfoW(SpiGetClientAreaAnimation, 0, out bool enabled, 0) || enabled;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    public static string DescribeWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return "none";
        }

        var className = new StringBuilder(256);
        GetClassNameW(hWnd, className, className.Capacity);
        GetWindowThreadProcessId(hWnd, out uint processId);
        return $"0x{hWnd.ToInt64():X} pid={processId} class='{className}'";
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    /// <summary>
    /// Brings one of this process's top-level windows to the foreground. When another process owns
    /// the foreground window, Windows normally refuses SetForegroundWindow from a background app.
    /// Attaching input queues for the duration of the call removes that restriction without
    /// affecting any other window.
    /// </summary>
    public static void BringToForeground(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        IntPtr foreground = GetForegroundWindow();
        uint foregroundThread = foreground == IntPtr.Zero
            ? 0
            : GetWindowThreadProcessId(foreground, out _);
        uint currentThread = GetCurrentThreadId();
        bool attached = false;

        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            ShowWindow(hWnd, SwShow);
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
            SetFocus(hWnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }
}
