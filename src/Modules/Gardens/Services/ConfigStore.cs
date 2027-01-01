using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gardens.Models;

namespace Gardens.Services;

public sealed class ConfigStore : SettingsStore<AppConfig>
{
    public ConfigStore() { }

    /// <summary>A store in another folder (for tests).</summary>
    internal ConfigStore(string folder) => Folder = folder;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Folder { get; } = HumaPaths.ModuleFolder("Gardens");

    public string ConfigPath => Path.Combine(Folder, "config.json");
    public string SnapshotFolder => Path.Combine(Folder, "snapshots");
    public string BackupFolder => Path.Combine(Folder, "backups");

    /// <summary>Daily backups kept: the newest ones, however long ago they were made.</summary>
    public const int BackupsKept = 7;

    /// <summary>Set when the settings file couldn't be read and a backup was used instead (its date).</summary>
    public DateTime? RecoveredFrom { get; private set; }

    /// <summary>
    /// The settings file was there and couldn't be read or copied aside (held by another program): nothing
    /// is saved over it until it's been kept, so settings that may be fine are never replaced by a backup.
    /// </summary>
    private bool _unkept;

    /// <summary>
    /// The settings. If the file is there but can't be read (damaged, cut short), it's kept aside and the
    /// newest backup that reads is used, so a broken file never means starting over with no gardens. One
    /// held by another program is tried again for a moment first.
    /// </summary>
    protected override AppConfig Read()
    {
        if (!File.Exists(ConfigPath)) return new AppConfig { Desktop = DesktopLook.DrawnByHde }; // new settings: HDE's own desktop
        for (var tries = 1; ; tries++)
        {
            try
            {
                if (JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Json) is { } config) return config;
                break;
            }
            catch (IOException) when (tries < 5)
            {
                Thread.Sleep(100 * tries); // most likely a scan or a sync holding it for a moment
            }
            catch (Exception ex)
            {
                Log.Error($"Could not read {ConfigPath}", ex);
                break;
            }
        }

        _unkept = true;
        KeepUnread();

        foreach (var backup in ListBackups())
        {
            if (LoadFrom(backup) is not { } restored) continue;
            RecoveredFrom = BackupDate(backup);
            Log.Error($"Settings restored from the backup {backup}.");
            return restored;
        }
        return new AppConfig();
    }

    public AppConfig? LoadFrom(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Json);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read {path}", ex);
            return null;
        }
    }

    /// <summary>Saves the settings, unless the file that couldn't be read can't be kept aside yet.</summary>
    public void Save(AppConfig config)
    {
        if (!KeepUnread()) return;
        SaveTo(ConfigPath, config);
    }

    /// <summary>The file that couldn't be read, copied aside; false while it can't be (nothing may be written over it).</summary>
    private bool KeepUnread()
    {
        if (!_unkept) return true;
        try
        {
            if (File.Exists(ConfigPath))
            {
                var broken = Path.Combine(Folder, $"config.broken {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
                File.Copy(ConfigPath, broken, overwrite: true);
                Log.Error($"The settings file could not be read; it was kept as {broken}.");
            }
            _unkept = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not keep the unreadable settings file, so it isn't saved over", ex);
            return false;
        }
    }

    public void SaveTo(string path, AppConfig config)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Once a day, before the settings are first saved that day, the file as it is is copied to the
    /// backups (if it reads: a damaged file never pushes out a good backup). Only the newest
    /// <see cref="BackupsKept"/> are kept. Cheap when today's backup already exists.
    /// </summary>
    public void BackUpIfDue(DateTime today)
    {
        try
        {
            var path = BackupPath(today);
            if (File.Exists(path) || !File.Exists(ConfigPath) || LoadFrom(ConfigPath) is null) return;
            Directory.CreateDirectory(BackupFolder);
            File.Copy(ConfigPath, path + ".tmp", overwrite: true);
            File.Move(path + ".tmp", path, overwrite: true);
            foreach (var old in ListBackups().Skip(BackupsKept)) File.Delete(old);
        }
        catch (Exception ex)
        {
            Log.Error("Backing up the settings failed", ex);
        }
    }

    public string BackupPath(DateTime day) => Path.Combine(BackupFolder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");

    /// <summary>Newest first.</summary>
    public IEnumerable<string> ListBackups() =>
        Directory.Exists(BackupFolder)
            ? Directory.GetFiles(BackupFolder, "*.json").Where(f => BackupDate(f) is not null).OrderByDescending(f => f, StringComparer.Ordinal)
            : Enumerable.Empty<string>();

    /// <summary>The day a backup was made, from its name (yyyy-MM-dd.json); null for any other file.</summary>
    public static DateTime? BackupDate(string path) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var day) ? day : null;

    public string SaveSnapshot(AppConfig config)
    {
        var path = Path.Combine(SnapshotFolder, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".json");
        SaveTo(path, config);
        return path;
    }

    public IEnumerable<string> ListSnapshots() =>
        Directory.Exists(SnapshotFolder)
            ? Directory.GetFiles(SnapshotFolder, "*.json").OrderByDescending(f => f)
            : Enumerable.Empty<string>();
}
