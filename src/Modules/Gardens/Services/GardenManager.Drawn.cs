using System.IO;
using Gardens.Models;
using Gardens.Native;
using Gardens.Views;
using static Huma.Core.Native.NativeMethods;

namespace Gardens.Services;

/// <summary>
/// HDE's own desktop (<see cref="DesktopLook.DrawnByHde"/>): Explorer stops drawing the desktop's
/// icons, every garden draws its items, and the loose items (in no garden) are drawn on a grid by
/// <see cref="LooseDesktop"/>. Nothing moves or parks Explorer's icons then, so pages switch at once.
/// The items themselves are the same files and shortcuts either way.
/// </summary>
public sealed partial class GardenManager
{
    private LooseDesktop? _loose;
    /// <summary>The first look since HDE took over the desktop: loose items keep the places Explorer had them in.</summary>
    private bool _drawnStarted;
    /// <summary>The previous look found the desktop empty after items (Explorer reloading it, maybe).</summary>
    private bool _emptyOnce;
    /// <summary>How many icons the previous look found on the desktop.</summary>
    private int _iconsBefore;
    /// <summary>Loose items at the previous look (to tell the new ones).</summary>
    private HashSet<string>? _looseBefore;
    /// <summary>Loose items no longer on the desktop, and since when: their places are forgotten after a while.</summary>
    private readonly Dictionary<string, DateTime> _looseGone = new(Names);
    /// <summary>Where the mouse was last released over the desktop: something dropped there lands there.</summary>
    private (POINT At, DateTime Until)? _lastDesktopDrop;
    private static readonly TimeSpan LooseForgottenAfter = TimeSpan.FromMinutes(2);

    /// <summary>HDE draws the desktop now.</summary>
    public bool DesktopDrawn => Config.DesktopDrawn;

    /// <summary>HDE's own desktop, or Explorer's icons (with gardens moving them about).</summary>
    public void SetDesktopLook(DesktopLook look)
    {
        if (Config.Desktop == look) return;
        var wasDrawn = Config.DesktopDrawn;
        Config.Desktop = look;
        ApplyDesktopLook(wasDrawn);
    }

    private void ApplyDesktopLook(bool wasDrawn)
    {
        var drawn = Config.DesktopDrawn;
        GardenModel.DesktopDrawnByHde = drawn;
        if (drawn && !wasDrawn)
        {
            _drawnStarted = false;
            _looseBefore = null;
            HideExplorerIcons();
        }
        else if (!drawn && wasDrawn)
        {
            _loose?.HideAll();
            using (var snap = _icons.Snapshot())
                if (snap is not null) PlaceLooseIcons(_icons, snap, Config, _display, _parked);
            ShowExplorerIcons();
            _layoutAll = true; // the gardens' icons come back into them (or go off screen)
            foreach (var v in _views.Values) _pushSoon.Add(v.Window.Model.Id);
        }
        foreach (var f in Config.Gardens.Where(g => g.Kind == GardenKind.Standard)) ApplyGardenSettings(f);
        UpdateWallpaper();
        RequestPoll();
        SaveNow();
    }

    /// <summary>Explorer stops drawing the desktop's icons (recorded first, so a crash still gets them back).</summary>
    private void HideExplorerIcons()
    {
        if (!Config.ExplorerIconsOffForHde)
        {
            Config.ExplorerIconsOffForHde = true;
            SaveNow();
        }
        if (!_icons.HideForHde()) Log.Error("Explorer's desktop icons couldn't be switched off");
        StartHideCheck();
    }

    /// <summary>The first look draws HDE's items, then switches Explorer's icons off (on the next start, not before).</summary>
    private bool _hideAfterDrawing;
    /// <summary>Explorer's icons being switched off on a thread of their own (the first look's).</summary>
    private Task? _hidingElsewhere;

