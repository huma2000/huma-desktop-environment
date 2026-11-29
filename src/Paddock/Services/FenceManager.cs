using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Paddock.Models;
using Paddock.Native;
using Paddock.Views;

namespace Paddock.Services;

/// <summary>Owns the configuration, the fence windows and all item bookkeeping.</summary>
public sealed class FenceManager
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly ConfigStore _store;
    private readonly Dictionary<Guid, FenceWindow> _windows = new();
    private readonly DispatcherTimer _saveTimer;
    private bool _shuttingDown;
    private bool _reloading;

    public FenceManager(AppConfig config, ConfigStore store)
    {
        Config = config;
        _store = store;
        Desktop = new DesktopItems(config.HiddenByPaddock);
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
        if (Config.Fences.Count == 0)
        {
            var wa = SystemParameters.WorkArea;
            Config.Fences.Add(new FenceModel { Title = "Drop desktop items here", Left = wa.Left + 40, Top = wa.Top + 40 });
        }
        foreach (var f in Config.Fences) OpenWindow(f);
        SaveNow();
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
        var wa = SystemParameters.WorkArea;
        var n = Config.Fences.Count % 8;
        var f = new FenceModel
        {
            Title = title,
            Kind = kind,
            PortalPath = portalPath,
            Left = wa.Left + 60 + n * 36,
            Top = wa.Top + 60 + n * 36,
        };
        Config.Fences.Add(f);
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
        w.Show();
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
        cfg.HiddenByPaddock = Config.HiddenByPaddock;
        cfg.QuickHideEnabled = Config.QuickHideEnabled;
        Config = cfg;

        if (FencesHidden) SetFencesHidden(false);
        Reconcile();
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
        if (FencesHidden) DesktopShell.SetIconsVisible(true);
        SaveNow();
        foreach (var w in _windows.Values.ToList()) w.Close();
    }
}
