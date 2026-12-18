using System.Globalization;

namespace NightTray.Core;

/// <summary>
/// Remembers the highest Night Light timestamps this app has written so a later run can keep
/// stamping above them without adding a large startup margin every time. Windows can lower the
/// stored timestamp when another writer is racing, so the persisted floor is what lets a restarted
/// tray app continue winning without pushing the clock far into the future.
/// </summary>
public sealed class TimestampFloorFile
{
    private readonly object _gate = new();
    private readonly string _path;

    public TimestampFloorFile(string path)
    {
        _path = path;
        Load();
    }

    public ulong Settings { get; private set; }

    public ulong State { get; private set; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NightTray",
        "timestamps.txt");

    public void Save(ulong settings, ulong state)
    {
        lock (_gate)
        {
            Settings = Math.Max(Settings, settings);
            State = Math.Max(State, state);

            try
            {
                string? directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string content =
                    "version=1" + Environment.NewLine +
                    "settings=" + Settings.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "state=" + State.ToString(CultureInfo.InvariantCulture) + Environment.NewLine;

                string temp = _path + ".tmp";
                File.WriteAllText(temp, content);
                File.Move(temp, _path, overwrite: true);
            }
            catch
            {
                // Best effort. The registry still retains the latest written timestamp.
            }
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            foreach (string line in File.ReadAllLines(_path))
            {
                int equals = line.IndexOf('=');
                if (equals <= 0)
                {
                    continue;
                }

                string key = line[..equals].Trim();
                string value = line[(equals + 1)..].Trim();
                if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed))
                {
                    continue;
                }

                if (string.Equals(key, "settings", StringComparison.OrdinalIgnoreCase))
                {
                    Settings = parsed;
                }
                else if (string.Equals(key, "state", StringComparison.OrdinalIgnoreCase))
                {
                    State = parsed;
                }
            }
        }
        catch
        {
            // A corrupt or unreadable floor file simply falls back to a startup margin.
            Settings = 0;
            State = 0;
        }
    }
}
