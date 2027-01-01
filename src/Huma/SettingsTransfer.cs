using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Huma;

/// <summary>
/// All of HUMA's settings in one file (.humasettings, a zip of %APPDATA%\HUMA without the log), to
/// keep before uninstalling (which leaves nothing behind) or to take to another PC. Loading one
/// replaces every setting: the file is put aside, HUMA restarts, and it is unpacked before any
/// module reads its settings.
/// </summary>
internal static class SettingsTransfer
{
    public const string Extension = ".humasettings";
    private const string PendingName = "pending-import" + Extension;
    private const int MaxEntries = 20_000;
    private const long MaxBytes = 1L << 30; // 1 GB unpacked: settings, backups and snapshots are far smaller

    /// <summary>What a settings file is recognized by: at least one of these.</summary>
    private static readonly string[] Known = { "huma.json", "theme.json", "Gardens/config.json", "MagicDocks/docks.json" };

    /// <summary>Where the settings live (the tests point it elsewhere).</summary>
    internal static string Folder { get; set; } = HumaPaths.DataFolder;

    private static string PendingPath => Path.Combine(Folder, PendingName);

    /// <summary>HUMA's own backups of every setting (<see cref="SettingsBackups"/>), in the settings folder.</summary>
    public const string BackupsFolderName = "Backups";

    /// <summary>
    /// Not kept: the log, files being written, a file waiting to be loaded, the hidden-taskbar marker,
    /// and HUMA's backups (each is a settings file itself; kept in one, they'd grow every day).
    /// </summary>
    /// <summary>Whether a file in the settings folder (its path in it) goes into a settings file.</summary>
    public static bool Kept(string relative) => !Skipped(relative);

