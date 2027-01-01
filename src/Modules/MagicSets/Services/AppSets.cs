using System.Diagnostics;
using System.IO;
using System.Windows.Threading;

namespace MagicSets.Services;

/// <summary>
/// App sets (v0.35): several apps opened at once, each window in its size, place, screen and
/// desktop, saved from the windows open now. Each set is an action (for docks, the magic wheel,
/// Start) and can have keys. Opening one starts what isn't open; apps already open are moved into
/// place (unless the set says not to). Windows that open where they like are put back once they
/// appear. PowerToys Workspaces are offered as actions too (<see cref="PowerToysWorkspaces"/>).
/// </summary>
public static class AppSets
{
    public const string CommandPrefix = "huma.appset.", SaveCommand = "huma.appset.save";
    private static readonly Dictionary<Guid, GlobalHotkey> Keys = new();
    private static readonly HashSet<Guid> Opening = new();
    private static bool _paused, _started;

    /// <summary>How long to wait for the windows of the apps started.</summary>
    private static readonly TimeSpan WaitForWindows = TimeSpan.FromSeconds(30);

    public static void Start(Dispatcher ui)
    {
        if (_started) return;
        _started = true;
        DesktopPlans.Changed += Refresh;
        Refresh();
        PowerToysWorkspaces.Start(ui);
    }

    public static void Stop()
    {
        if (!_started) return;
        _started = false;
        DesktopPlans.Changed -= Refresh;
        PowerToysWorkspaces.Stop();
        HumaActions.Unregister(CommandPrefix);
        HumaShortcuts.Unregister(CommandPrefix);
        foreach (var key in Keys.Values) key.Dispose();
        Keys.Clear();
    }

    /// <summary>Each set offered as an action and a shortcut, as the plans are now.</summary>
    private static void Refresh()
    {
        HumaActions.Unregister(CommandPrefix);
        HumaShortcuts.Unregister(CommandPrefix);
        HumaActions.Register(SaveCommand, () => Loc.Get("SetsAppSetSaveCommand"), () => SaveOpenWindows());
        foreach (var set in DesktopPlans.Current.Sets)
        {
            var id = set.Id;
            HumaActions.Register(CommandPrefix + id.ToString("N"), () => Loc.Format("SetsAppSetOpenCommand", Find(id)?.Name ?? ""), () => _ = Open(id));
            HumaShortcuts.Register(new HumaShortcut(CommandPrefix + id.ToString("N"), () => Loc.Get("SetsAppSetsGroup"), () => Find(id)?.Name ?? "",
                () => Find(id)?.Keys,
                keys =>
                {
                    if (Find(id) is not { } found) return;
                    found.Keys = keys;
                    DesktopPlans.Save();
                },
                () => string.IsNullOrWhiteSpace(Find(id)?.Keys) || (Keys.TryGetValue(id, out var key) && key.Working),
                Pause));
        }
        RegisterKeys();
    }

    private static void Pause(bool pause)
    {
        _paused = pause;
        RegisterKeys();
    }

    private static void RegisterKeys()
    {
        foreach (var key in Keys.Values) key.Dispose();
        Keys.Clear();
        if (_paused) return;
        foreach (var set in DesktopPlans.Current.Sets)
        {
            var id = set.Id;
            if (GlobalHotkey.Parse(set.Keys) is not null)
                Keys[id] = new GlobalHotkey(set.Keys!, () => _ = Open(id), "opening an app set");
        }
    }

    private static AppSet? Find(Guid id) => DesktopPlans.Current.Sets.FirstOrDefault(s => s.Id == id);

    /// <summary>The apps' windows open now, on every desktop, bottom first (so opening them in order stacks them as they were).</summary>
    public static List<AppSetItem> Capture()
    {
        var desktops = VirtualDesktops.List();
        var items = new List<AppSetItem>();
        foreach (var window in Enumerable.Reverse(OpenWindows.All()))
        {
            if (window.ProcessId == Environment.ProcessId || (window.AppId is null && window.Program is null)) continue;
            var (frame, state) = OpenWindows.Placement(window.Handle);
            var (screen, work) = OpenWindows.ScreenOf(window.Handle);
            var desktop = VirtualDesktopControl.DesktopOf(window.Handle);
            items.Add(new AppSetItem
            {
                AppId = window.AppId,
                Program = window.Program,
                Title = Huma.Core.Native.WindowApps.Name(window.AppId, window.Program),
                Frame = frame,
                State = state,
                Screen = screen,
                ScreenWork = work,
                DesktopId = desktop,
                DesktopName = desktop is { } d ? desktops.FirstOrDefault(x => x.Id == d)?.Name : null,
            });
        }
        return items;
    }

