using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Huma.Core.Native;

/// <summary>
/// Programs Windows' Apps folder doesn't list (installed without a Start menu shortcut, or
/// copied in place), so a search finds every program: the installed programs' list (what Settings
/// shows to uninstall), Windows' App Paths (what Win+R finds by name) and the desktop's
/// shortcuts, as PowerToys' Command Palette finds them. Read on the shell's worker, kept a
/// little while, and nothing is written.
/// </summary>
public static partial class InstalledApps
{
    private static readonly TimeSpan MoreKeptFor = TimeSpan.FromMinutes(2);
    private static (DateTime At, List<(string Name, string Program, string? Exe)> Found)? _more;
    /// <summary>Store apps' programs in App Paths ("mspaint" for Paint): the package family, and the file name.</summary>
    private static List<(string Family, string File)> _packaged = new();
    private static readonly Dictionary<string, (DateTime Written, string? Target)> Targets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> Descriptions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Programs' helpers, not programs to open: uninstallers, setups, updaters, crash reporters, servers…</summary>
    private static readonly Regex NotAProgram = new(@"^(unins.*|vc_?redist.*|.*(setup|install|update|crash|report|helper|elevat|maintenance|repair|cleanup|feedback|server|webengineprocess|clicktorun|askpass|proxy|broker).*)\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>What a program says it is, when that's a part of something rather than something to open.</summary>
    private static readonly Regex NotAProgramName = new(@"(redistributable|runtime|\bsdk\b|internal process|worker process|\bcomponent\b|\bhelper\b|\bhandler\b|\bhost\b|\bCOM\b|\.dll$|\.exe$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Folders whose programs aren't opened by name: installers kept for later, Store apps' insides (the Apps folder has those).</summary>
    private static readonly string[] NotFrom = { @"\Package Cache\", @"\Installer\", @"\WindowsApps\", @"\Downloaded Installations\" };

    private static readonly Dictionary<string, bool> Windowed = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex ExeInId = new(@"([^\\/!]+)\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// <paramref name="apps"/> (as <see cref="ReadAsync"/> gave them) with their programs' file
    /// names, then the programs found elsewhere that aren't among them, for searches. Just
    /// <paramref name="apps"/> if the rest can't be read.
    /// </summary>
    public static Task<IReadOnlyList<InstalledApp>> SearchableAsync(IReadOnlyList<InstalledApp> apps) => Task.Run<IReadOnlyList<InstalledApp>>(() =>
    {
        // Not on the apps' worker, which makes Start's icons: the first time it reads a few hundred files.
        lock (MoreLock)
        {
            try { return Searchable(apps); }
            catch (Exception ex)
            {
                Log.Error("Reading the programs outside the Apps folder failed", ex);
                return apps;
            }
        }
    });

    private static readonly object MoreLock = new();

    private static IReadOnlyList<InstalledApp> Searchable(IReadOnlyList<InstalledApp> apps)
    {
        var all = new List<InstalledApp>(apps.Count + 32);
        var programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);  // full paths the apps start
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // and their file names
        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var app in apps)
        {
            var target = app.Shortcut is { } lnk && lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Target(lnk) : null;
            // The program its ID names ("Microsoft.Office.WINWORD.EXE.15", "{…}\App\app.exe"), else its shortcut's.
            var file = ExeInId.Match(app.Id) is { Success: true } m ? m.Groups[1].Value : null;
            if (target is not null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                programs.Add(target);
                fileNames.Add(Path.GetFileNameWithoutExtension(target));
                file ??= Path.GetFileNameWithoutExtension(target);
            }
            if (file is not null) fileNames.Add(file);
            names.Add(app.Name);
            all.Add(file is null || app.FileName is not null ? app : app with { FileName = file });
        }

        var more = More();
        // Store apps found by their programs' names too ("mspaint": Paint), from App Paths.
        foreach (var (family, file) in _packaged)
        {
            var i = all.FindIndex(a => a.FileName is null && a.Id.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase));
            if (i < 0) continue;
            all[i] = all[i] with { FileName = file };
            fileNames.Add(file);
        }
        foreach (var (name, program, exe) in more)
        {
            var file = exe is null ? null : Path.GetFileNameWithoutExtension(exe);
            if (exe is not null && (programs.Contains(exe) || fileNames.Contains(file!))) continue;
            if (names.Contains(name) || names.Contains(Plain(name))) continue;
            names.Add(name);
            if (exe is not null)
            {
                programs.Add(exe);
                fileNames.Add(file!);
            }
            all.Add(new InstalledApp(program, name, null, null, program, file));
        }
        return all;
    }

    /// <summary>The name without what's in brackets or a version at the end ("Mozilla Firefox (x64 en-US)" → "Mozilla Firefox").</summary>
    internal static string Plain(string name) =>
        Regex.Replace(Regex.Replace(name, @"\s*[\(\[].*?[\)\]]", ""), @"\s+v?\d+(\.\d+)*\s*$", "", RegexOptions.CultureInvariant).Trim();

    /// <summary>Every program found outside the Apps folder: its name, what opens it, and its .exe (null for a web link).</summary>
    private static List<(string Name, string Program, string? Exe)> More()
    {
        if (_more is { } kept && DateTime.UtcNow - kept.At < MoreKeptFor) return kept.Found;
        var found = new List<(string, string, string?)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string program, string? exe)
        {
            if (string.IsNullOrWhiteSpace(name) || NotAProgramName.IsMatch(name.Trim())) return;
            if (exe is not null && !Openable(exe)) return;
            if (seen.Add(exe ?? program)) found.Add((name.Trim(), program, exe));
        }
        try
        {
            foreach (var (name, exe) in Uninstall()) Add(name, exe, exe);
            var packaged = new List<(string, string)>();
            foreach (var exe in AppPaths())
            {
                if (PackageFamily(exe) is { } family) packaged.Add((family, Path.GetFileNameWithoutExtension(exe)));
                else Add(Description(exe) ?? Path.GetFileNameWithoutExtension(exe), exe, exe);
            }
            _packaged = packaged;
            foreach (var (name, lnk, exe) in Desktop()) Add(name, lnk, exe);
        }
        catch (Exception ex)
        {
            Log.Error("Reading the programs outside the Apps folder failed", ex);
        }
        _more = (DateTime.UtcNow, found);
        return found;
    }