    /// <summary>
    /// Explorer's icons switched off on a thread of their own, after HDE has drawn its items over them (in
    /// the same places, so nothing shows the switch): Explorer reloads its desktop then, and the call
    /// waits for it, a second or more that HDE's other windows needn't wait. Recorded first, as always.
    /// </summary>
    private void HideExplorerIconsElsewhere()
    {
        if (!Config.ExplorerIconsOffForHde)
        {
            Config.ExplorerIconsOffForHde = true;
            SaveNow();
        }
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var hiding = DesktopIcons.Elsewhere(icons => icons.HideForHde());
        _hidingElsewhere = hiding;
        hiding.ContinueWith(t => ui.InvokeAsync(() =>
        {
            if (ReferenceEquals(_hidingElsewhere, hiding)) _hidingElsewhere = null;
            if (_shuttingDown || !Config.DesktopDrawn)
            {
                // Finished after HDE stopped drawing the desktop (or is ending): Explorer's icons
                // back, or the desktop would stay empty.
                if (t.IsCompletedSuccessfully && t.Result) DesktopIcons.Elsewhere(icons => { icons.ShowAfterHde(); return true; });
                return;
            }
            if (!(t.IsCompletedSuccessfully && t.Result)) Log.Error("Explorer's desktop icons couldn't be switched off");
            StartHideCheck();
        }), TaskScheduler.Default);
    }

    /// <summary>Whether the icons stayed off is seen a moment later (Explorer may drop it again).</summary>
    private void StartHideCheck()
    {
        if (_hideCheck is null)
        {
            _hideCheck = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _hideCheck.Tick += OnHideCheck;
        }
        if (!_hideCheck.IsEnabled) _hideCheck.Start(); // not put off by the next look: those may come every second
    }

    private System.Windows.Threading.DispatcherTimer? _hideCheck;

    /// <summary>Looks at whether Explorer's icons stayed off: 1 after the first, then the other way's.</summary>
    private int _hideChecks;

    /// <summary>
    /// A moment after Explorer's icons were switched off: if they're back already, the other way is
    /// tried; if even that doesn't hold (some Windows builds keep their desktop icons shown whatever
    /// is done), HDE stops fighting Explorer, which would reload the desktop every second: the
    /// gardens arrange Explorer's icons instead, and the user is told once.
    /// </summary>
    private void OnHideCheck(object? sender, EventArgs e)
    {
        _hideCheck?.Stop();
        if (_shuttingDown || !Config.DesktopDrawn || _icons.IconsOff())
        {
            _hideChecks = 0;
            return;
        }
        if (++_hideChecks == 1)
        {
            _icons.HideTheOtherWay();
            _hideCheck?.Start();
            return;
        }
        _hideChecks = 0;
        FallBackToExplorerIcons();
    }

    /// <summary>Times Explorer's icons had to be switched off again lately (counted from <see cref="_rehidesSince"/>).</summary>
    private int _rehides;
    private DateTime _rehidesSince;

    /// <summary>
    /// Explorer shows its icons again and they're switched off again: now and then that's Explorer
    /// restarting, but again and again it's Explorer undoing it (some Windows builds do, within a
    /// second, and each time it reloads the whole desktop: it flickers). Three times in 15 seconds:
    /// the View menu's way is tried; still so, the gardens arrange Explorer's icons instead. A look
    /// now and then could miss it (the icons are off for a moment after each time); this can't.
    /// True if HDE no longer draws the desktop.
    /// </summary>
    private bool ExplorerWontKeepThemOff()
    {
        var now = DateTime.UtcNow;
        if (now - _rehidesSince > TimeSpan.FromSeconds(15))
        {
            _rehidesSince = now;
            _rehides = 0;
        }
        if (++_rehides < 3) return false;
        _rehides = 0;
        _rehidesSince = now;
        if (!_icons.HidesTheOtherWay)
        {
            _icons.HideTheOtherWay();
            return false;
        }
        FallBackToExplorerIcons();
        return true;
    }

    private void FallBackToExplorerIcons()
    {
        Log.Error("Explorer keeps showing its desktop icons: the gardens arrange them instead of HDE drawing the desktop");
        SetDesktopLook(DesktopLook.ExplorerIcons);
        GardensModule.ShowBalloon(Loc.Get("DesktopLookFellBack"));
    }

    private void ShowExplorerIcons()
    {
        if (!Config.ExplorerIconsOffForHde) return;
        // Still being switched off (the first look's, on a thread of its own): that comes first, or it would undo this.
        var stillHiding = false;
        try { stillHiding = _hidingElsewhere is { } hiding && !hiding.Wait(TimeSpan.FromSeconds(5)); }
        catch (Exception) { /* failed: nothing to undo */ }
        _icons.ShowAfterHde();
        if (stillHiding)
        {
            // It may still switch them off after this: kept recorded, so the next start (or the
            // watchdog, if HDE ends) shows them again.
            Log.Error("Explorer's desktop icons were still being switched off; shown again at the next start if needed");
            return;
        }
        Config.ExplorerIconsOffForHde = false;
        SaveNow();
    }

