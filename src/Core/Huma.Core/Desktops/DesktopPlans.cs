using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Huma.Core;

/// <summary>A rectangle in screen pixels, as saved.</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    [JsonIgnore] public int Width => Right - Left;
    [JsonIgnore] public int Height => Bottom - Top;
}

/// <summary>How a window of an app set is shown.</summary>
public enum SetWindowState { Normal, Maximized, Minimized }

/// <summary>
/// A window rule (v0.36; v0.35 had only the desktop): what happens to each new window of an app as
/// it opens: its desktop, its screen, place and size, maximized or minimized, on top, on every
/// desktop. What a rule leaves unset, the window does as it likes.
/// </summary>
public sealed class WindowRule
{
    /// <summary>The app's ID (store apps, and programs that give one); matched first.</summary>
    public string? AppId { get; set; }

    /// <summary>The program's path, for apps with no ID of their own.</summary>
    public string? Program { get; set; }

    /// <summary>The app's name, as shown.</summary>
    public string Title { get; set; } = "";

    /// <summary>The desktop, by its ID; if it's gone, by its name. Empty ID and name: wherever it opens.</summary>
    public Guid DesktopId { get; set; }

    public string DesktopName { get; set; } = "";

    /// <summary>The rule moves windows to a desktop (rules of v0.35 always do).</summary>
    [JsonIgnore] public bool HasDesktop => DesktopId != Guid.Empty || DesktopName.Length > 0;

    /// <summary>The visible frame to put the window on (taken from one of its windows); null: where it opens.</summary>
    public ScreenRect? Frame { get; set; }

    /// <summary>The screen of <see cref="Frame"/> (its device name), and that screen's work area then: on another screen setup, it goes in proportion.</summary>
    public string? Screen { get; set; }

    public ScreenRect ScreenWork { get; set; }

    /// <summary>Shown normal, maximized or minimized; null: as it opens.</summary>
    public SetWindowState? State { get; set; }

    /// <summary>Kept above other windows.</summary>
    public bool OnTop { get; set; }

    /// <summary>On every desktop (HDE's own desktops, as the shell).</summary>
    public bool EveryDesktop { get; set; }
}

/// <summary>One window of an app set: what starts it, and where it goes.</summary>
public sealed class AppSetItem
{
    public string? AppId { get; set; }
    public string? Program { get; set; }
    public string? Arguments { get; set; }
    public string Title { get; set; } = "";

    /// <summary>Its visible frame when not maximized or minimized.</summary>
    public ScreenRect Frame { get; set; }

    public SetWindowState State { get; set; }

    /// <summary>Its screen ("\\.\DISPLAY2") and that screen's work area when saved, to put it back in proportion if the screens changed.</summary>
    public string? Screen { get; set; }

    public ScreenRect ScreenWork { get; set; }

    /// <summary>Its desktop (null: wherever the set opens).</summary>
    public Guid? DesktopId { get; set; }

    public string? DesktopName { get; set; }
}

/// <summary>Several apps opened together, each in its size and place (v0.35).</summary>
public sealed class AppSet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";

    /// <summary>Keys that open it from anywhere ("Win+Alt+1"); null: none.</summary>
    public string? Keys { get; set; }

    /// <summary>An app already open is moved into place instead of opened again.</summary>
    public bool UseOpenWindows { get; set; } = true;

    public List<AppSetItem> Apps { get; set; } = new();
}

