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
/// Owns the configuration, the garden windows and the arrangement of the real desktop icons.
///
/// A standard garden never hides anything. Its icons are ordinary desktop icons that Jardines
/// positions inside the garden's area (through Explorer's folder view). Membership follows the
/// icons: drag an icon into a garden and it joins, drag it out and it leaves. If Jardines stops
/// or crashes, every icon is still a normal, visible desktop icon.
/// </summary>
public sealed class GardenManager
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private const int BodyPaddingDip = 4;

    private sealed record GardenView(GardenWindow Window, Backdrop Backdrop);

    /// <summary>Grid of icon cells inside a garden body, in desktop-view coordinates.</summary>
    private readonly record struct GardenGrid(RECT Body, int Cols, int CellW, int CellH, int OffsetX)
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
    private readonly Dictionary<Guid, GardenView> _views = new();
    private readonly DesktopIcons _icons = new();
    private readonly BackdropHost _backdrops = new();
    /// <summary>Where Jardines last put each grouped icon.</summary>
    private readonly Dictionary<string, POINT> _expected = new(Names);
    /// <summary>Where every icon was at the previous poll (to spot icons the user just moved).</summary>
    private Dictionary<string, POINT> _lastSeen = new(Names);
    private readonly HashSet<Guid> _layoutSoon = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer _displayTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    /// <summary>Safety net only: changes normally arrive as desktop events or mouse-ups (see <see cref="RequestPoll"/>).</summary>
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    /// <summary>Throttles event-driven polls (Explorer raises several events per change).</summary>
    private readonly DispatcherTimer _pollSoonTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    /// <summary>A second look shortly after moving icons or a mouse-up, for changes that land late.</summary>
    private readonly DispatcherTimer _followUpTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DesktopChangeMonitor _changes;
    /// <summary>Gardens that were just moved, resized or created: loose icons under them get pushed aside.</summary>
    private readonly HashSet<Guid> _pushSoon = new();
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private DisplaySetup _display = DisplaySetup.Current();
    private IconSnapshot? _snapshot;
    private volatile DesktopHitTest _hitTest = DesktopHitTest.Empty;
    private GardenWindow? _interacting;
    private bool _layoutAll = true;
    private bool _shuttingDown;
    private bool _reloading;

    public GardenManager(AppConfig config, ConfigStore store)
    {
        Config = config;
        _store = store;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _displayTimer.Tick += (_, _) => { _displayTimer.Stop(); ApplyDisplayLayout(); };
        _pollTimer.Tick += (_, _) => Poll();
        _pollSoonTimer.Tick += (_, _) => { _pollSoonTimer.Stop(); Poll(); };
        _followUpTimer.Tick += (_, _) => { _followUpTimer.Stop(); Poll(); };
        _changes = new DesktopChangeMonitor(RequestPoll);
        _liveTimer.Tick += (_, _) => { _liveTimer.Stop(); LiveLayout(); };
    }

    public AppConfig Config { get; private set; }
    public ConfigStore Store => _store;
    public bool GardensHidden { get; private set; }

    /// <summary>Explorer's "Auto arrange icons" is on, which stops Jardines from placing icons.</summary>
    public bool ArrangeBlocked { get; private set; }

    public void Start()
    {
        RestoreHiddenFiles();

        // If quick-hide had the icons switched off when Jardines last stopped, switch them back on.
        if (Config.IconsHiddenByJardines)
        {
            DesktopShell.SetIconsVisible(true);
            Config.IconsHiddenByJardines = false;
        }

        _display = DisplaySetup.Current();
        if (Config.Gardens.Count == 0)
            AddGardenModel(Loc.Get("NewGarden"), GardenKind.Standard, null, _display.Primary, slot: 0);
        foreach (var f in Config.Gardens) OpenView(f);
        SaveNow();

        CheckArrangeFlags(askToFix: true);
        _changes.EnsureAttached(DesktopShell.FindListView());
        _pollTimer.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Poll();
    }

    /// <summary>v0.1–v0.2 hid grouped files with the Hidden attribute. Give every one of them back.</summary>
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

        var answer = MessageBox.Show(Loc.Get("ArrangePrompt"), "Jardines", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) FixArrangeFlags();
    }

    /// <summary>Switches the UI language ("en", "es" or "auto").</summary>
    public void SetLanguage(string code)
    {
        Config.Language = code;
        Loc.SetLanguage(code);
        foreach (var v in _views.Values) v.Window.RefreshTexts();
        SaveNow();
    }

    public void FixArrangeFlags()
    {
        _icons.DisableArrangeFlags();
        ArrangeBlocked = false;
        _layoutAll = true;
        RequestPoll();
    }

    // ---------------------------------------------------------------- display layouts

    /// <summary>The current monitor setup. Gardens keep one placement per setup.</summary>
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

    /// <summary>Re-places every garden for the display setup that's connected now.</summary>
    public void ApplyDisplayLayout()
    {
        if (_shuttingDown) return;
        _display = DisplaySetup.Current();
        foreach (var v in _views.Values) PlaceWindow(v.Window);
        _layoutAll = true; // icon coordinates shift with the monitors
        RequestPoll();
        RequestSave();
    }

    /// <summary>The placement for the current setup, deriving (and saving) one if this setup is new.</summary>
    private GardenPlacement PlacementFor(GardenModel f)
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

    private void PlaceWindow(GardenWindow w)
    {
        var p = PlacementFor(w.Model);
        w.ExpandedHeight = p.Height;
        w.Place(PlacementMath.ToPixels(p, w.VisibleHeightDip, _display));
    }

    public int SavedLayoutCount => Config.Gardens.SelectMany(f => f.Placements.Keys).Distinct().Count();

    /// <summary>Drops the placements saved for display setups other than the current one.</summary>
    public void ForgetOtherDisplayLayouts()
    {
        foreach (var f in Config.Gardens)
        {
            foreach (var key in f.Placements.Keys.Where(k => k != _display.Key).ToList()) f.Placements.Remove(key);
            if (f.Placements.ContainsKey(_display.Key)) f.LastLayout = _display.Key;
        }
        SaveNow();
    }

    private static GardenPlacement NewPlacement(MonitorInfo m, int slot)
    {
        var x = 60.0 + slot * 36;
        var y = 60.0 + slot * 36;
        var waW = m.Work.Width / m.Scale;
        var waH = m.Work.Height / m.Scale;
        return new GardenPlacement
        {
            Monitor = m.Device,
            X = x,
            Y = y,
            RelX = waW > 0 ? x / waW : 0,
            RelY = waH > 0 ? y / waH : 0,
        };
    }

    // ---------------------------------------------------------------- gardens

    private GardenModel AddGardenModel(string title, GardenKind kind, string? portalPath, MonitorInfo monitor, int slot)
    {
        var f = new GardenModel { Title = title, Kind = kind, PortalPath = portalPath };
        f.Placements[_display.Key] = NewPlacement(monitor, slot);
        f.LastLayout = _display.Key;
        Config.Gardens.Add(f);
        return f;
    }

    public GardenModel CreateGarden(string title, GardenKind kind = GardenKind.Standard, string? portalPath = null)
    {
        if (GardensHidden) SetGardensHidden(false);
        _display = DisplaySetup.Current();
        // New gardens appear on the monitor you're working on, cascaded.
        var f = AddGardenModel(title, kind, portalPath, _display.AtCursor(), slot: Config.Gardens.Count % 8);
        OpenView(f);
        _pushSoon.Add(f.Id);
        RequestSave();
        return f;
    }

    /// <summary>Deletes a garden. Its icons stay on the desktop exactly where they are.</summary>
    public void DeleteGarden(GardenModel f)
    {
        foreach (var name in f.Items) _expected.Remove(name);
        Config.Gardens.Remove(f);
        if (_views.Remove(f.Id, out var v))
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        RequestSave();
    }

    private void OpenView(GardenModel f)
    {
        var w = new GardenWindow(f, this);
        // Owned by the desktop window: sits above the icons, below normal apps, survives Win+D.
        var progman = DesktopShell.Progman;
        if (progman != IntPtr.Zero) new WindowInteropHelper(w).Owner = progman;

        var view = new GardenView(w, _backdrops.Create());
        w.Closed += (_, _) => OnWindowClosed(f, view);
        _views[f.Id] = view;

        PlaceWindow(w);   // position before it becomes visible
        w.Show();
        PlaceWindow(w);   // Show() can nudge WPF's idea of the size; re-assert it
        if (GardensHidden) w.Hide();
        UpdateBackdrop(view);
        LayoutSoon(f.Id);
    }

    private void OnWindowClosed(GardenModel f, GardenView view)
    {
        view.Backdrop.Destroy();
        if (_views.TryGetValue(f.Id, out var current) && current == view) _views.Remove(f.Id);
        PublishGardenRects();
        if (_interacting == view.Window) _interacting = null;
        if (_shuttingDown || _reloading || !Config.Gardens.Contains(f)) return;

        // Our owner (Explorer's desktop) went away, e.g. Explorer restarted. Rebuild once it's back.
        _icons.Reset();
        _layoutAll = true;
        RecreateLater(f, attempt: 0);
    }

    private void RecreateLater(GardenModel f, int attempt)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_shuttingDown || !Config.Gardens.Contains(f) || _views.ContainsKey(f.Id)) return;
            if (DesktopShell.FindDefView() == IntPtr.Zero && attempt < 30) { RecreateLater(f, attempt + 1); return; }
            OpenView(f);
        };
        t.Start();
    }

    private bool TryGetView(GardenWindow w, out GardenView view) =>
        _views.TryGetValue(w.Model.Id, out view!) && view.Window == w;

    // ---------------------------------------------------------------- garden window callbacks

    public void OnGardenGeometryChanged(GardenWindow w)
    {
        if (!TryGetView(w, out var v)) return;
        UpdateBackdrop(v);
        PublishGardenRects();
        if (w.Model.Kind != GardenKind.Standard) return;

        if (_interacting == w)
        {
            if (!_liveTimer.IsEnabled) _liveTimer.Start(); // icons follow while dragging (throttled)
        }
        else
        {
            LayoutSoon(w.Model.Id);
        }
    }

    public void OnAppearanceChanged(GardenWindow w)
    {
        if (TryGetView(w, out var v)) UpdateBackdrop(v);
    }

    public void OnInteractionStarted(GardenWindow w) => _interacting = w;

    /// <summary>Called when the user finishes moving or resizing a garden.</summary>
    public void OnGardenArrangedByUser(GardenWindow w)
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
        _pushSoon.Add(w.Model.Id);
        Poll();
    }

    public void RequestLayout(GardenModel f)
    {
        _layoutSoon.Add(f.Id);
        Poll();
    }

    private void UpdateBackdrop(GardenView v)
    {
        var w = v.Window;
        var f = w.Model;
        Drawing.Color color;
        try { color = Drawing.ColorTranslator.FromHtml(f.Color); }
        catch { color = Drawing.Color.Black; }

        v.Backdrop.Update(new BackdropState(
            w.GardenRectPx ?? default,
            color,
            (byte)Math.Round(Math.Clamp(f.Opacity, 0, 1) * 255),
            (int)Math.Round(8 * w.Scale),
            Visible: f.Kind == GardenKind.Standard && !GardensHidden && w.IsVisible));
    }

    // ---------------------------------------------------------------- icon arrangement

    /// <summary>Look at the desktop icons soon (coalesces bursts of change notifications).</summary>
    public void RequestPoll()
    {
        if (!_shuttingDown && !_pollSoonTimer.IsEnabled) _pollSoonTimer.Start();
    }

    /// <summary>Mouse released over the desktop: an icon may just have been dropped into or out of a garden.</summary>
    public void OnDesktopMouseUp()
    {
        RequestPoll();
        _followUpTimer.Stop();
        _followUpTimer.Start();
    }

    private void LayoutSoon(Guid id)
    {
        _layoutSoon.Add(id);
        RequestPoll();
    }

    private void Poll()
    {
        if (_shuttingDown || GardensHidden || _interacting is not null) return;
        _pollSoonTimer.Stop();

        var snap = _icons.Snapshot();
        if (snap is null) return;
        _changes.EnsureAttached(snap.ListView); // re-subscribes after an Explorer restart
        _snapshot?.Dispose();
        _snapshot = snap;
        _hitTest = _hitTest.WithIcons(snap.Icons.Select(i => new RECT
        {
            Left = snap.Origin.X + i.Position.X,
            Top = snap.Origin.Y + i.Position.Y,
            Right = snap.Origin.X + i.Position.X + snap.Spacing.X,
            Bottom = snap.Origin.Y + i.Position.Y + snap.Spacing.Y,
        }).ToArray());

        // With "Auto arrange" on, Explorer moves icons back as soon as we place them; don't fight it.
        ArrangeBlocked = _icons.GetArrangeFlags()?.AutoArrange == true;
        if (ArrangeBlocked) return;

        var grids = new Dictionary<GardenModel, GardenGrid>();
        foreach (var v in _views.Values)
            if (v.Window.Model.Kind == GardenKind.Standard && TryGetGrid(v.Window, snap, out var g))
                grids[v.Window.Model] = g;

        var dirty = new HashSet<GardenModel>();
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

        var moved = false;
        foreach (var f in dirty)
            if (grids.TryGetValue(f, out var g)) moved |= Layout(f, g, snap, force: false);

        if (_pushSoon.Count > 0)
        {
            if (Config.PushIconsAside) moved |= PushLooseIcons(snap);
            _pushSoon.Clear();
        }
        // Check that the moves landed (and retry the ones that didn't) without waiting for the safety-net poll.
        if (moved && !_followUpTimer.IsEnabled) _followUpTimer.Start();

        _lastSeen = new Dictionary<string, POINT>(Names);
        foreach (var i in snap.Icons) _lastSeen[i.Name] = i.Position;
        foreach (var v in _views.Values)
            v.Window.SetEmptyHint(!v.Window.Model.Items.Any(snap.ByName.ContainsKey));
        if (dirty.Count > 0) RequestSave();
    }

    /// <summary>Updates garden membership for one icon based on where it is now.</summary>
    private void Reconcile(DesktopIcon icon, IconSnapshot snap, Dictionary<GardenModel, GardenGrid> grids, HashSet<GardenModel> dirty)
    {
        var center = new POINT(icon.Position.X + snap.Spacing.X / 2, icon.Position.Y + snap.Spacing.Y / 2);
        var target = grids.FirstOrDefault(kv => kv.Value.Contains(center)).Key;
        var member = FindGardenContaining(icon.Name);

        if (member is null)
        {
            // Only icons the user just dropped here (or brand-new ones) join a garden; icons a garden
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
        // hasn't landed (or Explorer refused it). Try again rather than drop it from the garden.
        if (_lastSeen.TryGetValue(icon.Name, out var lastPos) && SamePlace(lastPos, icon.Position, 2))
        {
            dirty.Add(member);
            return;
        }

        // The user dragged a grouped icon somewhere else.
        RemoveName(member, icon.Name);
        dirty.Add(member);
        if (target is not null) Insert(target, icon.Name, grids[target], center, snap, dirty);
        else _expected.Remove(icon.Name);
    }

    private void Insert(GardenModel f, string name, GardenGrid grid, POINT center, IconSnapshot snap, HashSet<GardenModel> dirty)
    {
        if (FindGardenContaining(name) is { } previous)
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

    private static void RemoveName(GardenModel f, string name) => f.Items.RemoveAll(n => Names.Equals(n, name));

    private static bool SamePlace(POINT a, POINT b, int tolX, int? tolY = null) =>
        Math.Abs(a.X - b.X) <= tolX && Math.Abs(a.Y - b.Y) <= (tolY ?? tolX);

    private bool TryGetGrid(GardenWindow w, IconSnapshot snap, out GardenGrid grid)
    {
        grid = default;
        if (!w.IsVisible || w.GardenRectPx is not { } r || snap.Spacing.X <= 0 || snap.Spacing.Y <= 0) return false;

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
        grid = new GardenGrid(body, cols, snap.Spacing.X, snap.Spacing.Y, Math.Max(0, (body.Width - cols * snap.Spacing.X) / 2));
        return true;
    }

    /// <summary>Puts a garden's icons on its grid, in order, and grows the garden if they don't fit.</summary>
    /// <returns>true if any icon had to be moved.</returns>
    private bool Layout(GardenModel f, GardenGrid grid, IconSnapshot snap, bool force)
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

        if (force || present.Count == 0) return moves.Count > 0;
        var rows = (present.Count + grid.Cols - 1) / grid.Cols;
        var missing = rows * grid.CellH - grid.Body.Height;
        if (missing > 0) Grow(f, missing);
        return moves.Count > 0;
    }

    private void Grow(GardenModel f, int missingPx)
    {
        if (!_views.TryGetValue(f.Id, out var v) || v.Window.GardenRectPx is not { } r) return;
        var w = v.Window;
        var monitor = _display.FromRect(r);
        var maxDip = (monitor.Work.Bottom - r.Top) / w.Scale;
        var newHeight = Math.Min(w.ExpandedHeight + Math.Ceiling(missingPx / w.Scale) + 2, maxDip);
        if (newHeight <= w.ExpandedHeight + 0.5) return; // already as tall as the screen allows

        w.GrowTo(newHeight);
        if (f.Placements.TryGetValue(_display.Key, out var p)) p.Height = newHeight;
        _pushSoon.Add(f.Id);
        RequestSave();
    }

    private void LiveLayout()
    {
        if (_interacting is not { } w || _snapshot is null || w.Model.Kind != GardenKind.Standard) return;
        if (TryGetGrid(w, _snapshot, out var g)) Layout(w.Model, g, _snapshot, force: true);
    }

    // ---------------------------------------------------------------- pushing loose icons aside

    /// <summary>
    /// Loose icons (in no garden) that a just-moved, resized or created garden now covers are moved
    /// to the nearest free spot on the desktop, so nothing ends up hidden behind a garden.
    /// </summary>
    /// <returns>true if any icon was moved.</returns>
    private bool PushLooseIcons(IconSnapshot snap)
    {
        var sp = snap.Spacing;
        if (sp.X <= 0 || sp.Y <= 0) return false;

        var visible = _views.Values.Where(v => v.Window.IsVisible).ToList();
        var pushers = visible.Where(v => _pushSoon.Contains(v.Window.Model.Id))
            .Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();
        if (pushers.Count == 0) return false;
        var gardens = visible.Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();

        RECT Cell(POINT pos) => new()
        {
            Left = snap.Origin.X + pos.X,
            Top = snap.Origin.Y + pos.Y,
            Right = snap.Origin.X + pos.X + sp.X,
            Bottom = snap.Origin.Y + pos.Y + sp.Y,
        };
        static POINT Center(RECT r) => new((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);

        var toPush = snap.Icons
            .Where(i => FindGardenContaining(i.Name) is null && pushers.Any(g => Contains(g, Center(Cell(i.Position)))))
            .OrderBy(i => i.Position.Y).ThenBy(i => i.Position.X)
            .ToList();
        if (toPush.Count == 0) return false;

        var pushed = toPush.Select(i => i.Name).ToHashSet(Names);
        var occupied = snap.Icons.Where(i => !pushed.Contains(i.Name))
            .Select(i => Cell(_expected.TryGetValue(i.Name, out var e) ? e : i.Position))
            .ToList();

        var moves = new List<(IntPtr, POINT)>();
        foreach (var icon in toPush)
        {
            if (FindFreeCell(icon.Position, sp, Cell, gardens, occupied) is not { } pos) continue;
            moves.Add((icon.Pidl, pos));
            occupied.Add(Cell(pos));
        }
        _icons.Position(moves);
        return moves.Count > 0;
    }

    /// <summary>
    /// The nearest icon position (stepping in whole icon cells from <paramref name="from"/>) that is
    /// fully on a monitor's work area and clear of gardens and other icons.
    /// </summary>
    private POINT? FindFreeCell(POINT from, POINT sp, Func<POINT, RECT> cell, List<RECT> gardens, List<RECT> occupied)
    {
        const int maxRings = 60;
        for (var ring = 1; ring <= maxRings; ring++)
        {
            POINT? best = null;
            var bestDist = long.MaxValue;
            for (var dy = -ring; dy <= ring; dy++)
            {
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue; // ring perimeter only
                    var pos = new POINT(from.X + dx * sp.X, from.Y + dy * sp.Y);
                    var r = cell(pos);
                    if (!_display.Monitors.Any(m => Inside(r, m.Work))) continue;
                    if (gardens.Any(g => Intersects(g, r)) || occupied.Any(o => Intersects(o, r))) continue;

                    var dist = (long)dx * dx * sp.X * sp.X + (long)dy * dy * sp.Y * sp.Y;
                    if (dist < bestDist) (best, bestDist) = (pos, dist);
                }
            }
            if (best is not null) return best;
        }
        return null;
    }

    private static bool Contains(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    private static bool Inside(RECT inner, RECT outer) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    private static bool Intersects(RECT a, RECT b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    // ---------------------------------------------------------------- drawing new gardens

    /// <summary>
    /// Creates a garden where the user drew one (<paramref name="drawn"/> is in screen pixels).
    /// Loose icons inside the drawn area become its first members.
    /// </summary>
    public void CreateGardenFromDrawing(RECT drawn)
    {
        if (_shuttingDown || GardensHidden) return;
        _display = DisplaySetup.Current();
        var m = _display.FromRect(drawn);

        var frame = (int)Math.Round(GardenWindow.HitFrameDip * m.Scale);
        var minW = (int)Math.Round(GardenWindow.MinGardenWidthDip * m.Scale);
        var minH = (int)Math.Round(GardenWindow.MinGardenHeightDip * m.Scale);
        var px = new RECT
        {
            Left = drawn.Left - frame,
            Top = drawn.Top - frame,
            Right = Math.Max(drawn.Right, drawn.Left + minW) + frame,
            Bottom = Math.Max(drawn.Bottom, drawn.Top + minH) + frame,
        };

        var f = new GardenModel { Title = Loc.Get("NewGarden") };
        f.Placements[_display.Key] = PlacementMath.Capture(px, px.Height / m.Scale, _display);
        f.LastLayout = _display.Key;

        if (_snapshot is { } snap)
        {
            var inside = snap.Icons
                .Where(i => FindGardenContaining(i.Name) is null && Contains(drawn, new POINT(
                    snap.Origin.X + i.Position.X + snap.Spacing.X / 2,
                    snap.Origin.Y + i.Position.Y + snap.Spacing.Y / 2)))
                .OrderBy(i => i.Position.Y).ThenBy(i => i.Position.X)
                .Select(i => i.Name);
            f.Items.AddRange(inside);
            foreach (var name in f.Items) _expected.Remove(name);
        }

        Config.Gardens.Add(f);
        OpenView(f);
        RequestSave();
        if (_views.TryGetValue(f.Id, out var v)) v.Window.PromptRename();
    }

    /// <summary>
    /// Icons and gardens as the mouse hook sees them. Safe to read from any thread; replaced
    /// (never changed) on the UI thread.
    /// </summary>
    public DesktopHitTest HitTest => _hitTest;

    private void PublishGardenRects()
    {
        var rects = new List<RECT>(_views.Count);
        foreach (var v in _views.Values)
            if (v.Window.IsVisible && GetWindowRect(v.Window.Hwnd, out var r)) rects.Add(r);
        _hitTest = _hitTest.WithGardens(rects.ToArray(), GardensHidden);
    }

    // ---------------------------------------------------------------- items

    public GardenModel? FindGardenContaining(string name) =>
        Config.Gardens.FirstOrDefault(f => f.Kind == GardenKind.Standard && f.Items.Contains(name, Names));

    /// <summary>Puts desktop items into a garden (pulling them out of any other garden).</summary>
    public void AddItems(GardenModel target, IEnumerable<string> names)
    {
        if (target.Kind != GardenKind.Standard) return;
        foreach (var name in names)
        {
            if (FindGardenContaining(name) is { } owner)
            {
                if (owner == target) continue;
                RemoveName(owner, name);
                LayoutSoon(owner.Id);
            }
            target.Items.Add(name);
            _expected.Remove(name);
        }
        LayoutSoon(target.Id);
        RequestSave();
    }

    // ---------------------------------------------------------------- quick-hide

    public void ToggleQuickHide() => SetGardensHidden(!GardensHidden);

    public void SetGardensHidden(bool hidden)
    {
        GardensHidden = hidden;
        Config.IconsHiddenByJardines = hidden; // so a crash while hidden is undone on next start
        foreach (var v in _views.Values)
        {
            if (hidden) v.Window.Hide();
            else v.Window.Show();
            UpdateBackdrop(v);
        }
        DesktopShell.SetIconsVisible(!hidden);
        PublishGardenRects();
        if (!hidden) RequestPoll();
        SaveNow();
    }

    // ---------------------------------------------------------------- rules + desktop changes

    private GardenModel? MatchRule(string path)
    {
        var isDir = Directory.Exists(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return Config.Gardens.FirstOrDefault(f =>
            f.Kind == GardenKind.Standard &&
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
        if (FindGardenContaining(path) is { } owner)
        {
            // Saved by delete + recreate: Explorer may have put it elsewhere. Put it back.
            _expected.Remove(path);
            LayoutSoon(owner.Id);
            return;
        }
        if (!File.Exists(path) && !Directory.Exists(path) || !IsSortable(path)) return;
        if (MatchRule(path) is { } target) AddItems(target, new[] { path });
    }

    public void OnDesktopItemRenamed(string oldPath, string newPath)
    {
        if (FindGardenContaining(oldPath) is not { } f)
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
        // Don't treat a delete + recreate save as "dragged out of the garden".
        _expected.Remove(path);

        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (File.Exists(path) || Directory.Exists(path)) return;
            if (FindGardenContaining(path) is { } f)
            {
                RemoveName(f, path);
                LayoutSoon(f.Id); // close the gap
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
            if (FindGardenContaining(p) is not null || !IsSortable(p)) continue;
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
        cfg.Language = Config.Language;
        cfg.HiddenByJardines = null;
        cfg.IconsHiddenByJardines = false;
        Config = cfg;

        if (GardensHidden) SetGardensHidden(false);
        _expected.Clear();
        _layoutAll = true;
        foreach (var f in Config.Gardens) OpenView(f);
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
        foreach (var t in new[] { _saveTimer, _displayTimer, _pollTimer, _pollSoonTimer, _followUpTimer, _liveTimer }) t.Stop();
        _changes.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        if (GardensHidden) DesktopShell.SetIconsVisible(true);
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
