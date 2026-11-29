using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Jardines.Models;
using Jardines.Native;
using Jardines.Views;
using static Jardines.Native.NativeMethods;
using Drawing = System.Drawing;

namespace Jardines.Services;

/// <summary>
/// Owns the configuration, the fence windows and the arrangement of the real desktop icons.
///
/// A standard fence never hides anything. Its icons are ordinary desktop icons that Jardines
/// positions inside the fence's area (through Explorer's folder view). Membership follows the
/// icons: drag an icon into a fence and it joins, drag it out and it leaves. If Jardines stops
/// or crashes, every icon is still a normal, visible desktop icon.
/// </summary>
public sealed class FenceManager
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private const int BodyPaddingDip = 4;

    private sealed record FenceView(FenceWindow Window, Backdrop Backdrop);

    /// <summary>Grid of icon cells inside a fence body, in desktop-view coordinates.</summary>
    private readonly record struct FenceGrid(RECT Body, int Cols, int CellW, int CellH, int OffsetX)
    {
        public bool Contains(POINT p) => p.X >= Body.Left && p.X < Body.Right && p.Y >= Body.Top && p.Y < Body.Bottom;

        public POINT Slot(int i) => new(Body.Left + OffsetX + i % Cols * CellW, Body.Top + i / Cols * CellH);

        public int IndexAt(POINT center, int count)
        {
            var col = Math.Clamp((center.X - Body.Left - OffsetX) / CellW, 0, Cols - 1);
            var row = Math.Max(0, (center.Y - Body.Top) / CellH);
            return Math.Clamp(row * Cols + col, 0, count);
        }
    }

    private readonly ConfigStore _store;
    private readonly Dictionary<Guid, FenceView> _views = new();
    private readonly DesktopIcons _icons = new();
    private readonly BackdropHost _backdrops = new();
    /// <summary>Where Jardines last put each fenced icon.</summary>
    private readonly Dictionary<string, POINT> _expected = new(Names);
    /// <summary>Where every icon was at the previous poll (to spot icons the user just moved).</summary>
    private Dictionary<string, POINT> _lastSeen = new(Names);
    private readonly HashSet<Guid> _layoutSoon = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer _displayTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private DisplaySetup _display = DisplaySetup.Current();
    private IconSnapshot? _snapshot;
    private List<RECT> _iconRects = new();
    private FenceWindow? _interacting;
    private bool _layoutAll = true;
    private bool _shuttingDown;
    private bool _reloading;

    public FenceManager(AppConfig config, ConfigStore store)
    {
        Config = config;
        _store = store;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _displayTimer.Tick += (_, _) => { _displayTimer.Stop(); ApplyDisplayLayout(); };
        _pollTimer.Tick += (_, _) => Poll();
        _liveTimer.Tick += (_, _) => { _liveTimer.Stop(); LiveLayout(); };
    }

    public AppConfig Config { get; private set; }
    public ConfigStore Store => _store;
    public bool FencesHidden { get; private set; }

    /// <summary>Explorer's "Auto arrange icons" is on, which stops Jardines from placing icons.</summary>
    public bool ArrangeBlocked { get; private set; }

    public void Start()
    {
        RestoreHiddenFiles();
        if (Config.QuickHideEnabled == false) Config.QuickHideTrigger = QuickHideTrigger.Off;
        Config.QuickHideEnabled = null;

        // If quick-hide had the icons switched off when Jardines last stopped, switch them back on.
        if (Config.IconsHiddenByJardines)
        {
            DesktopShell.SetIconsVisible(true);
            Config.IconsHiddenByJardines = false;
        }

        _display = DisplaySetup.Current();
        MigrateSingleMonitorGeometry();
        if (Config.Fences.Count == 0)
            AddFenceModel("New Fence", FenceKind.Standard, null, _display.Primary, slot: 0);
        foreach (var f in Config.Fences) OpenView(f);
        SaveNow();

        CheckArrangeFlags(askToFix: true);
        _pollTimer.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Poll();
    }

    /// <summary>v0.1–v0.2 hid fenced files with the Hidden attribute. Give every one of them back.</summary>
    private void RestoreHiddenFiles()
    {
        if (Config.HiddenByJardines is not { Count: > 0 } hidden)
        {
            Config.HiddenByJardines = null;
            return;
        }

        var failed = new List<string>();
        foreach (var p in hidden)
        {
            try
            {
                if (!File.Exists(p) && !Directory.Exists(p)) continue;
                var attrs = File.GetAttributes(p);
                if ((attrs & FileAttributes.Hidden) != 0) File.SetAttributes(p, attrs & ~FileAttributes.Hidden);
            }
            catch (Exception ex)
            {
                Log.Error($"Could not unhide {p}", ex);
                failed.Add(p);
            }
        }
        Config.HiddenByJardines = failed.Count > 0 ? failed : null; // retried next start
        SaveNow();
    }

    private void CheckArrangeFlags(bool askToFix)
    {
        if (_icons.GetArrangeFlags() is not { } flags) return;
        ArrangeBlocked = flags.AutoArrange;
        if (!askToFix || !(flags.AutoArrange || flags.SnapToGrid)) return;

        var answer = MessageBox.Show(
            "Jardines arranges your desktop icons inside fences. For that, two desktop options must be off:\n\n" +
            "    • Auto arrange icons\n    • Align icons to grid\n\n" +
            "Turn them off now? (Desktop right-click → View. Your icons won't move until you put them in a fence.)",
            "Jardines", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) FixArrangeFlags();
    }

    public void FixArrangeFlags()
    {
        _icons.DisableArrangeFlags();
        ArrangeBlocked = false;
        _layoutAll = true;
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
        foreach (var v in _views.Values) PlaceWindow(v.Window);
        _layoutAll = true; // icon coordinates shift with the monitors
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

    public int SavedLayoutCount => Config.Fences.SelectMany(f => f.Placements.Keys).Distinct().Count();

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

    /// <summary>v0.1 stored one DIP position per fence; turn it into a placement for today's setup.</summary>
    private void MigrateSingleMonitorGeometry()
    {
        foreach (var f in Config.Fences.Where(f => f.Placements.Count == 0 && f.Left is not null))
        {
            var s = _display.Primary.Scale;
            var left = (int)Math.Round(f.Left!.Value * s);
            var top = (int)Math.Round((f.Top ?? 0) * s);
            var px = new RECT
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

    // ---------------------------------------------------------------- fences

    private FenceModel AddFenceModel(string title, FenceKind kind, string? portalPath, MonitorInfo monitor, int slot)
    {
        var f = new FenceModel { Title = title, Kind = kind, PortalPath = portalPath };
        f.Placements[_display.Key] = NewPlacement(monitor, slot);
        f.LastLayout = _display.Key;
        Config.Fences.Add(f);
        return f;
    }

    public FenceModel CreateFence(string title, FenceKind kind = FenceKind.Standard, string? portalPath = null)
    {
        if (FencesHidden) SetFencesHidden(false);
        _display = DisplaySetup.Current();
        // New fences appear on the monitor you're working on, cascaded.
        var f = AddFenceModel(title, kind, portalPath, _display.AtCursor(), slot: Config.Fences.Count % 8);
        OpenView(f);
        RequestSave();
        return f;
    }

    /// <summary>Deletes a fence. Its icons stay on the desktop exactly where they are.</summary>
    public void DeleteFence(FenceModel f)
    {
        foreach (var name in f.Items) _expected.Remove(name);
        Config.Fences.Remove(f);
        if (_views.Remove(f.Id, out var v))
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        RequestSave();
    }

    private void OpenView(FenceModel f)
    {
        var w = new FenceWindow(f, this);
        // Owned by the desktop window: sits above the icons, below normal apps, survives Win+D.
        var progman = DesktopShell.Progman;
        if (progman != IntPtr.Zero) new WindowInteropHelper(w).Owner = progman;

        var view = new FenceView(w, _backdrops.Create());
        w.Closed += (_, _) => OnWindowClosed(f, view);
        _views[f.Id] = view;

        PlaceWindow(w);   // position before it becomes visible
        w.Show();
        PlaceWindow(w);   // Show() can nudge WPF's idea of the size; re-assert it
        if (FencesHidden) w.Hide();
        UpdateBackdrop(view);
        _layoutSoon.Add(f.Id);
    }

    private void OnWindowClosed(FenceModel f, FenceView view)
    {
        view.Backdrop.Destroy();
        if (_views.TryGetValue(f.Id, out var current) && current == view) _views.Remove(f.Id);
        if (_interacting == view.Window) _interacting = null;
        if (_shuttingDown || _reloading || !Config.Fences.Contains(f)) return;

        // Our owner (Explorer's desktop) went away, e.g. Explorer restarted. Rebuild once it's back.
        _icons.Reset();
        _layoutAll = true;
        RecreateLater(f, attempt: 0);
    }

    private void RecreateLater(FenceModel f, int attempt)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_shuttingDown || !Config.Fences.Contains(f) || _views.ContainsKey(f.Id)) return;
            if (DesktopShell.FindDefView() == IntPtr.Zero && attempt < 30) { RecreateLater(f, attempt + 1); return; }
            OpenView(f);
        };
        t.Start();
    }

    private bool TryGetView(FenceWindow w, out FenceView view) =>
        _views.TryGetValue(w.Model.Id, out view!) && view.Window == w;

    // ---------------------------------------------------------------- fence window callbacks

    public void OnFenceGeometryChanged(FenceWindow w)
    {
        if (!TryGetView(w, out var v)) return;
        UpdateBackdrop(v);
        if (w.Model.Kind != FenceKind.Standard) return;

        if (_interacting == w)
        {
            if (!_liveTimer.IsEnabled) _liveTimer.Start(); // icons follow while dragging (throttled)
        }
        else
        {
            _layoutSoon.Add(w.Model.Id);
        }
    }

    public void OnAppearanceChanged(FenceWindow w)
    {
        if (TryGetView(w, out var v)) UpdateBackdrop(v);
    }

    public void OnInteractionStarted(FenceWindow w) => _interacting = w;

    /// <summary>Called when the user finishes moving or resizing a fence.</summary>
    public void OnFenceArrangedByUser(FenceWindow w)
    {
        if (_interacting == w)
        {
            _interacting = null;
            _liveTimer.Stop();
        }
        if (GetWindowRect(w.Hwnd, out var px))
        {
            _display = DisplaySetup.Current();
            w.Model.Placements[_display.Key] = PlacementMath.Capture(px, w.ExpandedHeight, _display);
            w.Model.LastLayout = _display.Key;
            RequestSave();
        }
        _layoutSoon.Add(w.Model.Id);
        Poll();
    }

    public void RequestLayout(FenceModel f)
    {
        _layoutSoon.Add(f.Id);
        Poll();
    }

    private void UpdateBackdrop(FenceView v)
    {
        var w = v.Window;
        var f = w.Model;
        Drawing.Color color;
        try { color = Drawing.ColorTranslator.FromHtml(f.Color); }
        catch { color = Drawing.Color.Black; }

        v.Backdrop.Update(new BackdropState(
            w.FenceRectPx ?? default,
            color,
            (byte)Math.Round(Math.Clamp(f.Opacity, 0, 1) * 255),
            (int)Math.Round(8 * w.Scale),
            Visible: f.Kind == FenceKind.Standard && !FencesHidden && w.IsVisible));
    }

    // ---------------------------------------------------------------- icon arrangement

    private void Poll()
    {
        if (_shuttingDown || FencesHidden || _interacting is not null) return;

        var snap = _icons.Snapshot();
        if (snap is null) return;
        _snapshot?.Dispose();
        _snapshot = snap;
        _iconRects = snap.Icons.Select(i => new RECT
        {
            Left = snap.Origin.X + i.Position.X,
            Top = snap.Origin.Y + i.Position.Y,
            Right = snap.Origin.X + i.Position.X + snap.Spacing.X,
            Bottom = snap.Origin.Y + i.Position.Y + snap.Spacing.Y,
        }).ToList();

        // With "Auto arrange" on, Explorer moves icons back as soon as we place them; don't fight it.
        ArrangeBlocked = _icons.GetArrangeFlags()?.AutoArrange == true;
        if (ArrangeBlocked) return;

        var grids = new Dictionary<FenceModel, FenceGrid>();
        foreach (var v in _views.Values)
            if (v.Window.Model.Kind == FenceKind.Standard && TryGetGrid(v.Window, snap, out var g))
                grids[v.Window.Model] = g;

        var dirty = new HashSet<FenceModel>();
        if (_layoutAll)
        {
            dirty.UnionWith(grids.Keys);
            _layoutAll = false;
        }
        else
        {
            foreach (var icon in snap.Icons) Reconcile(icon, snap, grids, dirty);
        }
        foreach (var f in grids.Keys.Where(f => _layoutSoon.Contains(f.Id))) dirty.Add(f);
        _layoutSoon.Clear();

        foreach (var f in dirty)
            if (grids.TryGetValue(f, out var g)) Layout(f, g, snap, force: false);

        _lastSeen = new Dictionary<string, POINT>(Names);
        foreach (var i in snap.Icons) _lastSeen[i.Name] = i.Position;
        foreach (var v in _views.Values)
            v.Window.SetEmptyHint(!v.Window.Model.Items.Any(snap.ByName.ContainsKey));
        if (dirty.Count > 0) RequestSave();
    }

    /// <summary>Updates fence membership for one icon based on where it is now.</summary>
    private void Reconcile(DesktopIcon icon, IconSnapshot snap, Dictionary<FenceModel, FenceGrid> grids, HashSet<FenceModel> dirty)
    {
        var center = new POINT(icon.Position.X + snap.Spacing.X / 2, icon.Position.Y + snap.Spacing.Y / 2);
        var target = grids.FirstOrDefault(kv => kv.Value.Contains(center)).Key;
        var member = FindFenceContaining(icon.Name);

        if (member is null)
        {
            // Only icons the user just dropped here (or brand-new ones) join a fence; icons a fence
            // happens to be moved over stay loose.
            var justMoved = !_lastSeen.TryGetValue(icon.Name, out var before) || !SamePlace(before, icon.Position, 2);
            if (target is not null && justMoved) Insert(target, icon.Name, grids[target], center, snap, dirty);
            return;
        }

        if (!_expected.TryGetValue(icon.Name, out var expected))
        {
            dirty.Add(member); // e.g. newly added by a rule: just lay it out
            return;
        }
        if (SamePlace(expected, icon.Position, snap.Spacing.X / 2, snap.Spacing.Y / 2)) return;

        // Not where we put it, but it hasn't moved since the last look either: our move simply
        // hasn't landed (or Explorer refused it). Try again rather than drop it from the fence.
        if (_lastSeen.TryGetValue(icon.Name, out var lastPos) && SamePlace(lastPos, icon.Position, 2))
        {
            dirty.Add(member);
            return;
        }

        // The user dragged a fenced icon somewhere else.
        RemoveName(member, icon.Name);
        dirty.Add(member);
        if (target is not null) Insert(target, icon.Name, grids[target], center, snap, dirty);
        else _expected.Remove(icon.Name);
    }

    private void Insert(FenceModel f, string name, FenceGrid grid, POINT center, IconSnapshot snap, HashSet<FenceModel> dirty)
    {
        if (FindFenceContaining(name) is { } previous)
        {
            RemoveName(previous, name);
            dirty.Add(previous);
        }
        var present = f.Items.Where(snap.ByName.ContainsKey).ToList();
        var index = grid.IndexAt(center, present.Count);
        if (index >= present.Count) f.Items.Add(name);
        else f.Items.Insert(f.Items.FindIndex(n => Names.Equals(n, present[index])), name);
        dirty.Add(f);
    }

    private static void RemoveName(FenceModel f, string name) => f.Items.RemoveAll(n => Names.Equals(n, name));

    private static bool SamePlace(POINT a, POINT b, int tolX, int? tolY = null) =>
        Math.Abs(a.X - b.X) <= tolX && Math.Abs(a.Y - b.Y) <= (tolY ?? tolX);

    private bool TryGetGrid(FenceWindow w, IconSnapshot snap, out FenceGrid grid)
    {
        grid = default;
        if (!w.IsVisible || w.FenceRectPx is not { } r || snap.Spacing.X <= 0 || snap.Spacing.Y <= 0) return false;

        var pad = (int)Math.Round(BodyPaddingDip * w.Scale);
        var body = new RECT
        {
            Left = r.Left + pad - snap.Origin.X,
            Top = r.Top + w.TitlePx + pad - snap.Origin.Y,
            Right = r.Right - pad - snap.Origin.X,
            Bottom = r.Bottom - pad - snap.Origin.Y,
        };
        if (body.Width <= 0) return false;

        var cols = Math.Max(1, body.Width / snap.Spacing.X);
        grid = new FenceGrid(body, cols, snap.Spacing.X, snap.Spacing.Y, Math.Max(0, (body.Width - cols * snap.Spacing.X) / 2));
        return true;
    }

    /// <summary>Puts a fence's icons on its grid, in order, and grows the fence if they don't fit.</summary>
    private void Layout(FenceModel f, FenceGrid grid, IconSnapshot snap, bool force)
    {
        var present = f.Items.Where(snap.ByName.ContainsKey).Select(n => snap.ByName[n]).ToList();
        var moves = new List<(IntPtr, POINT)>();
        for (var i = 0; i < present.Count; i++)
        {
            var slot = grid.Slot(i);
            _expected[present[i].Name] = slot;
            if (force || !SamePlace(present[i].Position, slot, 0)) moves.Add((present[i].Pidl, slot));
        }
        _icons.Position(moves);

        if (force || present.Count == 0) return;
        var rows = (present.Count + grid.Cols - 1) / grid.Cols;
        var missing = rows * grid.CellH - grid.Body.Height;
        if (missing > 0) Grow(f, missing);
    }

    private void Grow(FenceModel f, int missingPx)
    {
        if (!_views.TryGetValue(f.Id, out var v) || v.Window.FenceRectPx is not { } r) return;
        var w = v.Window;
        var monitor = _display.FromRect(r);
        var maxDip = (monitor.Work.Bottom - r.Top) / w.Scale;
        var newHeight = Math.Min(w.ExpandedHeight + Math.Ceiling(missingPx / w.Scale) + 2, maxDip);
        if (newHeight <= w.ExpandedHeight + 0.5) return; // already as tall as the screen allows

        w.GrowTo(newHeight);
        if (f.Placements.TryGetValue(_display.Key, out var p)) p.Height = newHeight;
        RequestSave();
    }

    private void LiveLayout()
    {
        if (_interacting is not { } w || _snapshot is null || w.Model.Kind != FenceKind.Standard) return;
        if (TryGetGrid(w, _snapshot, out var g)) Layout(w.Model, g, _snapshot, force: true);
    }

    /// <summary>Used by the quick-hide hook: is there a desktop icon under this screen point?</summary>
    public bool IsIconAt(POINT p) =>
        !FencesHidden && _iconRects.Any(r => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom);

    // ---------------------------------------------------------------- items

    public FenceModel? FindFenceContaining(string name) =>
        Config.Fences.FirstOrDefault(f => f.Kind == FenceKind.Standard && f.Items.Contains(name, Names));

    /// <summary>Puts desktop items into a fence (pulling them out of any other fence).</summary>
    public void AddItems(FenceModel target, IEnumerable<string> names)
    {
        if (target.Kind != FenceKind.Standard) return;
        foreach (var name in names)
        {
            if (FindFenceContaining(name) is { } owner)
            {
                if (owner == target) continue;
                RemoveName(owner, name);
                _layoutSoon.Add(owner.Id);
            }
            target.Items.Add(name);
            _expected.Remove(name);
        }
        _layoutSoon.Add(target.Id);
        RequestSave();
    }

    // ---------------------------------------------------------------- quick-hide

    public void ToggleQuickHide() => SetFencesHidden(!FencesHidden);

    public void SetFencesHidden(bool hidden)
    {
        FencesHidden = hidden;
        Config.IconsHiddenByJardines = hidden; // so a crash while hidden is undone on next start
        foreach (var v in _views.Values)
        {
            if (hidden) v.Window.Hide();
            else v.Window.Show();
            UpdateBackdrop(v);
        }
        DesktopShell.SetIconsVisible(!hidden);
        SaveNow();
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
        if (Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal)) return false;
        try { return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
        catch { return false; }
    }

    public void OnDesktopItemCreated(string path)
    {
        if (FindFenceContaining(path) is { } owner)
        {
            // Saved by delete + recreate: Explorer may have put it elsewhere. Put it back.
            _expected.Remove(path);
            _layoutSoon.Add(owner.Id);
            return;
        }
        if (!File.Exists(path) && !Directory.Exists(path) || !IsSortable(path)) return;
        if (MatchRule(path) is { } target) AddItems(target, new[] { path });
    }

    public void OnDesktopItemRenamed(string oldPath, string newPath)
    {
        if (FindFenceContaining(oldPath) is not { } f)
        {
            OnDesktopItemCreated(newPath);
            return;
        }
        f.Items[f.Items.FindIndex(n => Names.Equals(n, oldPath))] = newPath;
        if (_expected.Remove(oldPath, out var pos)) _expected[newPath] = pos;
        if (_lastSeen.Remove(oldPath, out var seen)) _lastSeen[newPath] = seen;
        RequestSave();
    }

    public void OnDesktopItemDeleted(string path)
    {
        // Don't treat a delete + recreate save as "dragged out of the fence".
        _expected.Remove(path);

        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (File.Exists(path) || Directory.Exists(path)) return;
            if (FindFenceContaining(path) is { } f)
            {
                RemoveName(f, path);
                _layoutSoon.Add(f.Id); // close the gap
                RequestSave();
            }
        };
        t.Start();
    }

    public int ApplyRulesNow()
    {
        var moved = 0;
        foreach (var p in Directory.EnumerateFileSystemEntries(DesktopPaths.UserDesktop))
        {
            if (FindFenceContaining(p) is not null || !IsSortable(p)) continue;
            if (MatchRule(p) is not { } target) continue;
            AddItems(target, new[] { p });
            moved++;
        }
        Poll();
        return moved;
    }

    // ---------------------------------------------------------------- snapshots

    public string SaveSnapshot() => _store.SaveSnapshot(Config);

    public void RestoreSnapshot(string path)
    {
        if (_store.LoadFrom(path) is not { } cfg) return;

        _reloading = true;
        foreach (var v in _views.Values.ToList())
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        _views.Clear();
        _reloading = false;

        cfg.QuickHideTrigger = Config.QuickHideTrigger;
        cfg.QuickHideEnabled = null;
        cfg.HiddenByJardines = null;
        cfg.IconsHiddenByJardines = false;
        Config = cfg;

        if (FencesHidden) SetFencesHidden(false);
        MigrateSingleMonitorGeometry(); // snapshots taken with v0.1
        _expected.Clear();
        _layoutAll = true;
        foreach (var f in Config.Fences) OpenView(f);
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
        foreach (var t in new[] { _saveTimer, _displayTimer, _pollTimer, _liveTimer }) t.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        if (FencesHidden) DesktopShell.SetIconsVisible(true);
        Config.IconsHiddenByJardines = false;
        SaveNow();

        foreach (var v in _views.Values.ToList())
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        _backdrops.Dispose();
        _snapshot?.Dispose();
        _icons.Reset();
    }
}
