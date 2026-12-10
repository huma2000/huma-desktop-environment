using System.Globalization;
using System.IO;

namespace Huma;

/// <summary>
/// Every setting, backed up by itself once a day (when something changed since the last backup) to
/// %APPDATA%\HUMA\Backups as a settings file; the newest <see cref="Kept"/> are kept. HUMA's page
/// lists them and loads one back (as a settings file is loaded: HUMA restarts). Uninstalling takes
/// them with everything else: a settings file saved elsewhere is what outlives it.
/// </summary>
internal static class SettingsBackups
{
    public const int Kept = 10;
    private const string DayFormat = "yyyy-MM-dd";
    private const string NowFormat = "yyyy-MM-dd HH-mm-ss";

    private static System.Threading.Timer? _timer;

    public static string Folder => Path.Combine(SettingsTransfer.Folder, SettingsTransfer.BackupsFolderName);

    /// <summary>The host's: a backup a minute after start if today has none, then checked every hour.</summary>
    public static void Start()
    {
        _timer ??= new System.Threading.Timer(_ => Daily(), null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
    }

    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>The backups there are, newest first.</summary>
    public static IReadOnlyList<FileInfo> List()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            return dir.Exists
                ? dir.EnumerateFiles("*" + SettingsTransfer.Extension).OrderByDescending(f => f.LastWriteTimeUtc).ToList()
                : Array.Empty<FileInfo>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<FileInfo>();
        }
    }

    /// <summary>When a backup was made, as its name says (its file's time otherwise).</summary>
    public static DateTime When(FileInfo backup)
    {
        var name = Path.GetFileNameWithoutExtension(backup.Name);
        if (DateTime.TryParseExact(name, NowFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return at;
        return backup.LastWriteTime;
    }

    /// <summary>
    /// Today's backup, unless there is one already or nothing changed since the last. The path made,
    /// or null.
    /// </summary>
    public static string? Daily(DateTime? today = null)
    {
        try
        {
            var day = (today ?? DateTime.Now).Date;
            var backups = List();
            if (backups.Any(b => b.Name.StartsWith(day.ToString(DayFormat, CultureInfo.InvariantCulture), StringComparison.Ordinal))) return null;
            if (backups.FirstOrDefault() is { } last && LastChange() <= last.LastWriteTimeUtc) return null; // the same settings
            if (LastChange() == DateTime.MinValue) return null; // no settings yet
            return Make(Path.Combine(Folder, day.ToString(DayFormat, CultureInfo.InvariantCulture) + SettingsTransfer.Extension));
        }
        catch (Exception ex)
        {
            Log.Error("The daily settings backup failed", ex);
            return null;
        }
    }

    /// <summary>A backup now (before a backup is loaded, or asked for). The path made.</summary>
    public static string Now() =>
        Make(Path.Combine(Folder, DateTime.Now.ToString(NowFormat, CultureInfo.InvariantCulture) + SettingsTransfer.Extension));

    private static readonly object Gate = new(); // the daily one (a timer's thread) and one asked for

    private static string Make(string path)
    {
        lock (Gate) return MakeNow(path);
    }

    private static string MakeNow(string path)
    {
        Directory.CreateDirectory(Folder);
        SettingsTransfer.Export(path);
        foreach (var old in List().Skip(Kept))
        {
            try { old.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error($"Removing the old backup {old.Name} failed", ex); }
        }
        return path;
    }

    /// <summary>When a setting last changed (the newest file a backup would hold); MinValue: there are none.</summary>
    private static DateTime LastChange()
    {
        var folder = SettingsTransfer.Folder;
        if (!Directory.Exists(folder)) return DateTime.MinValue;
        var newest = DateTime.MinValue;
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (!SettingsTransfer.Kept(Path.GetRelativePath(folder, path))) continue;
            var at = File.GetLastWriteTimeUtc(path);
            if (at > newest) newest = at;
        }
        return newest;
    }
}