    /// <summary>A new set of the windows open now ("App set 3"); saved, and returned.</summary>
    public static AppSet SaveOpenWindows(string? name = null)
    {
        var plans = DesktopPlans.Current;
        var number = plans.Sets.Count + 1;
        while (plans.Sets.Any(s => s.Name == Loc.Format("SetsAppSetDefaultName", number))) number++;
        var set = new AppSet { Name = name ?? Loc.Format("SetsAppSetDefaultName", number), Apps = Capture() };
        plans.Sets.Add(set);
        DesktopPlans.Save();
        return set;
    }

    /// <summary>The set's apps replaced by the windows open now.</summary>
    public static void Update(AppSet set)
    {
        set.Apps = Capture();
        DesktopPlans.Save();
    }

    public static Task Open(Guid id) => Find(id) is { } set ? Open(set) : Task.CompletedTask;

    /// <summary>
    /// Opens a set: to its desktop first (unless <paramref name="goHome"/> is false: the last
    /// session, reopened where the user is), then each app opened (or found open) and put in place.
    /// An app that may open by itself (<paramref name="opensItself"/> says for how long to wait for
    /// it) is started only if its window hasn't shown by then; the rest don't wait for it.
    /// </summary>
    public static async Task Open(AppSet set, bool goHome = true, Func<AppSetItem, TimeSpan>? opensItself = null)
    {
        if (set.Apps.Count == 0 || !Opening.Add(set.Id)) return;
        try
        {
            var desktops = VirtualDesktops.List();
            // Where most of its windows go: switched there first, so new windows open there.
            var home = set.Apps.Select(a => DesktopPlans.Resolve(desktops, a.DesktopId, a.DesktopName)).Where(i => i >= 0)
                .GroupBy(i => i).OrderByDescending(g => g.Count()).Select(g => (int?)g.Key).FirstOrDefault();
            if (goHome && home is { } h && h != VirtualDesktopControl.CurrentIndex(desktops)) await VirtualDesktopControl.SwitchTo(h);

            // Which app each window is only matters for reusing them; otherwise their handles do.
            List<OpenWindow> before = set.UseOpenWindows ? OpenWindows.All() : [];
            var claimed = new HashSet<IntPtr>();
            var waiting = new List<AppSetItem>();
            var held = new List<(AppSetItem Item, DateTime Until)>(); // not started yet: they may open by themselves
            foreach (var item in set.Apps)
            {
                if (set.UseOpenWindows && Pick(before, claimed, item) is { } open)
                {
                    claimed.Add(open);
                    await Put(open, item, desktops);
                }
                else if (opensItself?.Invoke(item) is { } wait && wait > TimeSpan.Zero) held.Add((item, DateTime.UtcNow + wait));
                else if (Launch(item)) waiting.Add(item);
            }
            var existing = set.UseOpenWindows ? before.Select(w => w.Handle).ToHashSet() : OpenWindows.Handles().ToHashSet();
            var until = DateTime.UtcNow + WaitForWindows;
            while (waiting.Count + held.Count > 0 && DateTime.UtcNow < until)
            {
                await Task.Delay(300);
                // Only the new windows are asked which app they are.
                var now = OpenWindows.Handles().Where(h => !existing.Contains(h) && !claimed.Contains(h)).Select(OpenWindows.Of).OfType<OpenWindow>().ToList();
                foreach (var item in waiting.Concat(held.Select(h => h.Item)).ToList())
                {
                    if (Pick(now, claimed, item) is not { } fresh) continue;
                    claimed.Add(fresh);
                    waiting.Remove(item);
                    held.RemoveAll(h => h.Item == item);
                    await Task.Delay(200); // let it finish showing, or it may put itself back
                    await Put(fresh, item, desktops);
                }
                foreach (var late in held.Where(h => h.Until <= DateTime.UtcNow).ToList())
                {
                    held.Remove(late);
                    if (Launch(late.Item)) waiting.Add(late.Item);
                }
            }
            // The last one (on top when saved) in front.
            var top = claimed.LastOrDefault(w => !OwnDesktops.IsAway(w));
            if (top != IntPtr.Zero) Huma.Core.Native.WindowApps.Activate(top);
        }
        catch (Exception ex)
        {
            Log.Error($"Opening the app set {set.Name} failed", ex);
        }
        finally
        {
            Opening.Remove(set.Id);
        }
    }

    /// <summary>The first window of the item's app not taken by another item.</summary>
    private static IntPtr? Pick(IEnumerable<OpenWindow> windows, HashSet<IntPtr> claimed, AppSetItem item) =>
        windows.FirstOrDefault(w => !claimed.Contains(w.Handle) && DesktopPlans.SameApp(item.AppId, item.Program, w.AppId, w.Program))?.Handle;

    /// <summary>Starts the item's app: by its app ID when Windows knows it (store apps), else its program.</summary>
    private static bool Launch(AppSetItem item)
    {
        var target = Huma.Core.Native.WindowApps.StartTarget(item.AppId, item.Program);
        if (string.IsNullOrEmpty(target)) return false;
        try
        {
            var info = new ProcessStartInfo(target) { UseShellExecute = true };
            if (target == item.Program)
            {
                if (!string.IsNullOrWhiteSpace(item.Arguments)) info.Arguments = item.Arguments;
                if (Path.GetDirectoryName(item.Program) is { } folder && Directory.Exists(folder)) info.WorkingDirectory = folder;
            }
            using (Process.Start(info)) { }
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Error($"Starting {item.Title} for an app set failed", ex);
            return false;
        }
    }