    /// <summary>
    /// One look at the desktop while HDE draws it: which items are loose, where each goes, and the
    /// layer drawn again. Explorer's icons aren't moved.
    /// </summary>
    private void PollDrawn(IconSnapshot snap)
    {
        // Explorer restarted (it draws its icons again), or "Show desktop icons" was used.
        var hideAfter = _hideAfterDrawing;
        _hideAfterDrawing = false;
        // Not while they're still being switched off elsewhere: that isn't Explorer taking them back.
        if (!hideAfter && _hidingElsewhere is null && _icons.ExplorerDraws() == true && DesktopShell.AreIconsVisible())
        {
            if (ExplorerWontKeepThemOff()) return; // the gardens arrange Explorer's icons from now on
            HideExplorerIcons();
        }
        // Empty all at once: Explorer may be reloading the desktop. Believed at the next look.
        if (snap.Icons.Count == 0 && _iconsBefore > 0 && !_emptyOnce)
        {
            _emptyOnce = true;
            RequestPoll();
            return;
        }
        _emptyOnce = false;
        _iconsBefore = snap.Icons.Count;
        _hitTest = _hitTest.WithIcons(Array.Empty<RECT>());
        _lastSpacing = snap.Spacing;
        _layoutSoon.Clear();
        _pushSoon.Clear();
        _layoutAll = false;

        var grouped = new HashSet<string>(Config.Gardens.Where(g => g.Kind == GardenKind.Standard).SelectMany(g => g.AllItems), Names);
        var loose = snap.Icons.Where(i => !grouped.Contains(i.Name)).ToList();
        var names = loose.Select(i => i.Name).ToList();
        var changed = false;

        var anchors = new Dictionary<string, POINT>(Names);
        var fromExplorer = new Dictionary<string, POINT>(Names);
        if (!_drawnStarted)
        {
            // Taking over from Explorer: each item where it was (its cell, or the nearest free one).
            foreach (var i in loose.Where(i => !Config.LooseSpots.ContainsKey(i.Name) && !IconParking.IsParked(i.Position, snap.Spacing)))
            {
                anchors[i.Name] = new POINT(i.Position.X + snap.Origin.X + snap.Spacing.X / 2, i.Position.Y + snap.Origin.Y + snap.Spacing.Y / 2);
                fromExplorer[i.Name] = i.Position;
            }
            _drawnStarted = true;
        }
        else if (_lastDesktopDrop is { } drop && DateTime.UtcNow <= drop.Until && _looseBefore is { } before)
        {
            // New on the desktop right after a drop on it: where it was dropped.
            foreach (var name in names.Where(n => !before.Contains(n) && !Config.LooseSpots.ContainsKey(n)))
                anchors[name] = drop.At;
        }
        foreach (var name in names)
            if (_rescueAnchors.TryGetValue(name, out var at)) anchors[name] = at; // taken out of a garden, or moved

        var screens = _display.Monitors.Select(m => new LooseScreen(m.Device, m.Work, m.IsPrimary)).ToList();
        var keepClear = _views.Values.Where(v => v.Window.IsVisible).Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();
        var spots = LooseGrid.Arrange(names, Config.LooseSpots, anchors, screens, snap.Spacing, keepClear);

        // Places are kept for new items and moved ones. One that's only out of the way for now (a
        // garden is over its place, its screen is gone) goes back once the place is free again.
        foreach (var (name, spot) in spots)
        {
            if (Config.LooseSpots.ContainsKey(name) && !anchors.ContainsKey(name)) continue;
            // Taken over from Explorer and not moved since: it goes back to exactly where it was.
            if (fromExplorer.TryGetValue(name, out var was) && !_rescueAnchors.ContainsKey(name)) spot.Explorer = new[] { was.X, was.Y };
            Config.LooseSpots[name] = spot;
            _rescueAnchors.Remove(name);
            changed = true;
        }

        // Items that joined a garden, or left the desktop a while ago, lose their places.
        var present = new HashSet<string>(names, Names);
        foreach (var name in Config.LooseSpots.Keys.ToList())
        {
            if (present.Contains(name))
            {
                _looseGone.Remove(name);
                continue;
            }
            var gone = grouped.Contains(name) || (_looseGone.TryGetValue(name, out var since) && DateTime.UtcNow - since > LooseForgottenAfter);
            if (gone)
            {
                Config.LooseSpots.Remove(name);
                _looseGone.Remove(name);
                changed = true;
            }
            else
            {
                _looseGone.TryAdd(name, DateTime.UtcNow);
            }
        }
        _looseBefore = present;

        ShowLoose(spots, snap.Spacing);
        foreach (var v in _views.Values)
        {
            v.Window.SetEmptyHint(!v.Window.Model.Items.Any(snap.ByName.ContainsKey));
            v.Window.OnMembersChanged();
        }
        if (changed) RequestSave();
        if (hideAfter) HideExplorerIconsElsewhere();
    }