    private static IEnumerable<(RegistryHive Hive, RegistryView View)> Hives() => new[]
    {
        (RegistryHive.CurrentUser, RegistryView.Default),
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
    };

    /// <summary>Installed programs, as Settings lists them to uninstall, whose icon is their program: its name and .exe.</summary>
    private static IEnumerable<(string Name, string Exe)> Uninstall()
    {
        var list = new List<(string, string)>();
        foreach (var (hive, view) in Hives())
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (key is null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    using var entry = key.OpenSubKey(sub);
                    if (entry?.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                    if (entry.GetValue("SystemComponent") is int hidden && hidden != 0) continue;
                    if (entry.GetValue("ParentKeyName") is not null || entry.GetValue("ReleaseType") is string) continue; // updates
                    if (Exe(entry.GetValue("DisplayIcon") as string) is { } exe) list.Add((name, exe));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return list;
    }

    /// <summary>Programs in Windows' App Paths (found by name in Win+R), outside Windows' own folder.</summary>
    private static IEnumerable<string> AppPaths()
    {
        var list = new List<string>();
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var (hive, view) in Hives())
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
                if (key is null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    using var entry = key.OpenSubKey(sub);
                    if (Exe(entry?.GetValue(null) as string) is { } exe && !exe.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)) list.Add(exe);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return list;
    }

    /// <summary>The desktop's shortcuts (the user's and everyone's) to programs and links: name, shortcut, .exe.</summary>
    private static IEnumerable<(string Name, string Shortcut, string? Exe)> Desktop()
    {
        var list = new List<(string, string, string?)>();
        foreach (var folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
            {
                var extension = Path.GetExtension(file).ToLowerInvariant();
                var name = Path.GetFileNameWithoutExtension(file);
                if (extension == ".lnk")
                {
                    if (Target(file) is { } target && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !NotAProgram.IsMatch(Path.GetFileName(target)))
                        list.Add((name, file, target));
                }
                else if (extension is ".url" or ".appref-ms") list.Add((name, file, null));
            }
        }
        return list;
    }

    /// <summary>
    /// The package family of a Store app's program ("…\WindowsApps\Microsoft.Paint_11.2_x64__8wekyb3d8bbwe\…"
    /// → "Microsoft.Paint_8wekyb3d8bbwe"): what its ID in the Apps folder starts with. Null for other programs.
    /// </summary>
    internal static string? PackageFamily(string exe)
    {
        const string marker = @"\WindowsApps\";
        var at = exe.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var rest = exe[(at + marker.Length)..];
        var slash = rest.IndexOf('\\');
        if (slash <= 0) return null;
        var parts = rest[..slash].Split('_');
        return parts.Length == 5 ? parts[0] + "_" + parts[4] : null; // Name_Version_Architecture_Resource_Publisher
    }

    /// <summary>A program's path from a registry value ("\"C:\…\app.exe\",0", "%ProgramFiles%\…"), if it's an .exe there, not a helper.</summary>
    internal static string? Exe(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = Environment.ExpandEnvironmentVariables(value.Trim());
        if (text.StartsWith('"'))
        {
            var close = text.IndexOf('"', 1);
            text = close > 0 ? text[1..close] : text.Trim('"');
        }
        else
        {
            var at = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            text = text[..(at + 4)];
        }
        if (!text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(text)) return null;
        if (NotAProgram.IsMatch(Path.GetFileName(text))) return null;
        try { return File.Exists(text) ? Path.GetFullPath(text) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// A program people open: with windows of its own (not a console tool, which a search for
    /// programs would only clutter), and not in a folder of installers or Windows' own.
    /// </summary>
    private static bool Openable(string exe)
    {
        if (NotFrom.Any(f => exe.Contains(f, StringComparison.OrdinalIgnoreCase))) return false;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (exe.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        if (Windowed.TryGetValue(exe, out var known)) return known;
        var windowed = Subsystem(exe) == 2; // IMAGE_SUBSYSTEM_WINDOWS_GUI
        Windowed[exe] = windowed;
        return windowed;
    }

    /// <summary>A program file's subsystem from its header (2: windows, 3: console); 0 if it can't be read.</summary>
    internal static int Subsystem(string exe)
    {
        try
        {
            using var file = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024);
            using var reader = new BinaryReader(file);
            if (file.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return 0; // "MZ"
            file.Position = 0x3C;
            var pe = reader.ReadInt32();
            if (pe <= 0 || pe + 0x5E > file.Length) return 0;
            file.Position = pe;
            if (reader.ReadUInt32() != 0x00004550) return 0; // "PE"
            file.Position = pe + 0x5C; // the optional header's Subsystem, the same for 32 and 64 bits
            return reader.ReadUInt16();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>A shortcut's target, read again only when the shortcut changes.</summary>
    private static string? Target(string lnk)
    {
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(lnk); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        if (Targets.TryGetValue(lnk, out var known) && known.Written == written) return known.Target;
        var target = WindowApps.Shortcut(lnk).Target;
        Targets[lnk] = (written, target);
        return target;
    }

    /// <summary>A program's own description of itself ("Microsoft Word"), or its product's name.</summary>
    private static string? Description(string exe)
    {
        if (Descriptions.TryGetValue(exe, out var known)) return known;
        string? text = null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            text = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription.Trim()
                : !string.IsNullOrWhiteSpace(info.ProductName) ? info.ProductName.Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException) { }
        Descriptions[exe] = text;
        return text;
    }
}
