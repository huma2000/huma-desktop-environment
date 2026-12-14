using System.IO;
using Jardines.Models;
using Jardines.Native;
using Jardines.Views;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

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
    }

    private void ShowExplorerIcons()
    {
        if (!Config.ExplorerIconsOffForHde) return;
        _icons.ShowAfterHde();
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
        if (_icons.ExplorerDraws() == true && DesktopShell.AreIconsVisible()) HideExplorerIcons();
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

    /// <summary>An item on HDE's desktop was clicked: quick look and keys go by that selection now.</summary>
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