    private Dictionary<string, LooseSpot>? _looseShown;
    private POINT _looseCell;

    /// <summary>Draws the loose items in their cells (only the quick-hide exceptions while quick-hidden).</summary>
    private void ShowLoose(Dictionary<string, LooseSpot>? spots = null, POINT? cell = null)
    {
        if (spots is not null) _looseShown = spots;
        if (cell is { } c) _looseCell = c;
        if (!Config.DesktopDrawn || _looseShown is null || _looseCell.X <= 0)
        {
            _loose?.HideAll();
            return;
        }
        if (_hidingAllIcons)
        {
            _loose?.HideAll();
            return;
        }
        _loose ??= new LooseDesktop(this);
        var items = new List<LooseDesktop.Item>();
        foreach (var (name, spot) in _looseShown)
        {
            if (_hidingLoose && !IsQuickHideException(name)) continue;
            if (_display.Monitors.FirstOrDefault(m => string.Equals(m.Device, spot.Monitor, StringComparison.OrdinalIgnoreCase)) is not { } monitor) continue;
            var screen = new LooseScreen(monitor.Device, monitor.Work, monitor.IsPrimary);
            items.Add(new LooseDesktop.Item(name, monitor, LooseGrid.Cell(screen, _looseCell, spot.Col, spot.Row)));
        }
        _loose.Show(items, _icons.GetIconSize() ?? 48);
    }

    /// <summary>Loose items dragged somewhere on HDE's desktop: each goes to the free cell nearest the drop.</summary>
    internal void MoveLoose(IEnumerable<string> names, POINT at)
    {
        foreach (var name in names)
        {
            if (FindGardenContaining(name) is { } owner) RemoveName(owner, name); // dragged out of a garden onto the desktop
            _rescueAnchors[name] = at;
        }
        RequestPoll();
        RequestSave();
    }

    /// <summary>Files just put on the desktop by a drop on HDE's desktop: they appear where they were dropped.</summary>
    internal void ExpectDropped(POINT at) => _lastDesktopDrop = (at, DateTime.UtcNow.AddSeconds(5));

    /// <summary>HDE's desktop, while it shows its items (read by the key and mouse hooks' threads).</summary>
    internal LooseDesktop? LooseDesktopNow => Config.DesktopDrawn && !_hidingAllIcons ? _loose : null;

    /// <summary>A rectangle dragged on empty desktop (from the mouse hook): it selects HDE's desktop items it touches.</summary>
    internal void BoxSelect(POINT from, POINT to, bool add, bool done) => LooseDesktopNow?.Box(from, to, add, done);

    /// <summary>An item on HDE's desktop was clicked: magic look and keys go by that selection now.</summary>
    internal void OnLooseItemClicked() => _itemClickedIn = null;

    /// <summary>
    /// HDE stops drawing the desktop for now (it's closing, or Windows is signing out): Explorer's
    /// icons go where HDE showed them, and Explorer draws them again.
    /// </summary>
    private void GiveDesktopBack()
    {
        if (!Config.ExplorerIconsOffForHde) return;
        if (Config.DesktopDrawn)
        {
            using var snap = _icons.Snapshot();
            if (snap is not null) PlaceLooseIcons(_icons, snap, Config, _display, _parked);
        }
        ShowExplorerIcons();
    }

    // ---------------------------------------------------------------- pages' own wallpapers

