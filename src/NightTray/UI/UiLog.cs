using System.Text;

namespace NightTray.UI;

/// <summary>Opt-in diagnostics and a separate, minimal record of unhandled exceptions.</summary>
internal static class UiLog
{
    private const int DiagnosticLimit = 256 * 1024;
    private const int CrashLimit = 64 * 1024;
    private const int MaxEntryChars = 16 * 1024;

    public static bool IsEnabled { get; } =
        string.Equals(Environment.GetEnvironmentVariable("NIGHTTRAY_LOG"), "1", StringComparison.Ordinal);

    private static readonly object Gate = new();

    public static void Info(string message)
    {
        if (IsEnabled)
        {
            Write("night-tray.log", DiagnosticLimit, "INFO", message);
        }
    }

    public static void Error(string message, Exception? exception = null)
    {
        if (IsEnabled)
        {
            Write("night-tray.log", DiagnosticLimit, "ERROR", exception is null ? message : $"{message}: {exception}");
        }
    }

    public static void Crash(string context, Exception? exception)
    {
        // Avoid exception.Data, inner exception dumps and application/registry state.
        string details = exception is null
            ? context
            : $"{context}: {exception.GetType().FullName}: {exception.Message}{Environment.NewLine}{exception.StackTrace}";
        Write("crash.log", CrashLimit, "CRASH", details);
    }

    private static void Write(string file, int limit, string level, string message)
    {
        try
        {
            if (message.Length > MaxEntryChars)
            {
                message = message[..MaxEntryChars] + "…";
            }

            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NightTray");
            string path = Path.Combine(directory, file);
            string line = $"{DateTimeOffset.Now:O} {level} {message}{Environment.NewLine}";
            lock (Gate)
            {
                Directory.CreateDirectory(directory);
                using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                if (stream.Length + Encoding.UTF8.GetByteCount(line) > limit)
                {
                    stream.SetLength(0);
                }

                stream.Position = stream.Length;
                stream.Write(Encoding.UTF8.GetBytes(line));
            }
        }
        catch
        {
            // Diagnostics must never interfere with the tray app.
        }
    }
}