/// <summary>
/// Desktops' names (HDE's own desktops, as the shell), the apps that always open on a desktop, and
/// the app sets: kept in desktops.json with HDE's other settings.
/// </summary>
public sealed class DesktopPlans
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static DesktopPlans? _current;

    /// <summary>The names of HDE's own desktops, in order ("" or missing: "Desktop N").</summary>
    public List<string> HdeNames { get; set; } = new();

    /// <summary>HDE's own desktops' pictures, in order ("" or missing: the usual wallpaper); v0.36.</summary>
    public List<string> HdeWallpapers { get; set; } = new();

    /// <summary>Each screen switches HDE's own desktops on its own (v0.36; on at first).</summary>
    public bool HdePerScreen { get; set; }

    public List<WindowRule> Rules { get; set; } = new();
    public List<AppSet> Sets { get; set; } = new();

    /// <summary>The apps open at sign-out are opened again at the next sign-in (v0.36; on at first).</summary>
    public bool ReopenLastSession { get; set; } = true;

    /// <summary>The apps open at the last sign-out, waiting for the next start of HDE; null once reopened.</summary>
    public AppSet? LastSession { get; set; }

    public static string FilePath { get; set; } = Path.Combine(HumaPaths.DataFolder, "desktops.json");

    /// <summary>The plans, read once.</summary>
    public static DesktopPlans Current => _current ??= Load();

    /// <summary>Something was changed and saved: rules, sets or names.</summary>
    public static event Action? Changed;

    /// <summary>
    /// The plans in the file, or none. A file that's there but can't be read (held by another program
    /// past a few tries, or written by another version) is kept: the next save first copies it aside,
    /// and doesn't write while it can't, so one bad read never wipes the user's rules, sets and names.
    /// </summary>
    public static DesktopPlans Load()
    {
        _unread = false;
        for (var tries = 1; ; tries++)
        {
            try
            {
                if (!File.Exists(FilePath)) return new DesktopPlans();
                if (JsonSerializer.Deserialize<DesktopPlans>(File.ReadAllText(FilePath), Json) is { } loaded) return loaded;
                return new DesktopPlans(); // "null": nothing in it
            }
            catch (IOException) when (tries < 5)
            {
                Thread.Sleep(100 * tries); // most likely a scan or a sync holding it for a moment
            }
            catch (Exception ex)
            {
                Log.Error($"Could not read {FilePath}", ex);
                _unread = true;
                return new DesktopPlans();
            }
        }
    }

    /// <summary>The file was there and couldn't be read: it's copied aside before anything is written over it.</summary>
    private static bool _unread;

    /// <summary>The unread file copied aside, beside it; false if it couldn't be (so nothing may be written over it).</summary>
    private static bool PutAside()
    {
        if (!_unread) return true;
        try
        {
            if (File.Exists(FilePath))
            {
                var aside = Path.Combine(Path.GetDirectoryName(FilePath)!, $"desktops.unread {DateTime.Now:yyyy-MM-dd HHmmss}.json");
                File.Copy(FilePath, aside, overwrite: true);
                Log.Error($"{FilePath} couldn't be read; kept as {aside}");
            }
            _unread = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"{FilePath} couldn't be read or kept, so it isn't saved over", ex);
            return false;
        }
    }

    /// <summary>Saves the current plans and tells whoever follows them.</summary>
    public static void Save()
    {
        try
        {
            _ = Current;
            if (PutAside())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(Current, Json));
                File.Move(FilePath + ".tmp", FilePath, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Could not save {FilePath}", ex);
        }
        Changed?.Invoke();
    }

    /// <summary>For tests: forget what was read.</summary>
    internal static void Reset(DesktopPlans? plans = null)
    {
        _current = plans;
        _unread = false;
    }

    /// <summary>A desktop as saved, found among those there are now: by ID, else by name; -1 if neither.</summary>
    public static int Resolve(IReadOnlyList<VirtualDesktops.Desktop> desktops, Guid? id, string? name)
    {
        if (id is { } wanted)
            for (var i = 0; i < desktops.Count; i++)
                if (desktops[i].Id == wanted) return i;
        if (!string.IsNullOrWhiteSpace(name))
            for (var i = 0; i < desktops.Count; i++)
                if (string.Equals(desktops[i].Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Whether an app (its ID, its program) is the one saved: by ID when one was saved, else by program.</summary>
    public static bool SameApp(string? savedId, string? savedProgram, string? appId, string? program) =>
        !string.IsNullOrEmpty(savedId)
            ? string.Equals(savedId, appId, StringComparison.OrdinalIgnoreCase)
            : !string.IsNullOrEmpty(savedProgram) && string.Equals(savedProgram, program, StringComparison.OrdinalIgnoreCase);
}