    /// <summary>HDE's wallpaper on each screen (by device), under the gardens' backdrops.</summary>
    private readonly Dictionary<string, Backdrop> _wallpapers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The page's own wallpaper (full path), if HDE draws the desktop and the page has one.</summary>
    private string? PageWallpaperNow =>
        Config.DesktopDrawn && Config.CurrentPage >= 0 && Config.CurrentPage < Config.PageWallpapers.Count
            ? GardenPictures.FullPath(Config.PageWallpapers[Config.CurrentPage], _store.Folder) is { } full && File.Exists(full) ? full : null
            : null;

    /// <summary>
    /// Draws the current page's wallpaper over Windows' (or takes it away), and has blurred and Mica
    /// gardens show it too. Called when the page, the screens, the picture or the desktop mode change.
    /// </summary>
    private void UpdateWallpaper()
    {
        var picture = _shuttingDown ? null : PageWallpaperNow;
        var screens = picture is null ? new List<MonitorInfo>() : _display.Monitors.ToList();
        foreach (var gone in _wallpapers.Keys.Where(k => !screens.Any(m => string.Equals(m.Device, k, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _wallpapers[gone].Destroy();
            _wallpapers.Remove(gone);
        }
        foreach (var m in screens)
        {
            if (!_wallpapers.TryGetValue(m.Device, out var b)) _wallpapers[m.Device] = b = _backdrops.Create();
            b.Update(new BackdropState(m.Bounds, System.Drawing.Color.Black, 255, 0, Visible: true, Picture: picture, Fit: Config.WallpaperFit, Bottom: true));
        }
        if (WallpaperBlur.SetOverride(picture, Config.WallpaperFit)) OnWallpaperChanged();
        UpdatePictureUsage();
    }

    /// <summary>A page's own wallpaper on HDE's desktop (null: Windows' wallpaper). Throws if the file isn't a picture.</summary>
    public void SetPageWallpaper(int page, string? source)
    {
        if (page < 0 || page >= Config.Pages.Count) return;
        while (Config.PageWallpapers.Count < Config.Pages.Count) Config.PageWallpapers.Add(null);
        Config.PageWallpapers[page] = source is null ? null : GardenPictures.Import(source, _store.Folder);
        UpdateWallpaper();
        SaveNow();
    }

    public void SetWallpaperFit(PictureFit fit)
    {
        if (Config.WallpaperFit == fit) return;
        Config.WallpaperFit = fit;
        UpdateWallpaper();
        RequestSave();
    }

    /// <summary>Whether a window is part of HDE's desktop (the loose items' layer).</summary>
    internal bool IsLooseLayer(IntPtr hwnd) => _loose?.IsLayer(GetAncestor(hwnd, GA_ROOT)) == true;

    /// <summary>
    /// Puts Explorer's loose icons in the cells HDE's desktop shows them in (when HDE stops drawing
    /// the desktop, so it looks the same afterwards). Also used by the watchdog after a crash.
    /// </summary>
    internal static void PlaceLooseIcons(DesktopIcons icons, IconSnapshot snap, AppConfig config, DisplaySetup display, ISet<string>? parked = null)
    {
        if (config.LooseSpots.Count == 0 || snap.Spacing.X <= 0 || snap.Spacing.Y <= 0) return;
        var grouped = new HashSet<string>(config.Gardens.Where(g => g.Kind == GardenKind.Standard).SelectMany(g => g.AllItems), Names);
        var moves = new List<(IntPtr, POINT)>();
        foreach (var icon in snap.Icons)
        {
            if (grouped.Contains(icon.Name) || !config.LooseSpots.TryGetValue(icon.Name, out var spot)) continue;
            if (display.Monitors.FirstOrDefault(m => string.Equals(m.Device, spot.Monitor, StringComparison.OrdinalIgnoreCase)) is not { } monitor) continue;
            var cell = LooseGrid.Cell(new LooseScreen(monitor.Device, monitor.Work, monitor.IsPrimary), snap.Spacing, spot.Col, spot.Row);
            // Exactly where Explorer had it, if it hasn't been moved on HDE's desktop since.
            var at = spot.Explorer is [var x, var y] ? new POINT(x, y) : new POINT(cell.Left - snap.Origin.X, cell.Top - snap.Origin.Y);
            parked?.Remove(icon.Name);
            if (icon.Position.X == at.X && icon.Position.Y == at.Y) continue;
            moves.Add((icon.Pidl, at));
        }
        icons.Position(moves);
    }
}