    /// <summary>The window put where the item says: its screen (in proportion if that screen changed), its state, its desktop.</summary>
    private static async Task Put(IntPtr hwnd, AppSetItem item, IReadOnlyList<VirtualDesktops.Desktop> desktops)
    {
        var screens = OpenWindows.Screens();
        if (screens.Count == 0) return;
        var screen = screens.FirstOrDefault(s => string.Equals(s.Device, item.Screen, StringComparison.OrdinalIgnoreCase));
        var to = OpenWindows.Map(item.Frame, item.ScreenWork, screen.Device is null ? screens[0].Work : screen.Work);
        Huma.Core.Native.WindowApps.RestoreNow(hwnd); // before it's placed: a restore handled later would undo the place
        Huma.Core.Native.WindowFrames.Place(hwnd, new Huma.Core.Native.WindowFrames.RECT { Left = to.Left, Top = to.Top, Right = to.Right, Bottom = to.Bottom });
        if (item.State == SetWindowState.Maximized) Huma.Core.Native.WindowApps.Maximize(hwnd);
        else if (item.State == SetWindowState.Minimized) Huma.Core.Native.WindowApps.Minimize(hwnd);
        var index = DesktopPlans.Resolve(desktops, item.DesktopId, item.DesktopName);
        if (index >= 0) await VirtualDesktopControl.Send(hwnd, index);
    }
}

/// <summary>
/// PowerToys Workspaces offered as actions (v0.35): read from its workspaces.json, opened with its
/// own launcher. Made and edited in PowerToys.
/// </summary>
public static class PowerToysWorkspaces
{
    public const string CommandPrefix = "huma.ptworkspace.";
    private static FileSystemWatcher? _watcher;
    private static Dispatcher? _ui;

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\Workspaces");

    public static void Start(Dispatcher ui)
    {
        _ui = ui;
        Refresh();
        if (!Directory.Exists(Folder)) return;
        _watcher = new FileSystemWatcher(Folder, "workspaces.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
        _watcher.Changed += (_, _) => _ui?.BeginInvoke(Refresh);
        _watcher.Created += (_, _) => _ui?.BeginInvoke(Refresh);
        _watcher.Deleted += (_, _) => _ui?.BeginInvoke(Refresh);
        _watcher.Renamed += (_, _) => _ui?.BeginInvoke(Refresh);
        _watcher.EnableRaisingEvents = true;
    }

    public static void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        HumaActions.Unregister(CommandPrefix);
    }

    /// <summary>PowerToys' workspaces now: ID and name.</summary>
    public static IReadOnlyList<(string Id, string Name)> List()
    {
        try
        {
            var file = Path.Combine(Folder, "workspaces.json");
            return File.Exists(file) ? Parse(File.ReadAllText(file)) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // being written: read again when it's done
        }
    }

    public static IReadOnlyList<(string Id, string Name)> Parse(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("workspaces", out var all) || all.ValueKind != System.Text.Json.JsonValueKind.Array) return [];
            // Only what has the expected shape: anything else in the file is passed over, not thrown on.
            static string? Text(System.Text.Json.JsonElement w, string key) =>
                w.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            return all.EnumerateArray()
                .Where(w => w.ValueKind == System.Text.Json.JsonValueKind.Object)
                .Select(w => (Id: Text(w, "id"), Name: Text(w, "name")))
                .Where(w => !string.IsNullOrEmpty(w.Id))
                .Select(w => (w.Id!, string.IsNullOrWhiteSpace(w.Name) ? w.Id! : w.Name!)).ToList();
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private static void Refresh()
    {
        HumaActions.Unregister(CommandPrefix);
        foreach (var (id, name) in List())
        {
            var shown = name;
            HumaActions.Register(CommandPrefix + id.Trim('{', '}'), () => Loc.Format("SetsPowerToysWorkspace", shown), () => Open(id));
        }
    }

    /// <summary>Opens a workspace with PowerToys' launcher, as its own shortcuts do.</summary>
    public static void Open(string id)
    {
        if (!Guid.TryParse(id, out _)) return; // only an ID goes on the launcher's command line
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PowerToys\PowerToys.WorkspacesLauncher.exe");
        var machine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerToys\PowerToys.WorkspacesLauncher.exe");
        var launcher = File.Exists(local) ? local : machine;
        if (!File.Exists(launcher)) return;
        try
        {
            using (Process.Start(new ProcessStartInfo(launcher, $"{id} 1") { UseShellExecute = false })) { }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("Opening a PowerToys workspace failed", ex);
        }
    }
}
