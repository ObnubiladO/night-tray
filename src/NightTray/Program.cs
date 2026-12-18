using NightTray.UI;

namespace NightTray;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\NightTray.SingleInstance";
    private const string ShowPanelEventName = @"Local\NightTray.ShowPanel";
    private const string ExitEventName = @"Local\NightTray.Exit";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += OnThreadException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        bool startHidden = args.Any(arg =>
            string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "--hidden", StringComparison.OrdinalIgnoreCase));
        bool exitRequested = args.Any(arg =>
            string.Equals(arg, "--exit", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            if (exitRequested)
            {
                SignalExistingInstance(ExitEventName);
            }
            else if (!startHidden)
            {
                SignalExistingInstance(ShowPanelEventName);
            }

            return 0;
        }

        if (exitRequested)
        {
            return 0;
        }

        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowPanelEventName);
        using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        using var context = new TrayApplicationContext(showEvent, exitEvent, startHidden);
        Application.Run(context);
        return 0;
    }

    private static void SignalExistingInstance(string eventName)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(eventName);
                existing.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(50);
            }
            catch (Exception ex)
            {
                UiLog.Error($"Could not signal the running Night Tray instance ({eventName})", ex);
                return;
            }
        }
    }

    private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
    {
        UiLog.Crash("Unhandled UI exception", e.Exception);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        UiLog.Crash("Unhandled exception", e.ExceptionObject as Exception);
    }
}
