using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Jardines.Models;
using Jardines.Native;
using Jardines.Views;

namespace Jardines.Services;

/// <summary>Owns the configuration, the fence windows and all item bookkeeping.</summary>
public sealed class FenceManager
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly ConfigStore _store;
    private readonly Dictionary<Guid, FenceWindow> _windows = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _displayTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private DisplaySetup _display = DisplaySetup.Current();
    private bool _shuttingDown;
    private bool _reloading;

    public FenceManager(AppConfig config, ConfigStore store)
    {
        Config = config;
        _store = store;
        Desktop = new DesktopItems(config.HiddenByJardines);
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
    }

    public AppConfig Config { get; private set; }
    public DesktopItems Desktop { get; }
    public ConfigStore Store => _store;
    public bool FencesHidden { get; private set; }

    /// <summary>Set by a fence's Drop handler so the drag source knows a fence took the items.</summary>
    public bool DropHandledByFence { get; set; }

    public void Start()
    {
        Reconcile();
        _display = DisplaySetup.Current();
        MigrateSingleMonitorGeometry();
        if (Config.Fences.Count == 0)
            AddFenceModel("Drop desktop items here", FenceKind.Standard, null, _display.Primary, slot: 0);
        foreach (var f in Config.Fences) OpenWindow(f);
        SaveNow();

        _displayTimer.Tick += (_, _) => { _displayTimer.Stop(); ApplyDisplayLayout(); };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // ---------------------------------------------------------------- display layouts

    /// <summary>The current monitor setup. Fences keep one placement per setup.</summary>
    public DisplaySetup Display => _display;

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => ScheduleDisplayLayout();

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Taskbar moves/resizes and scaling changes arrive as Desktop/Window preference changes.
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Window) ScheduleDisplayLayout();
    }

    private void ScheduleDisplayLayout() => _displayTimer.Dispatcher.InvokeAsync(() =>
    {
        // Monitors often report several changes in a row (e.g. waking up); act once they settle.
        _displayTimer.Stop();
        _displayTimer.Start();
    });

    /// <summary>Re-places every fence for the display setup that's connected now.</summary>
    public void ApplyDisplayLayout()
    {
        if (_shuttingDown) return;
        _display = DisplaySetup.Current();
        foreach (var w in _windows.Values) PlaceWindow(w);
        RequestSave();
    }

    /// <summary>The placement for the current setup, deriving (and saving) one if this setup is new.</summary>
    private FencePlacement PlacementFor(FenceModel f)
    {
        if (f.Placements.TryGetValue(_display.Key, out var p)) return p;

        var source = (f.LastLayout is not null && f.Placements.TryGetValue(f.LastLayout, out var last) ? last : null)
                     ?? f.Placements.Values.FirstOrDefault();
        p = source is not null
            ? PlacementMath.Remap(source, _display)
            : NewPlacement(_display.Primary, slot: 0);
        f.Placements[_display.Key] = p;
        return p;
    }

    private void PlaceWindow(FenceWindow w)
    {
        var p = PlacementFor(w.Model);
        w.ExpandedHeight = p.Height;
        w.Place(PlacementMath.ToPixels(p, w.VisibleHeightDip, _display));
    }

    /// <summary>Called when the user finishes moving or resizing a fence.</summary>
    public void OnFenceArrangedByUser(FenceWindow w)
    {
        if (!NativeMethods.GetWindowRect(w.Hwnd, out var px)) return;
        _display = DisplaySetup.Current();
        var p = PlacementMath.Capture(px, w.ExpandedHeight, _display);
        w.Model.Placements[_display.Key] = p;
        w.Model.LastLayout = _display.Key;
        RequestSave();
    }

    public int SavedLayoutCount =>
        Config.Fences.SelectMany(f => f.Placements.Keys).Distinct().Count();

    /// <summary>Drops the placements saved for display setups other than the current one.</summary>
    public void ForgetOtherDisplayLayouts()
    {
        foreach (var f in Config.Fences)
        {
            foreach (var key in f.Placements.Keys.Where(k => k != _display.Key).ToList()) f.Placements.Remove(key);
            if (f.Placements.ContainsKey(_display.Key)) f.LastLayout = _display.Key;
        }
        SaveNow();
    }

    private static FencePlacement NewPlacement(MonitorInfo m, int slot)
    {
        var x = 60.0 + slot * 36;
        var y = 60.0 + slot * 36;
        var waW = m.Work.Width / m.Scale;
        var waH = m.Work.Height / m.Scale;
        return new FencePlacement
        {
            Monitor = m.Device,
            X = x,
            Y = y,
            RelX = waW > 0 ? x / waW : 0,
            RelY = waH > 0 ? y / waH : 0,
        };
    }

    private FenceModel AddFenceModel(string title, FenceKind kind, string? portalPath, MonitorInfo monitor, int slot)
    {
        var f = new FenceModel { Title = title, Kind = kind, PortalPath = portalPath };
        f.Placements[_display.Key] = NewPlacement(monitor, slot);
        f.LastLayout = _display.Key;
        Config.Fences.Add(f);
        return f;
    }

    /// <summary>v0.1 stored one DIP position per fence; turn it into a placement for today's setup.</summary>
    private void MigrateSingleMonitorGeometry()
    {
        foreach (var f in Config.Fences.Where(f => f.Placements.Count == 0 && f.Left is not null))
        {
            var s = _display.Primary.Scale;
            var left = (int)Math.Round(f.Left!.Value * s);
            var top = (int)Math.Round((f.Top ?? 0) * s);
            var px = new NativeMethods.RECT
            {
                Left = left,
                Top = top,
                Right = left + (int)Math.Round((f.Width ?? 340) * s),
                Bottom = top + (int)Math.Round((f.Height ?? 230) * s),
            };
            f.Placements[_display.Key] = PlacementMath.Capture(px, f.Height ?? 230, _display);
            f.LastLayout = _display.Key;
            f.Left = f.Top = f.Width = f.Height = null;
        }
    }

    /// <summary>Make the Hidden attributes on disk match what the fences say (e.g. after a crash).</summary>
    private void Reconcile()
    {
        var fenced = new HashSet<string>(
            Config.Fences.Where(f => f.Kind == FenceKind.Standard).SelectMany(f => f.Items), PathComparer);
        foreach (var p in Desktop.Tracked.ToList())
            if (!fenced.Contains(p)) Desktop.Unhide(p);
        foreach (var p in fenced) Desktop.Hide(p);
    }

    // ---------------------------------------------------------------- fences

    public FenceModel CreateFence(string title, FenceKind kind = FenceKind.Standard, string? portalPath = null)
    {
        if (FencesHidden) SetFencesHidden(false);
        _display = DisplaySetup.Current();
        // New fences appear on the monitor you're working on, cascaded.
        var f = AddFenceModel(title, kind, portalPath, _display.AtCursor(), slot: Config.Fences.Count % 8);
        OpenWindow(f);
        RequestSave();
        return f;
    }

    public void DeleteFence(FenceModel f)
    {
        foreach (var p in f.Items) Desktop.Unhide(p);
        Config.Fences.Remove(f);
        if (_windows.Remove(f.Id, out var w)) w.Close();
        RequestSave();
    }

    private void OpenWindow(FenceModel f)
    {
        var w = new FenceWindow(f, this);
        // Owned by the desktop window: sits above the wallpaper/icons, below normal apps,
        // and survives Win+D / "Show desktop".
        var progman = DesktopShell.Progman;
        if (progman != IntPtr.Zero) new WindowInteropHelper(w).Owner = progman;
        w.Closed += (_, _) => OnWindowClosed(f, w);
        _windows[f.Id] = w;
        PlaceWindow(w);   // position before it becomes visible
        w.Show();
        PlaceWindow(w);   // Show() can nudge WPF's idea of the size; re-assert it
        if (FencesHidden) w.Hide();
    }

    private void OnWindowClosed(FenceModel f, FenceWindow w)
    {
        if (_windows.TryGetValue(f.Id, out var current) && current == w) _windows.Remove(f.Id);
        if (_shuttingDown || _reloading || !Config.Fences.Contains(f)) return;
        // Our owner (Explorer's desktop) went away, e.g. Explorer restarted. Rebuild once it's back.
        RecreateLater(f, attempt: 0);
    }

    private void RecreateLater(FenceModel f, int attempt)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_shuttingDown || !Config.Fences.Contains(f) || _windows.ContainsKey(f.Id)) return;
            if (DesktopShell.Progman == IntPtr.Zero && attempt < 30) { RecreateLater(f, attempt + 1); return; }
            OpenWindow(f);
        };
        t.Start();
    }

    private void RefreshWindow(FenceModel f)
    {
        if (_windows.TryGetValue(f.Id, out var w)) w.RefreshItems();
    }

    // ---------------------------------------------------------------- items

    public FenceModel? FindFenceContaining(string path) =>
        Config.Fences.FirstOrDefault(f => f.Kind == FenceKind.Standard && f.Items.Contains(path, PathComparer));

    /// <summary>Adds items to a fence, pulling them out of whichever fence held them before.</summary>
    public void AddItems(FenceModel target, IEnumerable<string> paths)
    {
        if (target.Kind != FenceKind.Standard) return;
        foreach (var raw in paths)
        {
            string p;
            try { p = Path.GetFullPath(raw); } catch { continue; }
            if (!DesktopItems.Exists(p)) continue;

            var owner = FindFenceContaining(p);
            if (owner == target) continue;
            if (owner is not null)
            {
                owner.Items.RemoveAll(x => PathComparer.Equals(x, p));
                RefreshWindow(owner);
            }
            target.Items.Add(p);
            Desktop.Hide(p);
        }
        RefreshWindow(target);
        RequestSave();
    }

    /// <summary>Takes items out of a fence; desktop items reappear on the desktop.</summary>
    public void RemoveItems(FenceModel f, IEnumerable<string> paths)
    {
        foreach (var p in paths.ToList())
        {
            f.Items.RemoveAll(x => PathComparer.Equals(x, p));
            Desktop.Unhide(p);
        }
        RefreshWindow(f);
        RequestSave();
    }

    public void EnsureHidden(IEnumerable<string> paths)
    {
        foreach (var p in paths)
            if (FindFenceContaining(p) is not null) Desktop.Hide(p);
    }

    public void ReturnAllItemsToDesktop()
    {
        Desktop.UnhideAll();
        foreach (var f in Config.Fences.Where(f => f.Kind == FenceKind.Standard))
        {
            f.Items.Clear();
            RefreshWindow(f);
        }
        SaveNow();
    }

    // ---------------------------------------------------------------- quick-hide

    public void ToggleQuickHide() => SetFencesHidden(!FencesHidden);

    public void SetFencesHidden(bool hidden)
    {
        FencesHidden = hidden;
        foreach (var w in _windows.Values)
        {
            if (hidden) w.Hide();
            else w.Show();
        }
        DesktopShell.SetIconsVisible(!hidden);
    }

    // ---------------------------------------------------------------- rules + desktop changes

    private FenceModel? MatchRule(string path)
    {
        var isDir = Directory.Exists(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return Config.Fences.FirstOrDefault(f =>
            f.Kind == FenceKind.Standard &&
            f.AutoCollect.Any(r => isDir ? r == "folder" : r == ext));
    }

    private static bool IsSortable(string path)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith("~$", StringComparison.Ordinal)) return false;
        try
        {
            return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0;
        }
        catch
        {
            return false;
        }
    }

    public void OnDesktopItemCreated(string path)
    {
        // Apps often save by delete + recreate: the new file lost our Hidden flag.
        if (FindFenceContaining(path) is not null) { Desktop.Hide(path); return; }
        if (!DesktopItems.Exists(path) || !IsSortable(path)) return;
        if (MatchRule(path) is { } target) AddItems(target, new[] { path });
    }

    public void OnDesktopItemRenamed(string oldPath, string newPath)
    {
        Desktop.Renamed(oldPath, newPath);
        var f = FindFenceContaining(oldPath);
        if (f is null)
        {
            OnDesktopItemCreated(newPath);
            return;
        }
        var i = f.Items.FindIndex(x => PathComparer.Equals(x, oldPath));
        f.Items[i] = newPath;
        RefreshWindow(f);
        RequestSave();
    }

    public void OnDesktopItemDeleted(string path)
    {
        // Give delete + recreate saves a moment before dropping the item from its fence.
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (DesktopItems.Exists(path)) { EnsureHidden(new[] { path }); return; }
            Desktop.Forget(path);
            if (FindFenceContaining(path) is { } f)
            {
                f.Items.RemoveAll(x => PathComparer.Equals(x, path));
                RefreshWindow(f);
                RequestSave();
            }
        };
        t.Start();
    }

    public int ApplyRulesNow()
    {
        var moved = 0;
        foreach (var p in Directory.EnumerateFileSystemEntries(DesktopItems.UserDesktop))
        {
            if (FindFenceContaining(p) is not null || !IsSortable(p)) continue;
            if (MatchRule(p) is not { } target) continue;
            AddItems(target, new[] { p });
            moved++;
        }
        return moved;
    }

    // ---------------------------------------------------------------- snapshots

    public string SaveSnapshot() => _store.SaveSnapshot(Config);

    public void RestoreSnapshot(string path)
    {
        if (_store.LoadFrom(path) is not { } cfg) return;

        _reloading = true;
        foreach (var w in _windows.Values.ToList()) w.Close();
        _windows.Clear();
        _reloading = false;

        // The hidden-file list reflects what's on disk right now, not what the snapshot saw.
        cfg.HiddenByJardines = Config.HiddenByJardines;
        cfg.QuickHideEnabled = Config.QuickHideEnabled;
        Config = cfg;

        if (FencesHidden) SetFencesHidden(false);
        Reconcile();
        MigrateSingleMonitorGeometry();   // snapshots taken with v0.1
        foreach (var f in Config.Fences) OpenWindow(f);
        SaveNow();
    }

    // ---------------------------------------------------------------- persistence

    public void RequestSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        try { _store.Save(Config); }
        catch (Exception ex) { Log.Error("Saving config failed", ex); }
    }

    public void Shutdown()
    {
        _shuttingDown = true;
        _saveTimer.Stop();
        _displayTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        if (FencesHidden) DesktopShell.SetIconsVisible(true);
        SaveNow();
        foreach (var w in _windows.Values.ToList()) w.Close();
    }
}