    private static bool Skipped(string relative)
    {
        var name = Path.GetFileName(relative);
        return relative.Replace('\\', '/').StartsWith(BackupsFolderName + "/", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
               || name.Equals(PendingName, StringComparison.OrdinalIgnoreCase)
               || relative.Replace('\\', '/').Equals("MagicDocks/taskbar-hidden", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Writes every setting to <paramref name="file"/> (built aside, then put in place).</summary>
    public static void Export(string file)
    {
        var temp = file + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                if (Directory.Exists(Folder))
                    foreach (var path in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories))
                    {
                        var relative = Path.GetRelativePath(Folder, path).Replace('\\', '/');
                        if (Skipped(relative)) continue;
                        try { zip.CreateEntryFromFile(path, relative, CompressionLevel.Optimal); }
                        catch (IOException ex) { Log.Error($"Leaving {relative} out of the settings file", ex); } // in use
                    }
            }
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>Whether <paramref name="file"/> is a settings file HUMA can load (safe names, sane size, HUMA's files in it).</summary>
    public static bool IsSettingsFile(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return Valid(zip, Path.Combine(Path.GetTempPath(), "huma-check"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Every entry unpacks inside <paramref name="target"/>, there aren't too many or too much, and HUMA's files are there.</summary>
    private static bool Valid(ZipArchive zip, string target)
    {
        if (zip.Entries.Count is 0 or > MaxEntries) return false;
        long total = 0;
        var root = Path.GetFullPath(target).TrimEnd('\\') + "\\";
        foreach (var entry in zip.Entries)
        {
            total += entry.Length;
            if (total > MaxBytes) return false;
            if (entry.FullName.EndsWith('/')) continue; // a folder
            if (entry.FullName.Contains(':')) return false; // a drive, or a file's hidden stream
            string full;
            try { full = Path.GetFullPath(Path.Combine(target, entry.FullName)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false; // "..\" or an absolute path
        }
        return zip.Entries.Any(e => Known.Contains(e.FullName.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Every program, file and address the settings in <paramref name="file"/> could start, for the
    /// user to see before loading them (they may be someone else's).
    /// </summary>
    public static IReadOnlyList<string> Starts(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var found = new List<string>();
        foreach (var entry in zip.Entries)
        {
            // The name as it will be on the disk ("x.json." is x.json there).
            if (!Path.GetFullPath(Path.Combine(Path.GetTempPath(), entry.FullName)).EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            using var reader = new StreamReader(entry.Open());
            found.AddRange(LaunchList.Find(reader.ReadToEnd()));
        }
        return found.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The apps open at another sign-out don't come with the settings: they'd be started by
    /// themselves, seconds after loading, with nobody choosing to. A file that can't be read goes.
    /// </summary>
    private static void ForgetLastSession(string folder)
    {
        var file = Path.Combine(folder, "desktops.json");
        if (!File.Exists(file)) return;
        try
        {
            // Every property but that one, whatever its case and however often it's there.
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var kept = new JsonObject();
            foreach (var property in document.RootElement.EnumerateObject())
                if (!property.Name.Equals("LastSession", StringComparison.OrdinalIgnoreCase)) kept[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            File.WriteAllText(file, kept.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            Log.Error("The desktops' settings in the file to load can't be read; they're left out", ex);
            File.Delete(file);
        }
    }

    /// <summary>Puts <paramref name="file"/> aside to be loaded when HUMA starts again.</summary>
    public static void Stage(string file)
    {
        Directory.CreateDirectory(Folder);
        File.Copy(file, PendingPath, overwrite: true);
    }

    /// <summary>
    /// At start: a settings file put aside replaces every setting. Unpacked next to the folder
    /// first, so a damaged file changes nothing. True: settings were replaced.
    /// </summary>
    public static bool ApplyPending()
    {
        if (!File.Exists(PendingPath)) return false;
        var staging = Folder.TrimEnd('\\') + ".importing";
        try
        {
            HumaPaths.DeleteFolder(staging);
            using (var zip = ZipFile.OpenRead(PendingPath))
            {
                if (!Valid(zip, staging))
                {
                    Log.Error("The settings file to load wasn't one HUMA can use; nothing changed");
                    return false;
                }
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith('/') || Skipped(entry.FullName)) continue;
                    var to = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    entry.ExtractToFile(to, overwrite: true);
                }
            }
            ForgetLastSession(staging);
            Replace(staging);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Error("Loading the settings file failed", ex);
            return false;
        }
        finally
        {
            try { File.Delete(PendingPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Removing the loaded settings file failed", ex); }
            HumaPaths.DeleteFolder(staging);
        }
    }

    /// <summary>
    /// What's in the folder moves aside, then what's in <paramref name="staging"/> moves in; the old goes
    /// only once all the new is in. Anything failing partway puts the old back, so the settings are
    /// always either the old ones or the new ones. The log (which keeps telling what happened) and the
    /// backups (which may be what's being loaded) stay where they are.
    /// </summary>
    private static void Replace(string staging)
    {
        var aside = $"{Folder.TrimEnd('\\')}.replaced {DateTime.Now:yyyy-MM-dd HHmmss}";
        var movedOut = new List<string>();
        var movedIn = new List<string>();
        try
        {
            Directory.CreateDirectory(aside);
            foreach (var path in Directory.EnumerateFileSystemEntries(Folder).ToList())
            {
                var name = Path.GetFileName(path);
                if (Stays(path)) continue;
                Move(path, Path.Combine(aside, name));
                movedOut.Add(name);
            }
            foreach (var path in Directory.EnumerateFileSystemEntries(staging).ToList())
            {
                var name = Path.GetFileName(path);
                Move(path, Path.Combine(Folder, name));
                movedIn.Add(name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Replacing the settings failed partway; the old ones are put back", ex);
            try
            {
                foreach (var name in movedIn) Move(Path.Combine(Folder, name), Path.Combine(staging, name));
                foreach (var name in movedOut) Move(Path.Combine(aside, name), Path.Combine(Folder, name));
                HumaPaths.DeleteFolder(aside);
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Putting the old settings back failed too; they're kept in {aside}", again);
            }
            throw;
        }
        HumaPaths.DeleteFolder(aside);
    }

    private static bool Stays(string path) =>
        Directory.Exists(path)
            ? Path.GetFileName(path).Equals(BackupsFolderName, StringComparison.OrdinalIgnoreCase)
            : path.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || path.Equals(PendingPath, StringComparison.OrdinalIgnoreCase);

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to, overwrite: true);
    }
}
