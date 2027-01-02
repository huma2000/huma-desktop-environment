using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Gardens.Models;
using Gardens.Native;
using Gardens.Views;
using static Huma.Core.Native.NativeMethods;
using Drawing = System.Drawing;

namespace Gardens.Services;

/// <summary>
/// Owns the configuration, the garden windows and the arrangement of the real desktop icons.
///
/// A standard garden never hides anything. Its icons are ordinary desktop icons that Gardens
/// positions inside the garden's area (through Explorer's folder view). Membership follows the
/// icons: drag an icon into a garden and it joins, drag it out and it leaves. If Gardens stops
/// or crashes, every icon is still a normal, visible desktop icon.
/// </summary>
public sealed partial class GardenManager
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private const int BodyPaddingDip = 4;

    private sealed record GardenView(GardenWindow Window, Backdrop Backdrop);

    /// <summary>
    /// Grid of icon cells inside a garden body, in desktop-view coordinates. A scrolling garden's
    /// content is shifted up by <see cref="ScrollPx"/>; only rows fully inside the body are shown
    /// (real icons can't be clipped), the others are parked.
    /// </summary>
    private readonly record struct GardenGrid(RECT Body, int Cols, int CellW, int CellH, int OffsetX, bool Scrolls, int ScrollPx)
    {
        public bool Contains(POINT p) => p.X >= Body.Left && p.X < Body.Right && p.Y >= Body.Top && p.Y < Body.Bottom;

        /// <summary>Rows that fit in the body.</summary>
        public int RowsShown => Math.Max(1, Body.Height / CellH);

        /// <summary>Position of the i-th icon's cell.</summary>
        public POINT Slot(int i) => new(Body.Left + OffsetX + i % Cols * CellW, Body.Top + i / Cols * CellH - ScrollPx);

        /// <summary>Whether the i-th icon is shown (its whole cell is inside the body).</summary>
        public bool IsShown(int i)
        {
            if (!Scrolls) return true;
            var top = i / Cols * CellH - ScrollPx; // relative to the top of the body
            // A garden shorter than one row still shows the row at its top.
            if (Body.Height < CellH) return Math.Abs(top) < CellH / 2;
            return top >= -1 && top + CellH <= Body.Height + 1;
        }

        /// <summary>Index in the garden's icon order for a drop at this point.</summary>
        public int IndexAt(POINT center, int count)
        {
            var col = Math.Clamp((center.X - Body.Left - OffsetX) / CellW, 0, Cols - 1);
            var row = Math.Max(0, (center.Y - Body.Top + ScrollPx) / CellH);
            return Math.Clamp(row * Cols + col, 0, count);
        }
    }

    private readonly ConfigStore _store;
    private readonly Dictionary<Guid, GardenView> _views = new();
    private readonly DesktopIcons _icons = new();
    private readonly BackdropHost _backdrops = new();
    /// <summary>Where Gardens last put each grouped icon.</summary>
    private readonly Dictionary<string, POINT> _expected = new(Names);
    /// <summary>Where every icon was at the previous poll (to spot icons the user just moved).</summary>
    private Dictionary<string, POINT> _lastSeen = new(Names);
    private readonly HashSet<Guid> _layoutSoon = new();
    /// <summary>A poll is running (COM calls into Explorer pump messages, so timers can try to start another).</summary>
    private bool _polling;
    /// <summary>Icon cell size at the previous poll: when Explorer changes it, every garden is laid out again.</summary>
    private POINT _lastSpacing;
    /// <summary>Monitors are changing: icons move by themselves until the new layout is applied.</summary>
    private bool _displayChanging;
    /// <summary>
    /// Until when icon moves count as the user's own (a mouse button was released over the desktop).
    /// Other moves are Explorer's (Sort by, icon size, monitors) and never change garden membership.
    /// </summary>
    private DateTime _userMovesUntil;
    /// <summary>
    /// Members just renamed to a temporary name (Office and many editors save by renaming the file
    /// away and a new file to the old name): their real name, so the garden keeps the file.
    /// </summary>
    private readonly Dictionary<string, (string TempName, GardenModel Garden, GardenTab Tab, DateTime When)> _renamedAway = new(Names);
    private bool _blurInUse;
    /// <summary>Grouped icons Gardens keeps parked off screen right now.</summary>
    private readonly HashSet<string> _parked = new(Names);
    /// <summary>Where to bring back icons of a garden that was just deleted (screen px).</summary>
    private readonly Dictionary<string, POINT> _rescueAnchors = new(Names);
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
        Config = Prepare(config);
        _store = store;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _displayTimer.Tick += (_, _) => { _displayTimer.Stop(); ApplyDisplayLayout(); };
        _pollTimer.Tick += (_, _) => Poll();
        _pollSoonTimer.Tick += (_, _) => { _pollSoonTimer.Stop(); Poll(); };
        _followUpTimer.Tick += (_, _) => { _followUpTimer.Stop(); Poll(); };
        _changes = new DesktopChangeMonitor(RequestPoll);
        _liveTimer.Tick += (_, _) => { _liveTimer.Stop(); LiveLayout(); };
        _scrollTimer.Tick += (_, _) => AnimateScrolls();
        Theme.Changed += OnThemeChanged;
        Looks = new LooksController(this);
        _desktopUse = new DesktopUseWatcher(OnDesktopUseChanged);
    }

    public AppConfig Config { get; private set; }

    /// <summary>Brings a loaded config up to date: tabs, pages, and rules from older versions.</summary>
    internal static AppConfig Prepare(AppConfig config)
    {
        config.Version = Math.Max(config.Version, 8);
        config.Normalize();
        foreach (var g in config.Gardens)
        {
            config.Rules.AddRange(RuleEngine.FromLegacy(g));
            g.AutoCollect = null;
        }
        return config;
    }

    /// <summary>Raised when the desktop page changes (for the page indicator).</summary>
    public event Action? PageChanged;

    /// <summary>Raised when the settings were changed and are to be saved: from anywhere (menus, dragging, the settings page).</summary>
    public event Action? ConfigChanged;

    /// <summary>Raised when peeking starts or stops.</summary>
    public event Action<bool>? PeekChanged;

    /// <summary>Gardens are shown above all windows right now (see <see cref="SetPeek"/>).</summary>
    public bool IsPeeking { get; private set; }

    /// <summary>Whether a garden is on screen right now: on the current page, not quick-hidden, and its days, hours and virtual desktops allow it.</summary>
    private bool IsShownNow(GardenModel f) => !GardensHidden && OnScreenNow(f);
    public ConfigStore Store => _store;
    public bool GardensHidden { get; private set; }

    /// <summary>Quick-hide has every desktop icon switched off (not just the gardens and their icons).</summary>
    private bool _hidingAllIcons;
    public bool HidesAllIcons => _hidingAllIcons;
    /// <summary>Quick-hide with exceptions: the loose icons that aren't exceptions are parked (and come back to their spots).</summary>
    private bool _hidingLoose;

    /// <summary>Switches quick-hide with the desktop's use, if the settings ask for it.</summary>
    private readonly DesktopUseWatcher _desktopUse;

    /// <summary>Explorer's "Auto arrange icons" is on, which stops Gardens from placing icons.</summary>
    public bool ArrangeBlocked { get; private set; }

    /// <param name="createDefaultGarden">
    /// With no gardens, start with one empty garden. Off on the very first run: the setup wizard
    /// creates the gardens (or that one garden, if it's skipped).
    /// </param>
    public void Start(bool createDefaultGarden = true)
    {
        RestoreHiddenFiles();

        // If quick-hide had the icons switched off when Gardens last stopped, switch them back on.
        if (Config.IconsHiddenByGardens)
        {
            DesktopShell.SetIconsVisible(true);
            Config.IconsHiddenByGardens = false;
        }

        // At once only if the watchdog must know: it would start Gardens again.
        var saveNow = Config.RestartAfterSessionEnd;
        Config.RestartAfterSessionEnd = false;
        PruneMissingMembers();

        // HDE draws the desktop: Explorer's icons go off at the first look, right before HDE draws its own
        // (until then Explorer's stay, rather than an empty desktop). Or Explorer's icons are back on, if
        // HDE drew it before (and stopped without saying).
        GardenModel.DesktopDrawnByHde = Config.DesktopDrawn;
        if (!Config.DesktopDrawn) ShowExplorerIcons();

        _display = DisplaySetup.Current();
        if (Config.Gardens.Count == 0 && createDefaultGarden)
            AddGardenModel(Loc.Get("NewGarden"), GardenKind.Standard, null, _display.Primary, slot: 0);
        foreach (var f in Config.Gardens) OpenView(f);
        if (saveNow) SaveNow();
        else RequestSave();

        CheckArrangeFlags(askToFix: !HumaPaths.FirstStart); // the very first start: HDE's welcome asks, on the gardens' page
        _changes.EnsureAttached(DesktopShell.FindListView());
        _pollTimer.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        FirstLook();
        ApplyAutoHide();
        StartWhenWatching();
        StartNewItems();
        PublishPages();
        UpdateWallpaper();
        _pictureInUse = Config.Gardens.Any(g => g.Picture is not null) || Config.PageWallpapers.Any(p => p is not null);
        var usedPictures = GardenPictures.UsedBy(Config).ToList();
        var started = DateTime.UtcNow;
        Task.Run(() =>
        {
            try { GardenPictures.CleanUp(_store, usedPictures, started); }
            catch (Exception ex) { Log.Error("Removing unused garden pictures failed", ex); }
        });
    }

    /// <summary>v0.1–v0.2 hid grouped files with the Hidden attribute. Give every one of them back.</summary>
    private void RestoreHiddenFiles()
    {
        if (Config.HiddenByGardens is not { Count: > 0 } hidden)
        {
            Config.HiddenByGardens = null;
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
        Config.HiddenByGardens = failed.Count > 0 ? failed : null; // retried next start
        SaveNow();
    }

    private void CheckArrangeFlags(bool askToFix)
    {
        if (_icons.GetArrangeFlags() is not { } flags) return;
        ArrangeBlocked = flags.AutoArrange;
        if (!askToFix || !(flags.AutoArrange || flags.SnapToGrid)) return;

        var answer = MessageBox.Show(Loc.Get("ArrangePrompt"), Loc.Get("GardensName"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) FixArrangeFlags();
    }

    /// <summary>Windows' own icons on the desktop now (This PC, the Recycle Bin…), by name ("::{…}").</summary>
    public IReadOnlyList<string> WindowsIcons()
    {
        using var snap = _icons.Snapshot();
        return snap is null ? [] : snap.Icons.Select(i => i.Name).Where(n => DesktopSetup.IsWindowsIcon(n, DesktopPaths.UserDesktop, DesktopPaths.PublicDesktop)).ToList();
    }

    /// <summary>Windows' desktop arranges its icons itself (Auto arrange, or Align to grid), which the gardens can't live with.</summary>
    public bool ExplorerArranges => _icons.GetArrangeFlags() is { } flags && (flags.AutoArrange || flags.SnapToGrid);

    /// <summary>Switches the UI language ("en", "es" or "auto").</summary>
    public void SetLanguage(string code)
    {
        Config.Language = code;
        Loc.SetLanguage(code);
        foreach (var v in _views.Values) v.Window.RefreshTexts();
        PeekTaskbarButton.Apply(this); // its name on the taskbar
        ShellMenuEntries.Apply(Config.ShellMenuEntries); // the menu entries' text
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

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Explorer starts moving icons right away; until the new layout is applied, none of that is the user's.
        _displayTimer.Dispatcher.InvokeAsync(() => _displayChanging = true);
        ScheduleDisplayLayout();
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Taskbar moves/resizes and scaling changes arrive as Desktop/Window preference changes.
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Window) ScheduleDisplayLayout();
        // So does a new wallpaper: blurred gardens repaint.
        if (e.Category == UserPreferenceCategory.Desktop) _displayTimer.Dispatcher.InvokeAsync(OnWallpaperChanged);
    }

    private void OnWallpaperChanged()
    {
        WallpaperBlur.Invalidate();
        foreach (var v in _views.Values)
        {
            UpdateBackdrop(v);
            v.Window.OnWallpaperChanged();
        }
        Looks.OnWallpaperChanged();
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
        _displayChanging = false;
        _display = DisplaySetup.Current();
        WallpaperBlur.Invalidate(); // monitors moved or resized: the wallpaper is laid out differently
        foreach (var v in _views.Values) PlaceWindow(v.Window);
        UpdateWallpaper();
        _layoutAll = true; // icon coordinates shift with the monitors
        RequestPoll();
        RequestSave();
    }

    /// <summary>
    /// Moves every garden (on every page) and every loose icon from one screen to another, or swaps
    /// two screens' contents. Things keep their relative spot; icons go to the nearest free cell
    /// there, clear of gardens. Screens are numbered as in <see cref="DisplaySetup.Monitors"/>.
    /// </summary>
    public void MoveScreen(int fromIndex, int toIndex, bool swap)
    {
        if (_shuttingDown) return;
        _display = DisplaySetup.Current();
        var monitors = _display.Monitors;
        if (fromIndex == toIndex || fromIndex < 0 || toIndex < 0 || fromIndex >= monitors.Count || toIndex >= monitors.Count) return;
        var (from, to) = (monitors[fromIndex], monitors[toIndex]);
        if (GardensHidden) SetGardensHidden(false);

        // Loose icons are planned from where they are now, before the gardens move.
        using var snap = _icons.Snapshot();
        var loose = new List<(DesktopIcon Icon, POINT Anchor, IReadOnlyList<MonitorInfo> Onto)>();
        if (snap is not null)
        {
            foreach (var icon in snap.Icons)
            {
                if (FindGardenContaining(icon.Name) is not null || IconParking.IsParked(icon.Position, snap.Spacing)) continue;
                var cell = IconParking.Cell(snap, icon.Position);
                var on = _display.FromRect(cell);
                if (ScreenSwap.Target(on.Device, from.Device, to.Device, swap) is not { } target) continue;
                var dest = _display.ByDevice(target)!;
                var spot = ScreenSwap.MapPoint(new POINT(cell.Left, cell.Top), on.Work, dest.Work);
                loose.Add((icon, ScreenSwap.SnapToGrid(spot, dest.Work, snap.Spacing), new[] { dest }));
            }
        }

        foreach (var f in Config.Gardens)
        {
            var p = PlacementFor(f);
            if (ScreenSwap.Target(p.Monitor, from.Device, to.Device, swap) is { } target)
                f.Placements[_display.Key] = ScreenSwap.Move(p, target, _display);
            f.LastLayout = _display.Key;
        }
        foreach (var v in _views.Values) PlaceWindow(v.Window);

        if (snap is not null && loose.Count > 0)
        {
            var gardens = _views.Values.Where(v => v.Window.IsVisible).Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();
            _icons.Position(IconParking.PlanMoves(snap, loose, gardens));
        }
        _layoutAll = true; // the gardens' icons follow their gardens
        PublishGardenRects();
        RequestPoll();
        SaveNow();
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
        w.UpdateDocked();
    }

    /// <summary>The monitors now, for choosing where a garden goes (Settings → Gardens → Position and size).</summary>
    public DisplaySetup CurrentDisplays()
    {
        _display = DisplaySetup.Current();
        return _display;
    }

    /// <summary>Where a garden is in this display setup, in pixels on its monitor (Settings → Gardens).</summary>
    public PlacementMath.Exact ExactPlacement(GardenModel f) => PlacementMath.ToExact(PlacementFor(f), CurrentDisplays());

    /// <summary>
    /// Puts a garden exactly there (typed in the settings), kept for this display setup as a drag
    /// would be. Returns where it ended up (kept on screen and at least the smallest garden size).
    /// </summary>
    public PlacementMath.Exact SetExactPlacement(GardenModel f, PlacementMath.Exact place)
    {
        var display = CurrentDisplays();
        var p = PlacementMath.FromExact(place, display, GardenWindow.MinGardenWidthDip, GardenWindow.MinGardenHeightDip);
        f.Placements[display.Key] = p;
        f.LastLayout = display.Key;
        if (_views.TryGetValue(f.Id, out var v))
        {
            PlaceWindow(v.Window);
            UpdateBackdrop(v);
        }
        PublishGardenRects();
        _pushSoon.Add(f.Id);
        LayoutSoon(f.Id);
        RequestSave();
        return PlacementMath.ToExact(p, display);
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

    /// <summary>New gardens are as round as the theme says.</summary>
    private static int ThemeGardenCorners => (int)Math.Round(Theme.Corners.Garden);

    private GardenModel AddGardenModel(string title, GardenKind kind, string? portalPath, MonitorInfo monitor, int slot)
    {
        var f = new GardenModel { Title = title, Kind = kind, PortalPath = portalPath, Page = Config.CurrentPage, CornerRadius = ThemeGardenCorners };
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
        if (kind == GardenKind.Widgets)
        {
            f.IconSize = 64; // the widgets' size: medium
            f.Widgets = new() { new Huma.Core.Widgets.WidgetSettings { Kind = Huma.Core.Widgets.WidgetKind.Clock } };
        }
        OpenView(f);
        _pushSoon.Add(f.Id);
        RequestSave();
        return f;
    }

    /// <summary>Whether a desktop item already belongs to a garden.</summary>
    public bool IsGrouped(string path) => FindGardenContaining(path) is not null;

    /// <summary>The standard gardens (the ones holding desktop icons; portals show folders).</summary>
    public int StandardGardenCount => Config.Gardens.Count(f => f.Kind == GardenKind.Standard);

    /// <summary>
    /// Creates the gardens chosen in the setup wizard, side by side on the main monitor, puts their
    /// items in them and (optionally) adds the rules that keep sorting new items the same way. With
    /// <paramref name="newItems"/>, a "New on the desktop" garden of that title goes after them, in the
    /// same layout. None goes over another, or over a garden already there.
    /// <paramref name="startOver"/>: the setup is done again from scratch. A layout snapshot is saved
    /// first (Settings → General → Layout snapshots brings it all back), then every standard garden
    /// and its rules are removed; portals stay.
    /// </summary>
    public List<GardenModel> CreateSetupGardens(IReadOnlyList<SetupGarden> plan, bool addRules, bool startOver = false, string? newItems = null)
    {
        if (startOver && StandardGardenCount > 0)
        {
            try { SaveSnapshot(); }
            catch (Exception ex)
            {
                // Without a way back, don't remove anything: just add the new gardens.
                Log.Error("Saving a snapshot before starting the setup over failed", ex);
                startOver = false;
            }
            if (startOver)
                foreach (var f in Config.Gardens.Where(g => g.Kind == GardenKind.Standard).ToList())
                    DeleteGarden(f);
        }
        if (GardensHidden) SetGardensHidden(false);
        _display = DisplaySetup.Current();
        var monitor = _display.Primary;
        var waW = monitor.Work.Width / monitor.Scale;
        var waH = monitor.Work.Height / monitor.Scale;
        var taken = Config.Gardens.Where(g => g.Page == Config.CurrentPage && _views.ContainsKey(g.Id)).Select(g => _views[g.Id].Window.GardenRectPx).OfType<RECT>()
            .Where(r => _display.FromRect(r).Device == monitor.Device)
            .Select(r => new Rect((r.Left - monitor.Work.Left) / monitor.Scale, (r.Top - monitor.Work.Top) / monitor.Scale, (r.Right - r.Left) / monitor.Scale, (r.Bottom - r.Top) / monitor.Scale))
            .ToList();
        var slots = DesktopSetup.Layout(plan.Count + (newItems is null ? 0 : 1), waW, waH, taken);

        var created = new List<GardenModel>();
        for (var i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            var kind = i < plan.Count ? plan[i] : null; // the last one, if asked for: for new items
            var f = new GardenModel
            {
                Title = kind?.Title ?? newItems!,
                Page = Config.CurrentPage,
                Overflow = s.Scroll ? GardenOverflow.Scroll : GardenOverflow.Grow,
                CornerRadius = ThemeGardenCorners,
            };
            if (kind is not null) f.Color = kind.Category.Color;
            f.Placements[_display.Key] = new GardenPlacement
            {
                Monitor = monitor.Device,
                X = s.X,
                Y = s.Y,
                RelX = waW > 0 ? s.X / waW : 0,
                RelY = waH > 0 ? s.Y / waH : 0,
                Width = s.Width,
                Height = s.Height,
            };
            f.LastLayout = _display.Key;
            Config.Gardens.Add(f);
            if (addRules && kind is { Category.Windows: false }) Config.Rules.Add(kind.Category.RuleFor(f.Id));
            OpenView(f);
            if (kind is not null) AddItems(f, kind.Items.Where(p => !IsGrouped(p)));
            else SetNewItemsGarden(f, 7);
            _pushSoon.Add(f.Id);
            created.Add(f);
        }
        _layoutAll = true;
        RequestPoll();
        SaveNow();
        return created;
    }

    /// <summary>Deletes a garden. Its icons stay on the desktop exactly where they are.</summary>
    public void DeleteGarden(GardenModel f)
    {
        var anchor = AnchorOf(f);
        foreach (var name in f.AllItems)
        {
            _expected.Remove(name);
            // Parked icons become loose; the next poll brings them back where the garden was.
            if (_parked.Remove(name) && anchor is { } a) _rescueAnchors[name] = a;
        }
        Config.Gardens.Remove(f);
        Config.Rules.RemoveAll(r => r.Garden == f.Id);
        if (_views.Remove(f.Id, out var v))
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        RequestPoll(); // bring its parked icons back now
        UpdatePictureUsage();
        RequestSave();
    }

    private static IntPtr _ownChecked;
    private static bool _canOwn;

    /// <summary>
    /// Whether HDE may make windows owned by the desktop window: not when Explorer runs as
    /// administrator and HDE doesn't (Windows Sandbox does that), where making the garden would fail
    /// with "access denied". Tried once per desktop window with a small window of its own.
    /// </summary>
    private static bool CanOwn(IntPtr progman)
    {
        if (progman == _ownChecked) return _canOwn;
        var probe = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, progman, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        _canOwn = probe != IntPtr.Zero;
        if (_canOwn) DestroyWindow(probe);
        else Log.Error($"Gardens can't be owned by the desktop window ({System.Runtime.InteropServices.Marshal.GetLastWin32Error()}): shown without it");
        _ownChecked = progman;
        return _canOwn;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string cls, string? name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);

    private void OpenView(GardenModel f)
    {
        var w = new GardenWindow(f, this);
        // Owned by the desktop window: sits above the icons, below normal apps, survives Win+D.
        var progman = DesktopShell.Progman;
        if (progman != IntPtr.Zero && CanOwn(progman)) new WindowInteropHelper(w).Owner = progman;

        var view = new GardenView(w, _backdrops.Create());
        w.Closed += (_, _) => OnWindowClosed(f, view);
        _views[f.Id] = view;

        // Made where it goes, if every monitor has the same DPI (else Windows may rescale it on the way).
        var p = PlacementFor(f);
        var scale = _display.Primary.Scale;
        if (_display.Monitors.All(m => m.Scale == scale)) w.StartAt(PlacementMath.ToPixels(p, w.HeightDipFor(p.Height), _display), scale);
        PlaceWindow(w);   // position before it becomes visible
        w.Show();
        PlaceWindow(w);   // Show() can nudge WPF's idea of the size; re-assert it
        if (!IsShownNow(f)) w.Hide();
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
        if (!TryGetView(w, out var v)) return;
        UpdateBackdrop(v);
        UpdateBlurUsage();
        PublishGardenRects(); // the title's height decides where a scrolling body starts
        Looks.Refresh(); // a faded or hidden icon name is covered with the garden's own colors
    }

    /// <summary>Visible rectangles of the other gardens, for snapping a garden being moved or resized.</summary>
    public IReadOnlyList<RECT> SnapTargets(GardenWindow except) =>
        _views.Values.Where(v => v.Window != except && v.Window.IsVisible)
            .Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();

    public void OnInteractionStarted(GardenWindow w)
    {
        _interacting = w;
        Looks.Refresh(); // icons move with the garden: the veil over them comes back once they've settled
    }

    /// <summary>A garden is being moved or resized right now.</summary>
    public bool IsInteracting => _interacting is not null;

    /// <summary>Every garden window.</summary>
    internal IEnumerable<GardenWindow> Windows => _views.Values.Select(v => v.Window);

    /// <summary>Icon tint, fade and privacy.</summary>
    public LooksController Looks { get; }

    /// <summary>A fade, privacy or tint setting changed (menu or settings window).</summary>
    public void OnLooksChanged()
    {
        foreach (var v in _views.Values) v.Window.ApplyLooks();
        Looks.Refresh();
        RequestSave();
    }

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

    /// <summary>Loose icons under this garden get moved out of its way at the next look.</summary>
    public void PushAsideSoon(GardenModel f) => _pushSoon.Add(f.Id);

    public void RequestLayout(GardenModel f)
    {
        _layoutSoon.Add(f.Id);
        Poll();
    }

    private void UpdateBackdrop(GardenView v)
    {
        var w = v.Window;
        var f = w.Model;
        v.Backdrop.Update(new BackdropState(
            w.BackdropRectPx ?? default,
            Theme.GardenColorGdi(f.Color),
            (byte)Math.Round(Math.Clamp(f.Opacity, 0, 1) * 255),
            (int)Math.Round(f.CornerRadius * w.Scale),
            // Gardens that draw their items paint their own background.
            Visible: !f.DrawsItems && !GardensHidden && w.IsVisible,
            Blur: f.Blur,
            Mica: f.Mica,
            Fade: w.FadedWhole ? 0.35 : 1,
            Picture: f.DrawsItems ? null : PicturePath(f),
            Fit: f.PictureFit,
            Labels: LabelCells(w)));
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
        _itemClickedIn = null; // the desktop's own selection is what a magic look shows now
        GardenItemSelected = false;
        MagicLookArmed = false;
        _userMovesUntil = DateTime.UtcNow.AddSeconds(3);
        if (Config.DesktopDrawn)
        {
            _loose?.ClearSelection(); // a click on the desktop itself
            if (GetCursorPos(out var at)) ExpectDropped(at); // files dropped there appear there
        }
        RequestPoll();
        _followUpTimer.Stop();
        _followUpTimer.Start();
    }

    private void LayoutSoon(Guid id)
    {
        _layoutSoon.Add(id);
        RequestPoll();
    }

    /// <summary>The first look at the desktop is being read, off the UI thread.</summary>
    private bool _firstLookPending;
    /// <summary>A look was asked for meanwhile: another one follows the first.</summary>
    private bool _lookAskedMeanwhile;

    /// <summary>
    /// The first look at the desktop, read on a thread of its own: reaching Explorer can take seconds
    /// (more while it reloads its desktop), and HDE's other modules start meanwhile. The items are
    /// drawn (or arranged) once it's back.
    /// </summary>
    private void FirstLook()
    {
        _firstLookPending = true;
        var ui = Dispatcher.CurrentDispatcher;
        DesktopIcons.SnapshotElsewhere().ContinueWith(t => ui.InvokeAsync(() =>
        {
            _firstLookPending = false;
            var snap = t.IsCompletedSuccessfully ? t.Result : null;
            if (_shuttingDown)
            {
                snap?.Dispose();
                return;
            }
            var again = _lookAskedMeanwhile;
            _lookAskedMeanwhile = false;
            _hideAfterDrawing = Config.DesktopDrawn; // drawn first, Explorer's icons off after: no wait, no gap
            if (snap is null) Poll(); // not reachable from there: the usual way
            else PollNow(snap);
            if (again) RequestPoll(); // something changed after it was read
        }), TaskScheduler.Default);
    }

    private void Poll()
    {
        if (_firstLookPending)
        {
            _lookAskedMeanwhile = true;
            return;
        }
        PollNow(null);
    }

    /// <summary>A look at the desktop: <paramref name="ready"/> if one was read already (it's then this poll's to keep or free).</summary>
    private void PollNow(IconSnapshot? ready)
    {
        // While a scroll glides, icons are on the move on purpose: reading them now would mistake
        // that for the user dragging them. The animation polls once it's done.
        // Quick-hide that leaves loose icons visible still needs looks: it parks the gardens' icons.
        if (_shuttingDown || _sessionEnding || _hidingAllIcons || _interacting is not null || _scrollAnims.Count > 0)
        {
            ready?.Dispose();
            if (ready is not null && !_shuttingDown) RequestPoll(); // the first look: taken again once it can be
            return;
        }
        if (_polling)
        {
            // Re-entered from inside a poll (a COM call into Explorer pumps messages and a timer fired).
            // Running now would free the snapshot the outer poll is still using: try again afterwards.
            ready?.Dispose();
            RequestPoll();
            return;
        }
        _polling = true;
        try { PollOnce(ready); }
        finally { _polling = false; }
    }

    private void PollOnce(IconSnapshot? ready)
    {
        _pollSoonTimer.Stop();

        var snap = ready ?? _icons.Snapshot();
        if (snap is null) return;
        _changes.EnsureAttached(snap.ListView); // re-subscribes after an Explorer restart
        // With desktop events coming in, the timer is only a safety net: a slow one.
        var every = _changes.IsAttached ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(4);
        if (_pollTimer.Interval != every) _pollTimer.Interval = every;
        _snapshot?.Dispose();
        _snapshot = snap;
        if (Config.DesktopDrawn)
        {
            PollDrawn(snap);
            return;
        }
        _hitTest = _hitTest.WithIcons(snap.Icons.Select(i => IconParking.Cell(snap, i.Position)).ToArray());

        // Explorer rearranged everything itself (icon size changed: View menu or Ctrl+wheel). Put every
        // garden back rather than read the moves as the user's.
        // Explorer also moves the loose icons to the new grid, often into gardens: move those out of the way.
        if (_lastSpacing.X != 0 && (snap.Spacing.X != _lastSpacing.X || snap.Spacing.Y != _lastSpacing.Y))
        {
            _layoutAll = true;
            foreach (var v in _views.Values) _pushSoon.Add(v.Window.Model.Id);
        }
        _lastSpacing = snap.Spacing;

        // With "Auto arrange" on, Explorer moves icons back as soon as we place them; don't fight it.
        // It also packs every icon into columns, so lay everything out again once it's off.
        ArrangeBlocked = _icons.GetArrangeFlags()?.AutoArrange == true;
        if (ArrangeBlocked || _displayChanging)
        {
            _layoutAll = true;
            return;
        }

        // Expanded standard gardens have a grid of icon cells. Rolled-up ones, and ones that draw
        // their icons themselves, park all their real icons.
        var grids = new Dictionary<GardenModel, GardenGrid>();
        var rolledUp = new HashSet<GardenModel>();
        foreach (var v in _views.Values)
        {
            var w = v.Window;
            if (w.Model.Kind != GardenKind.Standard) continue;
            if (!w.IsVisible)
            {
                if (!OnScreenNow(w.Model) || GardensHidden) rolledUp.Add(w.Model); // on another page, put away for now, or quick-hidden: park its icons
                continue;
            }
            if (w.IsCollapsedView || w.Model.EffectiveIconStyle == GardenIconStyle.Drawn) rolledUp.Add(w.Model);
            else if (TryGetGrid(w, snap, out var g)) grids[w.Model] = g;
        }
        var shown = grids.Keys.Concat(rolledUp).ToList();

        var dirty = new HashSet<GardenModel>();
        if (_layoutAll)
        {
            dirty.UnionWith(shown);
            _layoutAll = false;
        }
        else
        {
            foreach (var icon in snap.Icons) Reconcile(icon, snap, grids, dirty);
        }
        foreach (var f in shown.Where(f => _layoutSoon.Contains(f.Id))) dirty.Add(f);
        _layoutSoon.Clear();

        var moved = false;
        foreach (var f in dirty)
        {
            if (grids.TryGetValue(f, out var g)) moved |= Layout(f, g, snap, force: false);
            else if (rolledUp.Contains(f)) moved |= Layout(f, null, snap, force: false);
        }
        // Orphans first: it leaves quick-hidden icons alone only while their spots are still recorded,
        // and returning them clears the spots (this snapshot would still show them parked).
        moved |= RescueOrphans(snap);
        if (_hidingLoose) moved |= HideLooseIcons(snap);
        else moved |= ReturnHiddenLoose(snap);

        if (_pushSoon.Count > 0)
        {
            if (Config.PushIconsAside) moved |= PushLooseIcons(snap);
            _pushSoon.Clear();
        }
        // Check that the moves landed (and retry the ones that didn't) without waiting for the safety-net poll.
        if (moved && !_followUpTimer.IsEnabled) _followUpTimer.Start();

        // The crash-recovery flag follows what's really off screen, not what was asked for: a move
        // that didn't land still leaves the icon at the parking spot.
        var anyParked = _parked.Count > 0 || snap.Icons.Any(i => IconParking.IsParked(i.Position, snap.Spacing));
        if (!anyParked && Config.IconsParkedByGardens)
        {
            Config.IconsParkedByGardens = false;
            RequestSave();
        }

        _lastSeen = new Dictionary<string, POINT>(Names);
        foreach (var i in snap.Icons) _lastSeen[i.Name] = i.Position;
        foreach (var v in _views.Values)
        {
            v.Window.SetEmptyHint(!v.Window.Model.Items.Any(snap.ByName.ContainsKey));
            v.Window.OnMembersChanged(); // drawn gardens redraw if their members changed
        }
        Looks.OnIcons(snap, _icons.GetIconSize());
        RefreshLabelBackdrops();
        if (dirty.Count > 0) RequestSave();
    }

    /// <summary>Updates garden membership for one icon based on where it is now.</summary>
    private void Reconcile(DesktopIcon icon, IconSnapshot snap, Dictionary<GardenModel, GardenGrid> grids, HashSet<GardenModel> dirty)
    {
        var center = new POINT(icon.Position.X + snap.Spacing.X / 2, icon.Position.Y + snap.Spacing.Y / 2);
        var target = grids.FirstOrDefault(kv => kv.Value.Contains(center)).Key;
        var member = FindGardenContaining(icon.Name);

        // Only moves that follow a mouse release on the desktop are the user's. Explorer moves icons by
        // itself too (Sort by, icon size, monitors), and those must never change what's in a garden.
        var userMove = DateTime.UtcNow <= _userMovesUntil;

        if (member is null)
        {
            // Only icons the user just dropped here (or brand-new ones) join a garden; icons a garden
            // happens to be moved over stay loose.
            var justMoved = !_lastSeen.TryGetValue(icon.Name, out var before) || !SamePlace(before, icon.Position, 2);
            if (target is not null && justMoved && userMove) Insert(target, icon.Name, grids[target], center, snap, dirty);
            return;
        }

        if (_parked.Contains(icon.Name))
        {
            // Nobody drags an icon they can't see: if a parked icon is back in view, Explorer moved
            // it (e.g. after a display change). Park it again; it stays in its garden.
            if (!IconParking.IsParked(icon.Position, snap.Spacing)) dirty.Add(member);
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

        // Moved, but not by the user: put it back where it belongs.
        if (!userMove)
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

    /// <summary>
    /// Takes an icon out of a garden. If it was parked, it's now a loose icon at the parking spot,
    /// and the next poll brings it back into view (see <see cref="RescueOrphans"/>).
    /// </summary>
    private void RemoveName(GardenModel f, string name)
    {
        foreach (var tab in f.Tabs) tab.Items.RemoveAll(n => Names.Equals(n, name));
        _parked.Remove(name);
    }

    private static bool SamePlace(POINT a, POINT b, int tolX, int? tolY = null) =>
        Math.Abs(a.X - b.X) <= tolX && Math.Abs(a.Y - b.Y) <= (tolY ?? tolX);

    private bool TryGetGrid(GardenWindow w, IconSnapshot snap, out GardenGrid grid)
    {
        grid = default;
        var sp = snap.Spacing;
        if (!w.IsVisible || w.GardenRectPx is not { } r || sp.X <= 0 || sp.Y <= 0) return false;

        var f = w.Model;
        var scroll = f.EffectiveOverflow == GardenOverflow.Scroll;
        var pad = (int)Math.Round(BodyPaddingDip * w.Scale);
        var body = new RECT
        {
            Left = r.Left + pad - snap.Origin.X,
            Top = r.Top + w.TitlePx + pad - snap.Origin.Y,
            Right = r.Right - pad - snap.Origin.X - (scroll ? (int)Math.Round(GardenWindow.ScrollBarDip * w.Scale) : 0),
            Bottom = r.Bottom - pad - snap.Origin.Y,
        };
        if (body.Width <= 0) return false;

        var cols = Math.Max(1, body.Width / sp.X);
        var scrollPx = 0;
        if (scroll)
        {
            var rowsShown = Math.Max(1, body.Height / sp.Y);
            var rowsTotal = (f.Items.Count(snap.ByName.ContainsKey) + cols - 1) / cols;
            f.ScrollRow = Math.Clamp(f.ScrollRow, 0, Math.Max(0, rowsTotal - rowsShown));
            // While a scroll animates, the content sits between rows.
            var rows = _scrollAnims.TryGetValue(f.Id, out var anim) ? anim.Current : f.ScrollRow;
            scrollPx = (int)Math.Round(rows * sp.Y);
        }
        grid = new GardenGrid(body, cols, sp.X, sp.Y, Math.Max(0, (body.Width - cols * sp.X) / 2), scroll, scrollPx);
        return true;
    }

    /// <summary>
    /// Puts a garden's icons on its grid, in order. Icons it can't show right now (rolled up, or
    /// scrolled out of view) are parked off screen. A garden that grows gets taller if they don't fit.
    /// </summary>
    /// <param name="grid">Null for a rolled-up garden: every icon is parked.</param>
    /// <param name="force">Move every shown icon, even if it seems to be in place (live dragging).</param>
    /// <param name="fromExpected">
    /// Compare with where Gardens last put each icon rather than with the snapshot (scroll
    /// animation frames reuse one snapshot while icons keep moving).
    /// </param>
    /// <returns>true if any icon had to be moved.</returns>
    private bool Layout(GardenModel f, GardenGrid? grid, IconSnapshot snap, bool force, bool fromExpected = false)
    {
        var present = f.Items.Where(snap.ByName.ContainsKey).Select(n => snap.ByName[n]).ToList();
        var moves = new List<(IntPtr, POINT)>();
        var parking = false;
        for (var i = 0; i < present.Count; i++)
        {
            var icon = present[i];
            var now = fromExpected && _expected.TryGetValue(icon.Name, out var e) ? e : icon.Position;
            if (grid is { } g && g.IsShown(i))
            {
                var slot = g.Slot(i);
                _expected[icon.Name] = slot;
                _parked.Remove(icon.Name);
                if (force || !SamePlace(now, slot, 0)) moves.Add((icon.Pidl, slot));
            }
            else if (GardensHidden && !IconParking.IsParked(now, snap.Spacing) && IsQuickHideException(icon.Name))
            {
                // Quick-hidden garden, but this icon is an exception: it stays where it is, without its garden.
                _expected[icon.Name] = now;
                _parked.Remove(icon.Name);
            }
            else
            {
                _expected[icon.Name] = IconParking.Point;
                _parked.Add(icon.Name);
                parking = true;
                if (!IconParking.IsParked(now, snap.Spacing)) moves.Add((icon.Pidl, IconParking.Point));
            }
        }

        // Icons of the other tabs wait off screen.
        foreach (var name in f.InactiveItems)
        {
            if (!snap.ByName.TryGetValue(name, out var icon)) continue;
            var now = fromExpected && _expected.TryGetValue(name, out var e) ? e : icon.Position;
            _expected[name] = IconParking.Point;
            _parked.Add(name);
            parking = true;
            if (!IconParking.IsParked(now, snap.Spacing)) moves.Add((icon.Pidl, IconParking.Point));
        }

        if (parking && !Config.IconsParkedByGardens)
        {
            // Written before the first icon goes off screen, so a crash right after is still recovered.
            Config.IconsParkedByGardens = true;
            SaveNow();
        }
        _icons.Position(moves);
        UpdateScrollBar(f, grid, present.Count);

        if (force || fromExpected || grid is not { } gg || present.Count == 0 || f.EffectiveOverflow != GardenOverflow.Grow) return moves.Count > 0;
        var rows = (present.Count + gg.Cols - 1) / gg.Cols;
        var missing = rows * gg.CellH - gg.Body.Height;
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
        if (_interacting is not { } w || _snapshot is null || w.Model.Kind != GardenKind.Standard || w.IsCollapsedView ||
            w.Model.EffectiveIconStyle == GardenIconStyle.Drawn) return;
        if (TryGetGrid(w, _snapshot, out var g)) Layout(w.Model, g, _snapshot, force: true);
    }

    // ---------------------------------------------------------------- scrolling

    /// <summary>Wheel movement not yet turned into whole rows, per garden (smooth wheels send small steps).</summary>
    private readonly Dictionary<Guid, int> _wheel = new();

    /// <summary>A scroll in progress: the content glides from one row to another.</summary>
    private sealed class ScrollAnimation
    {
        public double From;
        public double To;
        public DateTime Start;
        public double Current;
    }

    private static readonly TimeSpan ScrollDuration = TimeSpan.FromMilliseconds(160);
    private readonly Dictionary<Guid, ScrollAnimation> _scrollAnims = new();
    private readonly DispatcherTimer _scrollTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };

    private void UpdateScrollBar(GardenModel f, GardenGrid? grid, int count)
    {
        if (!_views.TryGetValue(f.Id, out var v)) return;
        if (f.EffectiveOverflow == GardenOverflow.Scroll && grid is { } g)
            v.Window.SetScrollState(g.ScrollPx / (double)g.CellH, g.RowsShown, (count + g.Cols - 1) / g.Cols);
        else
            v.Window.SetScrollState(0, 0, 0);
    }

    /// <summary>One frame of every running scroll animation (eased), moving only the icons that change.</summary>
    private void AnimateScrolls()
    {
        var now = DateTime.UtcNow;
        foreach (var (id, anim) in _scrollAnims.ToList())
        {
            var t = Math.Clamp((now - anim.Start) / ScrollDuration, 0, 1);
            var eased = 1 - Math.Pow(1 - t, 3); // ease out
            anim.Current = anim.From + (anim.To - anim.From) * eased;
            if (t >= 1) _scrollAnims.Remove(id);

            if (_snapshot is { } snap && _views.TryGetValue(id, out var v) && !v.Window.IsCollapsedView &&
                TryGetGrid(v.Window, snap, out var g))
                Layout(v.Window.Model, g, snap, force: false, fromExpected: true);
        }

        if (_scrollAnims.Count == 0)
        {
            _scrollTimer.Stop();
            Poll(); // settle: re-read the icons and fix anything that didn't land
        }
    }

    /// <summary>Mouse wheel over a scrolling garden (from the hook or from the garden's own window).</summary>
    public void ScrollWheel(Guid gardenId, int delta)
    {
        if (Config.Gardens.FirstOrDefault(g => g.Id == gardenId) is not { } f) return;
        var total = _wheel.GetValueOrDefault(gardenId) + delta;
        var notches = total / 120;
        _wheel[gardenId] = total - notches * 120;
        if (notches != 0) ScrollTo(f, f.ScrollRow - notches * Config.Shortcuts.WheelRowsPerNotch, animate: true);
    }

    /// <summary>Shows the given icon row at the top of a scrolling garden, gliding there if <paramref name="animate"/>.</summary>
    public void ScrollTo(GardenModel f, int row, bool animate)
    {
        if (f.EffectiveOverflow != GardenOverflow.Scroll || !_views.TryGetValue(f.Id, out var v)) return;
        row = Math.Clamp(row, 0, v.Window.ScrollMaxRow);
        if (row == f.ScrollRow) return;

        var from = _scrollAnims.TryGetValue(f.Id, out var running) ? running.Current : f.ScrollRow;
        f.ScrollRow = row;
        RequestSave();

        if (!animate || _snapshot is null || GardensHidden || _interacting is not null)
        {
            _scrollAnims.Remove(f.Id);
            RequestLayout(f);
            return;
        }
        // Retargets a running animation from where the content is now, so fast wheeling stays smooth.
        _scrollAnims[f.Id] = new ScrollAnimation { From = from, To = row, Start = DateTime.UtcNow, Current = from };
        if (!_scrollTimer.IsEnabled) _scrollTimer.Start();
    }

    public void SetOverflow(GardenModel f, GardenOverflow overflow)
    {
        if (f.Overflow == overflow) return;
        f.Overflow = overflow;
        f.ScrollRow = 0;
        OnOverflowChanged(f);
        RequestSave();
    }

    /// <summary>
    /// Real desktop icons, or icons drawn by the garden. Switching to "drawn" parks the real icons;
    /// switching back lays them out in the garden again.
    /// </summary>
    public void SetIconStyle(GardenModel f, GardenIconStyle style)
    {
        if (f.IconStyle == style || f.Kind != GardenKind.Standard) return;
        f.IconStyle = style;
        ApplyGardenSettings(f);
        if (style == GardenIconStyle.Desktop) _pushSoon.Add(f.Id); // make room for the icons coming back
    }

    /// <summary>Settings of a garden changed (settings window or menu): apply them everywhere.</summary>
    /// <param name="relayout">
    /// False for changes that only affect how the garden looks (title text, color, opacity): no
    /// need to look at the desktop icons again, which matters while typing or dragging a slider.
    /// </param>
    /// <summary>Every garden in the theme's colour, font and corners again (its tabs without their own colours).</summary>
    public void FollowTheme()
    {
        foreach (var f in Config.Gardens)
        {
            f.Color = "auto";
            f.TitleFont = "auto";
            f.CornerRadius = ThemeGardenCorners;
            foreach (var tab in f.Tabs) tab.Color = null;
            ApplyGardenSettings(f, relayout: false);
        }
        RequestSave();
    }

    public void ApplyGardenSettings(GardenModel f, bool relayout = true)
    {
        if (!_views.TryGetValue(f.Id, out var v)) return;
        v.Window.ReapplySettings();
        UpdateBackdrop(v);
        if (relayout) OnOverflowChanged(f); // also re-lays out the icons
        UpdateBlurUsage();
        RequestSave();
    }

    /// <summary>When no garden uses a blurred background any more, the wallpaper copies are let go.</summary>
    private void UpdateBlurUsage()
    {
        var inUse = Config.Gardens.Any(g => g.Blur);
        if (_blurInUse && !inUse)
        {
            _backdrops.ReleaseWallpaper();
            GardenWindow.ReleasePortalWallpaper();
        }
        _blurInUse = inUse;
    }

    /// <summary>
    /// Takes icons out of a garden and puts them back on the desktop: at <paramref name="at"/> (a
    /// screen point, e.g. where they were dropped) or near the garden.
    /// </summary>
    public void ReleaseItems(GardenModel f, IEnumerable<string> names, POINT? at)
    {
        var anchor = at ?? AnchorOf(f);
        foreach (var name in names.ToList())
        {
            RemoveName(f, name);
            _expected.Remove(name);
            if (anchor is { } a) _rescueAnchors[name] = a; // parked and loose now: rescued right there
        }
        RequestPoll();
        RequestSave();
    }

    /// <summary>The garden switched between growing and scrolling (or was locked/unlocked).</summary>
    public void OnOverflowChanged(GardenModel f)
    {
        _scrollAnims.Remove(f.Id);
        PublishGardenRects();
        RequestLayout(f);
    }

    // ---------------------------------------------------------------- parked icons

    /// <summary>
    /// Brings back icons at the parking spot that no garden is keeping there: left over from a
    /// crash, a deleted garden, a restored snapshot, or an icon taken out of a garden.
    /// </summary>
    private bool RescueOrphans(IconSnapshot snap)
    {
        var hiddenLoose = Config.QuickHiddenAt;
        var orphans = snap.Icons
            .Where(i => IconParking.IsParked(i.Position, snap.Spacing) && FindGardenContaining(i.Name) is null
                        && hiddenLoose?.ContainsKey(i.Name) != true) // quick-hidden: they come back to their own spots
            .ToList();
        if (orphans.Count == 0) return false;

        var fallback = DefaultRescueAnchor();
        var plan = orphans.Select(i => (i, _rescueAnchors.GetValueOrDefault(i.Name, fallback))).ToList();
        var keepClear = _views.Values.Where(v => v.Window.IsVisible).Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();
        var moves = IconParking.PlanRescue(snap, _display, plan, keepClear);
        foreach (var i in orphans)
        {
            _parked.Remove(i.Name);
            _expected.Remove(i.Name);
            _rescueAnchors.Remove(i.Name);
        }
        _icons.Position(moves);
        return moves.Count > 0;
    }

    /// <summary>
    /// Puts every parked icon back in view. Gardens is exiting, so gardens won't be drawn and don't
    /// need to be kept clear; each icon lands as close to its garden as there's room for.
    /// </summary>
    private void UnparkAll()
    {
        if (!Config.IconsParkedByGardens && _parked.Count == 0) return;
        using var snap = _icons.Snapshot();
        if (snap is null) return; // Explorer isn't there; the watchdog or the next start does it

        var fallback = DefaultRescueAnchor();
        var spots = Config.QuickHiddenAt;
        var plan = snap.Icons
            .Where(i => IconParking.IsParked(i.Position, snap.Spacing))
            .Select(i => (i, spots?.TryGetValue(i.Name, out var xy) == true && xy.Length == 2
                ? new POINT(xy[0] + snap.Origin.X, xy[1] + snap.Origin.Y) // quick-hidden loose icon: its own spot
                : FindGardenContaining(i.Name) is { } f ? AnchorOf(f) ?? fallback : fallback))
            .ToList();
        _icons.Position(IconParking.PlanRescue(snap, _display, plan, Array.Empty<RECT>()));
        _parked.Clear();
        Config.QuickHiddenAt = null;
        // Only cleared once nothing is at the parking spot any more; otherwise the watchdog or the next
        // start must still bring the rest back.
        using var after = _icons.Snapshot();
        Config.IconsParkedByGardens = after is null || after.Icons.Any(i => IconParking.IsParked(i.Position, after.Spacing));
    }

    /// <summary>Screen point at the top-left of a garden's body.</summary>
    private POINT? AnchorOf(GardenModel f)
    {
        if (!_views.TryGetValue(f.Id, out var v) || v.Window.GardenRectPx is not { } r) return null;
        var pad = (int)Math.Round(BodyPaddingDip * v.Window.Scale);
        return new POINT(r.Left + pad, r.Top + v.Window.TitlePx + pad);
    }

    private POINT DefaultRescueAnchor() => new(_display.Primary.Work.Left + 16, _display.Primary.Work.Top + 16);

    // ---------------------------------------------------------------- quick-hide exceptions

    private bool IsQuickHideException(string name) =>
        QuickHideExceptions.Matches(Config.QuickHideExceptions, DisplayNameOf(name),
            name.StartsWith("::", StringComparison.Ordinal) ? null : Path.GetFileName(name));

    /// <summary>
    /// Quick-hide with exceptions: every loose icon that isn't one is parked. Where each was is saved
    /// first, so it goes back to its spot when the desktop is shown again (or after a crash).
    /// </summary>
    private bool HideLooseIcons(IconSnapshot snap)
    {
        var moves = new List<(IntPtr, POINT)>();
        var spots = Config.QuickHiddenAt ?? new Dictionary<string, int[]>(Names);
        foreach (var icon in snap.Icons)
        {
            if (IconParking.IsParked(icon.Position, snap.Spacing) || FindGardenContaining(icon.Name) is not null
                || IsQuickHideException(icon.Name)) continue;
            spots[icon.Name] = new[] { icon.Position.X, icon.Position.Y };
            moves.Add((icon.Pidl, IconParking.Point));
        }
        if (moves.Count == 0) return false;
        Config.QuickHiddenAt = spots;
        Config.IconsParkedByGardens = true;
        SaveNow(); // the spots are on disk before any icon leaves
        _icons.Position(moves);
        return true;
    }

    /// <summary>The desktop is shown again (or Gardens started after a crash while hidden): quick-hidden loose icons go back to their spots.</summary>
    private bool ReturnHiddenLoose(IconSnapshot snap)
    {
        if (Config.QuickHiddenAt is not { Count: > 0 } spots) return false;
        var returning = snap.Icons
            .Where(i => IconParking.IsParked(i.Position, snap.Spacing) && spots.ContainsKey(i.Name) && FindGardenContaining(i.Name) is null)
            .ToList();
        var returningNames = returning.Select(i => i.Name).ToHashSet(Names);
        var gardens = _views.Values.Where(v => v.Window.IsVisible).Select(v => v.Window.GardenRectPx).OfType<RECT>().ToList();
        var others = snap.Icons.Where(i => !returningNames.Contains(i.Name)).Select(i => IconParking.Cell(snap, i.Position)).ToList();

        // Straight back to their spots, as they were (even overlapping each other a little, if the user
        // had them so), unless a garden, the edge of the screen or an icon that stayed is in the way.
        var moves = new List<(IntPtr, POINT)>();
        var displaced = new List<(DesktopIcon, POINT)>();
        foreach (var icon in returning)
        {
            var spot = new POINT(spots[icon.Name][0], spots[icon.Name][1]);
            var cell = IconParking.Cell(snap, spot);
            if (_display.Monitors.Any(m => FreeCells.Inside(cell, m.Work)) && !gardens.Concat(others).Any(r => FreeCells.Intersects(r, cell)))
                moves.Add((icon.Pidl, spot));
            else
                displaced.Add((icon, new POINT(spot.X + snap.Origin.X, spot.Y + snap.Origin.Y)));
        }
        // The others: the nearest free spots, clear of the gardens and of the icons just put back.
        var keepClear = gardens.Concat(moves.Select(m => IconParking.Cell(snap, m.Item2))).ToList();
        moves.AddRange(IconParking.PlanRescue(snap, _display, displaced, keepClear));
        _icons.Position(moves);
        Config.QuickHiddenAt = null;
        RequestSave();
        return moves.Count > 0;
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

        RECT Cell(POINT pos) => IconParking.Cell(snap, pos);
        static POINT Center(RECT r) => new((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);

        var toPush = snap.Icons
            .Where(i => FindGardenContaining(i.Name) is null && pushers.Any(g => FreeCells.Contains(g, Center(Cell(i.Position)))))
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
            if (FreeCells.Find(icon.Position, sp, Cell, _display.Monitors, gardens, occupied) is not { } pos) continue;
            moves.Add((icon.Pidl, pos));
            occupied.Add(Cell(pos));
        }
        _icons.Position(moves);
        return moves.Count > 0;
    }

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

        var f = new GardenModel { Title = Loc.Get("NewGarden"), Page = Config.CurrentPage, CornerRadius = ThemeGardenCorners };
        f.Placements[_display.Key] = PlacementMath.Capture(px, px.Height / m.Scale, _display);
        f.LastLayout = _display.Key;

        if (_snapshot is { } snap)
        {
            var inside = snap.Icons
                .Where(i => FindGardenContaining(i.Name) is null && FreeCells.Contains(drawn, new POINT(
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
        var scrollables = new List<(Guid, RECT)>();
        foreach (var v in _views.Values)
        {
            var w = v.Window;
            if (!w.IsVisible || !GetWindowRect(w.Hwnd, out var r)) continue;
            rects.Add(r);
            if (!w.Model.DrawsItems && w.Model.EffectiveOverflow == GardenOverflow.Scroll &&
                !w.IsCollapsedView && w.GardenRectPx is { } body)
            {
                body.Top += w.TitlePx;
                scrollables.Add((w.Model.Id, body));
            }
        }
        _hitTest = _hitTest.WithGardens(rects.ToArray(), scrollables.ToArray(), GardensHidden, _hidingAllIcons);
    }

    // ---------------------------------------------------------------- items

    public GardenModel? FindGardenContaining(string name) =>
        Config.Gardens.FirstOrDefault(f => f.Kind == GardenKind.Standard && f.AllItems.Contains(name, Names));

    /// <summary>
    /// Puts desktop items into a garden, in the given tab (default: the one shown), pulling them out
    /// of any other garden or tab.
    /// </summary>
    public void AddItems(GardenModel target, IEnumerable<string> names, Guid? tab = null)
    {
        if (target.Kind != GardenKind.Standard) return;
        var list = tab is { } id && target.Tabs.FirstOrDefault(t => t.Id == id) is { } chosen ? chosen.Items : target.Items;
        foreach (var name in names)
        {
            if (list.Contains(name, Names)) continue;
            if (FindGardenContaining(name) is { } owner)
            {
                RemoveName(owner, name);
                LayoutSoon(owner.Id);
            }
            list.Add(name);
            _expected.Remove(name);
            _rescueAnchors.Remove(name); // it has a garden again: not an orphan to bring back
        }
        LayoutSoon(target.Id);
        RequestSave();
    }

    /// <summary>Puts the shown tab's icons in order once (new ones still go at the end).</summary>
    public void SortItems(GardenModel f, GardenSort by)
    {
        if (f.Kind != GardenKind.Standard) return;
        var sorted = GardenOptions.Sorted(f.Items, by, Config.OpenCounts, labels: Config.Labels);
        f.Items.Clear();
        f.Items.AddRange(sorted);
        RequestLayout(f);
        RequestSave();
    }

    /// <summary>Turns the shown tab's order around (after any sort: oldest first, smallest first, Z to A…).</summary>
    public void ReverseItems(GardenModel f)
    {
        if (f.Kind != GardenKind.Standard) return;
        f.Items.Reverse();
        RequestLayout(f);
        RequestSave();
    }

    // ---------------------------------------------------------------- magic look

    /// <summary>The garden whose drawn item was clicked last (null: the desktop was clicked since).</summary>
    private GardenWindow? _itemClickedIn;

    /// <summary>
    /// An item in a garden is selected while peeking, so the magic look key is for it (read by the
    /// keyboard hook, which otherwise leaves keys alone while other windows are in front).
    /// </summary>
    public volatile bool MagicLookArmed;

    /// <summary>
    /// An item a garden draws was clicked since the desktop was: the magic look key is for it, not
    /// for the desktop's selection (read by the keyboard hook, so PowerToys Peek isn't left to
    /// preview the desktop instead).
    /// </summary>
    public volatile bool GardenItemSelected;

    /// <summary>An item a garden draws was clicked: a magic look shows it (and its neighbors).</summary>
    public void OnGardenItemClicked(GardenWindow window)
    {
        _itemClickedIn = window;
        GardenItemSelected = true;
        MagicLookArmed = IsPeeking;
    }

    /// <summary>
    /// A magic look at what's selected: the item last clicked in a garden that draws its items, or
    /// else the icon selected on the desktop. The arrow keys then go through that garden's items,
    /// or through the desktop's icons in reading order.
    /// </summary>
    public void MagicLookAtSelection()
    {
        if (MagicLookWindow.IsOpen)
        {
            MagicLookWindow.CloseOpen();
            return;
        }
        if (_itemClickedIn is { IsVisible: true } window && window.MagicLookItems() is { } shown)
        {
            MagicLookWindow.Show(shown.Paths, shown.Index, window.CenterPx, opened: CountOpen);
            return;
        }
        if (Config.DesktopDrawn)
        {
            _loose?.MagicLook();
            return;
        }
        if (_icons.SelectedNames().FirstOrDefault() is not { } selected) return;
        using var snap = _icons.Snapshot();
        if (snap is null) return;
        var onScreen = snap.Icons.Where(i => !IconParking.IsParked(i.Position, snap.Spacing))
            .OrderBy(i => i.Position.Y / Math.Max(1, snap.Spacing.Y)).ThenBy(i => i.Position.X).ToList();
        var index = Math.Max(0, onScreen.FindIndex(i => i.Name.Equals(selected, StringComparison.OrdinalIgnoreCase)));
        var cell = onScreen.Count > 0 ? IconParking.Cell(snap, onScreen[index].Position) : default;
        MagicLookWindow.Show(onScreen.Count > 0 ? onScreen.Select(i => i.Name).ToList() : new List<string> { selected }, index,
            new POINT((cell.Left + cell.Right) / 2, (cell.Top + cell.Bottom) / 2), opened: CountOpen);
    }

    // ---------------------------------------------------------------- tabs

    /// <summary>Shows another tab: its icons come into the garden, the others are parked.</summary>
    public void SwitchTab(GardenModel f, int index)
    {
        if (index < 0 || index >= f.Tabs.Count || index == f.ActiveTab) return;
        f.ActiveTab = index;
        f.ScrollRow = 0;
        _scrollAnims.Remove(f.Id);
        if (_views.TryGetValue(f.Id, out var v)) v.Window.OnTabsChanged();
        RequestLayout(f);
        RequestSave();
    }

    public void AddTab(GardenModel f, string name)
    {
        f.Normalize();
        // The first tab of a garden gets a name too once there is a second one.
        if (f.Tabs.Count == 1 && string.IsNullOrWhiteSpace(f.Tabs[0].Name)) f.Tabs[0].Name = Loc.Get("FirstTabName");
        f.Tabs.Add(new GardenTab { Name = name });
        SwitchTab(f, f.Tabs.Count - 1);
        if (_views.TryGetValue(f.Id, out var v)) v.Window.OnTabsChanged();
        RequestSave();
    }

    public void RenameTab(GardenModel f, int index, string name)
    {
        if (index < 0 || index >= f.Tabs.Count) return;
        f.Tabs[index].Name = name;
        if (_views.TryGetValue(f.Id, out var v)) v.Window.OnTabsChanged();
        RequestSave();
    }

    /// <summary>Deletes a tab; its icons move to the tab before it (nothing leaves the garden).</summary>
    public void DeleteTab(GardenModel f, int index)
    {
        if (f.Tabs.Count <= 1 || index < 0 || index >= f.Tabs.Count) return;
        var removed = f.Tabs[index];
        var shown = f.Tabs[f.ActiveTab];
        var into = f.Tabs[index == 0 ? 1 : index - 1];
        into.Items.AddRange(removed.Items.Where(i => !into.Items.Contains(i, Names)));
        f.Tabs.RemoveAt(index);
        foreach (var rule in Config.Rules.Where(r => r.Tab == removed.Id)) rule.Tab = into.Id;
        // Deleting the shown tab shows the one its icons went to; deleting another keeps the shown one.
        f.ActiveTab = Math.Max(0, f.Tabs.IndexOf(removed == shown ? into : shown));
        if (removed == shown) f.ScrollRow = 0;
        if (_views.TryGetValue(f.Id, out var v)) v.Window.OnTabsChanged();
        RequestLayout(f);
        RequestSave();
    }

    /// <summary>
    /// A garden dropped on another's title bar becomes tabs there: its tabs (with their icons and
    /// rules) join <paramref name="target"/> and its own window goes. Nothing leaves the desktop:
    /// the icons of the tabs that aren't shown are parked, as for any tab.
    /// </summary>
    public bool MergeIntoTabs(GardenModel source, GardenModel target)
    {
        if (source == target || source.Kind != GardenKind.Standard || target.Kind != GardenKind.Standard) return false;
        if (!Config.Gardens.Contains(source) || !Config.Gardens.Contains(target)) return false;

        GardenTabs.Merge(source, target, Config.Rules, i => TabName(source, i));
        Config.Gardens.Remove(source);
        if (_views.Remove(source.Id, out var v))
        {
            if (_interacting == v.Window)
            {
                _interacting = null;
                _liveTimer.Stop();
            }
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        if (_views.TryGetValue(target.Id, out var t)) t.Window.OnTabsChanged();
        RequestLayout(target); // the merged tabs aren't shown: their icons are parked
        PublishGardenRects();
        RequestPoll();
        SaveNow();
        return true;
    }

    /// <summary>
    /// A tab dragged out of its garden onto the desktop becomes a garden of its own, the same size
    /// as the one it left, with its title under <paramref name="cursor"/> (screen pixels).
    /// </summary>
    public GardenModel? SplitTab(GardenModel f, int index, POINT cursor)
    {
        if (!_views.TryGetValue(f.Id, out var fv)) return null;
        if (GardenTabs.Split(f, index, i => TabName(f, i)) is not { } g) return null;
        GardenTabs.MoveRules(f, g, Config.Rules);

        if (GardensHidden) SetGardensHidden(false);
        _display = DisplaySetup.Current();
        var scale = fv.Window.Scale;
        var height = fv.Window.ExpandedHeight;
        var width = GetWindowRect(fv.Window.Hwnd, out var r) ? r.Width : (int)Math.Round(300 * scale);
        var grab = (int)Math.Round((GardenWindow.HitFrameDip + 12) * scale);
        var px = new RECT { Left = cursor.X - width / 2, Top = cursor.Y - grab };
        px.Right = px.Left + width;
        px.Bottom = px.Top + (int)Math.Round(height * scale);
        g.Placements[_display.Key] = PlacementMath.Capture(px, height, _display);
        g.LastLayout = _display.Key;
        Config.Gardens.Add(g);

        fv.Window.OnTabsChanged();
        RequestLayout(f);
        OpenView(g);
        _pushSoon.Add(g.Id);
        RequestPoll();
        SaveNow();
        return g;
    }

    /// <summary>Takes a tab out into a garden of its own, placed just to the right of this one (menu and settings).</summary>
    public GardenModel? TabToGarden(GardenModel f, int index)
    {
        if (!_views.TryGetValue(f.Id, out var v) || v.Window.GardenRectPx is not { } r) return null;
        var scale = v.Window.Scale;
        var at = new POINT { X = r.Right + r.Width / 2 + (int)Math.Round(16 * scale), Y = r.Top + (int)Math.Round(12 * scale) };
        return SplitTab(f, index, at);
    }

    /// <summary>Gives a garden the look copied from another (see <see cref="GardenStyle"/>).</summary>
    public void PasteStyle(GardenModel f, GardenStyle style)
    {
        var before = f.IconStyle;
        style.ApplyTo(f);
        ApplyGardenSettings(f);
        if (before == GardenIconStyle.Drawn && f.IconStyle == GardenIconStyle.Desktop) _pushSoon.Add(f.Id);
        UpdatePictureUsage();
    }

    /// <summary>A tab's own color (null: the garden's).</summary>
    public void SetTabColor(GardenModel f, int index, string? color)
    {
        if (index < 0 || index >= f.Tabs.Count) return;
        f.Tabs[index].Color = color;
        if (_views.TryGetValue(f.Id, out var v)) v.Window.OnTabsChanged();
        RequestSave();
    }

    /// <summary>
    /// The standard garden whose title bar is under <paramref name="pt"/> (screen pixels), other
    /// than <paramref name="except"/>: where a garden being moved would join as tabs.
    /// </summary>
    public GardenWindow? TitleBarAt(POINT pt, GardenWindow except)
    {
        foreach (var v in _views.Values)
        {
            var w = v.Window;
            if (w == except || !w.IsVisible || w.Model.Kind != GardenKind.Standard || w.GardenRectPx is not { } r) continue;
            var titleBottom = r.Top + Math.Max(w.TitlePx, (int)Math.Round(24 * w.Scale));
            if (pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < titleBottom) return w;
        }
        return null;
    }

    // ---------------------------------------------------------------- desktop pages

    public void SetPage(int page)
    {
        page = Math.Clamp(page, 0, Config.Pages.Count - 1);
        if (page == Config.CurrentPage) return;
        if (IsPeeking) SetPeek(false);
        Config.CurrentPage = page;
        foreach (var v in _views.Values)
        {
            if (IsShownNow(v.Window.Model)) v.Window.Show();
            else v.Window.Hide();
            UpdateBackdrop(v);
            LayoutSoon(v.Window.Model.Id); // icons of the gardens that left are parked, the others come back
        }
        PublishGardenRects();
        PageChanged?.Invoke();
        PublishPages();
        UpdateWallpaper();
        RequestSave();
    }

    /// <summary>Tells other modules (docks) the pages and the page shown.</summary>
    private void PublishPages() =>
        DesktopPages.Publish(Enumerable.Range(0, Config.Pages.Count).Select(PageName).ToList(), Config.CurrentPage);

    public void NextPage() => SetPage((Config.CurrentPage + 1) % Config.Pages.Count);

    public void PreviousPage() => SetPage((Config.CurrentPage - 1 + Config.Pages.Count) % Config.Pages.Count);

    /// <summary>Display name of a page ("Page 2" when it has none).</summary>
    public string PageName(int page) =>
        page >= 0 && page < Config.Pages.Count && !string.IsNullOrWhiteSpace(Config.Pages[page])
            ? Config.Pages[page]
            : Loc.Format("PageNumber", page + 1);

    public int AddPage(string name)
    {
        Config.Pages.Add(name);
        Config.PageWallpapers.Add(null);
        PublishPages();
        RequestSave();
        return Config.Pages.Count - 1;
    }

    public void RenamePage(int page, string name)
    {
        if (page < 0 || page >= Config.Pages.Count) return;
        Config.Pages[page] = name;
        PageChanged?.Invoke();
        PublishPages();
        RequestSave();
    }

    /// <summary>Deletes a page; its gardens move to the page before it.</summary>
    public void DeletePage(int page)
    {
        if (Config.Pages.Count <= 1 || page < 0 || page >= Config.Pages.Count) return;
        var into = page == 0 ? 0 : page - 1;
        foreach (var g in Config.Gardens)
        {
            if (g.Page == page) g.Page = into;
            else if (g.Page > page) g.Page--;
        }
        Config.Pages.RemoveAt(page);
        if (page < Config.PageWallpapers.Count) Config.PageWallpapers.RemoveAt(page);
        DesktopPages.PageDeleted(page);
        var current = Config.CurrentPage;
        if (current >= page && current > 0) current--;
        Config.CurrentPage = -1; // force SetPage to re-show everything
        SetPage(current);
    }

    public void MoveGardenToPage(GardenModel f, int page)
    {
        if (page < 0 || page >= Config.Pages.Count || f.Page == page) return;
        f.Page = page;
        if (_views.TryGetValue(f.Id, out var v))
        {
            if (IsPeeking && !IsShownNow(f)) v.Window.SetPeek(false); // leaving the screen: no longer above other windows
            if (IsShownNow(f)) v.Window.Show();
            else v.Window.Hide();
            UpdateBackdrop(v);
        }
        PublishGardenRects();
        LayoutSoon(f.Id);
        RequestSave();
    }

    private int _pageWheel;
    private DateTime _lastPageSwitch;

    /// <summary>
    /// Wheel or touchpad swipe over empty desktop space. Touchpads send many small steps, so they add
    /// up to one page per gesture.
    /// </summary>
    public void PageWheel(int delta, bool horizontal)
    {
        if (Config.Pages.Count < 2) return;
        _pageWheel += delta;
        if (Math.Abs(_pageWheel) < 120) return;
        var forward = horizontal ? _pageWheel > 0 : _pageWheel < 0; // swipe left / wheel down: next page
        if (Config.Shortcuts.InvertPageWheel) forward = !forward;
        _pageWheel = 0;
        if (DateTime.UtcNow - _lastPageSwitch < TimeSpan.FromMilliseconds(400)) return;
        _lastPageSwitch = DateTime.UtcNow;
        if (forward) NextPage();
        else PreviousPage();
    }

    // ---------------------------------------------------------------- peek

    public void TogglePeek() => SetPeek(!IsPeeking);

    private DateTime _peekEndedAt;

    /// <summary>
    /// The taskbar's Peek button. Pressing it while peeking ends the peek, but the press itself is
    /// a click outside the gardens, which may have ended it a moment ago: then it stays ended.
    /// </summary>
    public void PeekFromTaskbar()
    {
        if (!IsPeeking && DateTime.UtcNow - _peekEndedAt < TimeSpan.FromMilliseconds(700)) return;
        TogglePeek();
    }

    /// <summary>
    /// Brings the current page's gardens above all windows for a moment. Real desktop icons can't be
    /// raised above windows, so each garden draws its icons itself while peeking.
    /// </summary>
    public void SetPeek(bool on)
    {
        if (on == IsPeeking) return;
        if (on && GardensHidden) SetGardensHidden(false);
        IsPeeking = on;
        if (!on) _peekEndedAt = DateTime.UtcNow;
        MagicLookArmed = false;
        // Behind the gardens: up before they rise above it, gone once they're back down.
        if (on) DesktopLayer.SetRaised(true); // docks come up with them, and stay above
        if (on) PeekBackdrop.Show(Config.PeekBackground, Display.Monitors);
        // Starting: the gardens on screen. Ending: all of them (one may have moved to another page meanwhile).
        foreach (var v in _views.Values)
            if (!on || v.Window.IsVisible) v.Window.SetPeek(on);
        if (!on) PeekBackdrop.Hide();
        if (!on) DesktopLayer.SetRaised(false);
        _hitTest = _hitTest.WithPeeking(on);
        Looks.Refresh(); // peeking shows everything as it is: nothing faded or hidden
        PeekChanged?.Invoke(on);
        if (!on) _desktopUse.Recheck(); // auto-hide waited while peeking
    }

    // ---------------------------------------------------------------- times opened

    /// <summary>Something was opened from a garden, peek or search (counted for "sort by times opened").</summary>
    public void CountOpen(string path)
    {
        OpenCounts.Count(Config.OpenCounts, path);
        RequestSave();
    }

    /// <summary>A real desktop icon was double-clicked (seen by the mouse hook): Explorer opens it, Gardens counts it.</summary>
    public void OnDesktopIconDoubleClick(POINT p)
    {
        if (_snapshot is not { } snap) return;
        foreach (var icon in snap.Icons)
        {
            if (!FreeCells.Contains(IconParking.Cell(snap, icon.Position), p)) continue;
            CountOpen(icon.Name);
            return;
        }
    }

    // ---------------------------------------------------------------- finding things

    /// <summary>One thing that search can find.</summary>
    /// <summary>One thing that search can find (its label's name finds it too).</summary>
    public sealed record SearchEntry(GardenModel Garden, int Tab, string Path, string Name, string Where, ItemLabel Label = ItemLabel.None);

    /// <summary>Everything in every garden (all tabs, all pages). Quick: just the lists Gardens keeps. UI thread.</summary>
    public List<SearchEntry> SearchEntries()
    {
        var entries = new List<SearchEntry>();
        foreach (var g in Config.Gardens.Where(g => g.Kind == GardenKind.Standard))
        {
            for (var t = 0; t < g.Tabs.Count; t++)
            {
                var where = g.Title + (g.Tabs.Count > 1 ? " › " + TabName(g, t) : "") + PageSuffix(g);
                foreach (var item in g.Tabs[t].Items)
                    entries.Add(new SearchEntry(g, t, item, DisplayNameOf(item), where, LabelOf(item)));
            }
        }
        return entries;
    }

    /// <summary>The portals to list for search, read on the UI thread so the listing can run elsewhere.</summary>
    public List<(GardenModel Garden, string Folder, string Where)> SearchPortals() =>
        Config.Gardens
            .Where(g => g.Kind == GardenKind.Portal && !string.IsNullOrEmpty(g.PortalPath))
            .Select(g => (g, g.PortalPath!, g.Title + PageSuffix(g)))
            .ToList();

    /// <summary>The top level of a portal's folder. Can be slow (network folders): call it off the UI thread.</summary>
    public static List<SearchEntry> ListPortal(GardenModel garden, string folder, string where)
    {
        var entries = new List<SearchEntry>();
        try
        {
            if (!Directory.Exists(folder)) return entries;
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos().Take(5000))
            {
                if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                entries.Add(new SearchEntry(garden, 0, info.FullName, info.Name, where));
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Listing portal {folder} for search failed", ex);
        }
        return entries;
    }

    private string PageSuffix(GardenModel g) => Config.Pages.Count > 1 ? " · " + PageName(g.Page) : "";

    public static string TabName(GardenModel g, int index) =>
        index >= 0 && index < g.Tabs.Count && !string.IsNullOrWhiteSpace(g.Tabs[index].Name)
            ? g.Tabs[index].Name
            : Loc.Format("TabNumber", index + 1);

    internal static string DisplayNameOf(string item) =>
        item.StartsWith("::", StringComparison.Ordinal) ? ShellInfo.Describe("shell:" + item).DisplayName : Path.GetFileName(item);

    /// <summary>
    /// Shows where something is: switches to its page and tab, opens or scrolls its garden to it,
    /// and selects it (the real desktop icon, or the item in a garden that draws its items).
    /// </summary>
    public void Reveal(GardenModel f, int tab, string item)
    {
        if (GardensHidden) SetGardensHidden(false);
        if (IsPeeking) SetPeek(false);
        if (f.Page != Config.CurrentPage) SetPage(f.Page);
        if (f.Kind == GardenKind.Standard && tab != f.ActiveTab) SwitchTab(f, tab);
        if (!_views.TryGetValue(f.Id, out var v)) return;

        v.Window.Reveal(item);
        if (f.DrawsItems) return;

        // A scrolling garden scrolls the icon into view (its row near the middle).
        if (f.EffectiveOverflow == GardenOverflow.Scroll && _snapshot is { } snap && TryGetGrid(v.Window, snap, out var g))
        {
            var index = f.Items.Where(snap.ByName.ContainsKey).ToList().FindIndex(n => Names.Equals(n, item));
            if (index >= 0) ScrollTo(f, Math.Max(0, index / g.Cols - g.RowsShown / 2), animate: false);
        }
        RequestLayout(f);

        // Select the real icon once it's in place.
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            _icons.Select(item);
        };
        t.Start();
    }

    // ---------------------------------------------------------------- quick-hide

    public void ToggleQuickHide() => SetGardensHidden(!GardensHidden);

    /// <summary>
    /// Quick-hide on or off. It hides the gardens and every desktop icon, or, if the settings say so,
    /// the gardens and their icons only (those are parked off screen, like other pages' icons).
    /// Calling it again applies a changed setting.
    /// </summary>
    public void SetGardensHidden(bool hidden)
    {
        GardensHidden = hidden;
        // With exceptions, Explorer's icons stay on and the others are parked instead (see HideLooseIcons).
        var exceptions = QuickHideExceptions.Any(Config.QuickHideExceptions);
        _hidingAllIcons = hidden && !Config.QuickHideKeepsLooseIcons && !exceptions;
        _hidingLoose = hidden && !Config.QuickHideKeepsLooseIcons && exceptions;
        // HDE's own desktop hides its own items; Explorer's are off already.
        Config.IconsHiddenByGardens = _hidingAllIcons && !Config.DesktopDrawn; // so a crash while hidden is undone on next start
        _layoutAll = true; // the gardens' icons leave (or come back)
        if (hidden && IsPeeking) SetPeek(false);
        foreach (var v in _views.Values)
        {
            if (IsShownNow(v.Window.Model)) v.Window.Show();
            else v.Window.Hide();
            UpdateBackdrop(v);
        }
        if (Config.DesktopDrawn) ShowLoose();
        else DesktopShell.SetIconsVisible(!_hidingAllIcons);
        PublishGardenRects();
        Looks.Refresh();
        RequestPoll();
        SaveNow();
    }

    /// <summary>Starts or stops hiding everything while the desktop isn't in use (see <see cref="AppConfig.HideWhenDesktopNotInUse"/>).</summary>
    public void ApplyAutoHide()
    {
        var on = Config.HideWhenDesktopNotInUse && !_shuttingDown;
        if (on == _desktopUse.IsWatching) return;
        _desktopUse.Watch(on);
        if (!on && GardensHidden) SetGardensHidden(false); // nothing left to bring them back
    }

    private void OnDesktopUseChanged(bool inUse)
    {
        if (_shuttingDown || _sessionEnding || IsPeeking || inUse != GardensHidden) return;
        SetGardensHidden(!inUse);
    }

    // ---------------------------------------------------------------- rules + desktop changes

    /// <summary>The first matching rule, and the garden (and tab) it sends this item to.</summary>
    private (SortRule Rule, GardenModel Garden, Guid? Tab)? MatchRule(string path)
    {
        if (RuleEngine.Read(path, RuleEngine.NeedsTargets(Config.Rules)) is not { } facts) return null;
        var gardens = Config.Gardens.Where(g => g.Kind == GardenKind.Standard).ToDictionary(g => g.Id);
        if (RuleEngine.FirstMatch(Config.Rules, facts, DateTime.Now, gardens.ContainsKey) is not { } rule) return null;
        var garden = gardens[rule.Garden];
        return (rule, garden, rule.Tab is { } tab && garden.Tabs.Any(t => t.Id == tab) ? tab : null);
    }

    /// <summary>Sends an item where its rule says, and gives it the rule's label (if it has one).</summary>
    private void FollowRule(string path, (SortRule Rule, GardenModel Garden, Guid? Tab) target)
    {
        AddItems(target.Garden, new[] { path }, target.Tab);
        if (target.Rule.Label is { } label and not ItemLabel.None) SetLabel(new[] { path }, label);
    }

    private static bool IsSortable(string path) => DesktopSetup.IsSortable(path);

    public void OnDesktopItemCreated(string path)
    {
        if (TryRestoreRenamedAway(path)) return;
        if (NewItems.IsUnfinished(path)) return; // its real name comes when it's done
        if (FindGardenContaining(path) is { } owner)
        {
            // Saved by delete + recreate: Explorer may have put it elsewhere. Put it back.
            _expected.Remove(path);
            LayoutSoon(owner.Id);
            Seen(path);
            return;
        }
        if (!File.Exists(path) && !Directory.Exists(path) || !IsSortable(path)) return; // hidden for now: looked at again later
        if (!Seen(path)) return; // a loose one, saved by delete + recreate: it stays where it is
        if (TakeNewItem(path)) return; // the "New on the desktop" garden first; the rules when it leaves
        if (MatchRule(path) is { } target) FollowRule(path, target);
        else if (RuleEngine.NeedsTargets(Config.Rules)) AgainLater(path);
    }

    public void OnDesktopItemRenamed(string oldPath, string newPath)
    {
        Config.DesktopSeen?.Remove(oldPath);
        if (FindGardenContaining(oldPath) is not { } f || f.TabContaining(oldPath) is not { } tab)
        {
            OnDesktopItemCreated(newPath); // also restores a member saved Office-style (see below)
            return;
        }
        if (!NewItems.IsUnfinished(newPath)) Seen(newPath);
        var tabItems = tab.Items;
        tabItems[tabItems.FindIndex(n => Names.Equals(n, oldPath))] = newPath;
        // Renamed to a temporary name: probably a "safe save" (rename the original away, give the new
        // file the original name, delete the original). Remember the real name for a moment.
        foreach (var stale in _renamedAway.Where(kv => DateTime.UtcNow - kv.Value.When > TimeSpan.FromSeconds(30)).Select(kv => kv.Key).ToList())
            _renamedAway.Remove(stale);
        if (IsTemporaryName(newPath)) _renamedAway[oldPath] = (newPath, f, tab, DateTime.UtcNow);
        if (_expected.Remove(oldPath, out var pos)) _expected[newPath] = pos;
        if (_lastSeen.Remove(oldPath, out var seen)) _lastSeen[newPath] = seen;
        if (_parked.Remove(oldPath)) _parked.Add(newPath);
        if (!IsTemporaryName(newPath))
        {
            OpenCounts.Rename(Config.OpenCounts, oldPath, newPath);
            if (Config.Labels.Remove(oldPath, out var label)) Config.Labels[newPath] = label;
            if (Config.NewSince.Remove(oldPath, out var since)) Config.NewSince[newPath] = since;
        }
        RequestPoll(); // a drawn garden shows the new name
        RequestSave();
    }

    /// <summary>
    /// A member was renamed to a temporary name moments ago and now a file has its real name again:
    /// that's the saved file. It takes its place back (same garden, tab and position).
    /// </summary>
    private bool TryRestoreRenamedAway(string path)
    {
        if (!_renamedAway.Remove(path, out var away) || DateTime.UtcNow - away.When > TimeSpan.FromSeconds(30)) return false;
        if (!Config.Gardens.Contains(away.Garden) || !away.Garden.Tabs.Contains(away.Tab)) return false;
        if (FindGardenContaining(path) is not null) return false;
        var i = away.Tab.Items.FindIndex(n => Names.Equals(n, away.TempName));
        if (i < 0) return false;

        away.Tab.Items[i] = path;
        _expected.Remove(away.TempName);
        _parked.Remove(away.TempName);
        _expected.Remove(path);
        LayoutSoon(away.Garden.Id);
        RequestSave();
        return true;
    }

    /// <summary>
    /// Names editors use for a moment while saving: "~WRL0001.tmp", "~$doc.docx", "draft.tmp",
    /// Excel's 8-hex-digit names without extension, and hidden files.
    /// </summary>
    internal static bool IsTemporaryName(string path)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith('~')) return true;
        var ext = Path.GetExtension(name);
        if (ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase) || ext.Equals(".temp", StringComparison.OrdinalIgnoreCase)) return true;
        if (ext.Length == 0 && name.Length == 8 && name.All(Uri.IsHexDigit)) return true;
        try { return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.Hidden) != 0; }
        catch { return false; }
    }

    /// <summary>
    /// Forgets members whose file or folder is gone (deleted while Gardens wasn't running, or a
    /// change the folder watcher missed). Otherwise a new file with an old name would be pulled into
    /// an old garden, maybe even into a hidden tab. Only items in folders that are there are checked,
    /// so an unavailable folder never empties a garden.
    /// </summary>
    public void PruneMissingMembers()
    {
        var removed = 0;
        foreach (var f in Config.Gardens.Where(g => g.Kind == GardenKind.Standard))
        {
            foreach (var tab in f.Tabs)
            {
                removed += tab.Items.RemoveAll(n =>
                {
                    if (n.StartsWith("::", StringComparison.Ordinal)) return false; // This PC, Recycle Bin…
                    try
                    {
                        var folder = Path.GetDirectoryName(n);
                        return folder is not null && Directory.Exists(folder) && !File.Exists(n) && !Directory.Exists(n);
                    }
                    catch
                    {
                        return false;
                    }
                });
            }
        }
        if (removed > 0)
        {
            _layoutAll = true;
            RequestSave();
        }
    }

    /// <summary>The desktop folder watcher lost track (too many changes at once): re-check everything.</summary>
    public void OnDesktopWatcherError()
    {
        PruneMissingMembers();
        CatchUp(); // and what came meanwhile
        _layoutAll = true;
        RequestPoll();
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
            if (Config.DesktopSeen?.Remove(path) == true) RequestSave(); // back some day, it's new again
            if (FindGardenContaining(path) is { } f)
            {
                RemoveName(f, path);
                LayoutSoon(f.Id); // close the gap
                RequestSave();
            }
        };
        t.Start();
    }

    /// <summary>
    /// "Always put files like this here": the rule goes first (it's the user's latest word), the item
    /// goes to its garden, and, if asked, so do the other loose desktop items it matches.
    /// </summary>
    public void AddRuleFromItem(SortRule rule, string path, bool sortOthers)
    {
        if (Config.Gardens.FirstOrDefault(g => g.Id == rule.Garden) is not { } garden) return;
        Config.Rules.Insert(0, rule);
        AddItems(garden, new[] { path }, rule.Tab);
        if (sortOthers)
        {
            var needsTarget = RuleEngine.NeedsTargets(new[] { rule });
            var now = DateTime.Now;
            var matching = DesktopSetup.DesktopItems()
                .Where(p => FindGardenContaining(p) is null
                            && RuleEngine.Read(p, needsTarget) is { } facts && RuleEngine.Matches(rule, facts, now))
                .ToList();
            if (matching.Count > 0)
            {
                AddItems(garden, matching, rule.Tab);
                if (rule.Label is { } label and not ItemLabel.None) SetLabel(matching, label);
            }
        }
        if (rule.Label is { } own and not ItemLabel.None) SetLabel(new[] { path }, own);
        SaveNow();
        Poll();
    }

    public int ApplyRulesNow()
    {
        var moved = 0;
        foreach (var p in DesktopSetup.DesktopItems().ToList())
        {
            if (FindGardenContaining(p) is not null) continue;
            if (MatchRule(p) is not { } target) continue;
            FollowRule(p, target);
            moved++;
        }
        Poll();
        return moved;
    }

    // ---------------------------------------------------------------- snapshots

    /// <summary>A layout snapshot: the gardens, pages and rules, and what other modules keep in it (<see cref="SnapshotParts"/>).</summary>
    public string SaveSnapshot()
    {
        Config.Parts = SnapshotParts.SaveAll();
        try
        {
            return _store.SaveSnapshot(Config);
        }
        finally
        {
            Config.Parts = null; // in snapshots only, never in config.json
        }
    }

    /// <summary>A layout snapshot: the gardens, pages and rules, and the other modules' parts. App-wide preferences stay as they are.</summary>
    public void RestoreSnapshot(string path)
    {
        if (_store.LoadFrom(path) is not { } cfg) return;
        var parts = cfg.Parts;
        cfg.Parts = null;
        Restore(cfg, everything: false);
        SnapshotParts.RestoreAll(parts);
    }

    /// <summary>
    /// An automatic backup: every setting as it was that day, preferences included. The current
    /// settings are saved as a layout snapshot first, so the restore can be undone.
    /// </summary>
    public bool RestoreBackup(string path)
    {
        if (_store.LoadFrom(path) is not { } cfg) return false;
        SaveSnapshot();
        Restore(cfg, everything: true);
        return true;
    }

    private void Restore(AppConfig cfg, bool everything)
    {
        _reloading = true;
        foreach (var v in _views.Values.ToList())
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        _views.Clear();
        _reloading = false;

        if (!everything) cfg.Language = Config.Language;
        cfg.RestartAfterSessionEnd = false;
        cfg.HiddenByGardens = null;
        cfg.IconsHiddenByGardens = false;
        cfg.DesktopSeen = Config.DesktopSeen; // what came since isn't new
        cfg.QuickHiddenAt = Config.QuickHiddenAt; // where quick-hidden icons go back to: about now, not the file's time
        cfg.IconsParkedByGardens = Config.IconsParkedByGardens || _parked.Count > 0;
        if (IsPeeking) SetPeek(false);
        // A snapshot keeps the app-wide preferences as they are now: it's about the gardens. Everything is set
        // before the new config is used: the mouse-hook thread reads it at any moment.
        var wasDrawn = Config.DesktopDrawn;
        cfg.ExplorerIconsOffForHde = Config.ExplorerIconsOffForHde; // what Explorer shows now, not what the file says
        var prepared = Prepare(cfg);
        if (!everything)
        {
            prepared.Desktop = Config.Desktop;
            prepared.Shortcuts = Config.Shortcuts;
            prepared.Theme = Config.Theme;
            prepared.WheelSwitchesPages = Config.WheelSwitchesPages;
        }
        Config = prepared;
        GardenModel.DesktopDrawnByHde = Config.DesktopDrawn;
        _drawnStarted = Config.DesktopDrawn && wasDrawn && Config.LooseSpots.Count > 0; // the restored places, not Explorer's
        if (everything) Loc.SetLanguage(Config.Language); // before the gardens are made

        if (GardensHidden) SetGardensHidden(false);
        _expected.Clear();
        _parked.Clear(); // icons the new layout doesn't park are rescued as orphans
        _layoutAll = true;
        foreach (var f in Config.Gardens) OpenView(f);
        if (wasDrawn != Config.DesktopDrawn) ApplyDesktopLook(wasDrawn);
        UpdateWallpaper();
        // Its pages may be others (their names, how many, which shows): the docks and other modules are told.
        PublishPages();
        PageChanged?.Invoke();
        PublishGardenRects();
        if (everything)
        {
            // The app-wide preferences that something applies, not just reads when needed.
            Theme.Apply(Config.Theme);
            Hotkeys.Bind();
            PeekTaskbarButton.Apply(this);
            ShellMenuEntries.Apply(Config.ShellMenuEntries);
            ApplyAutoHide();
            Looks.Refresh();
        }
        SaveNow();
    }

    // ---------------------------------------------------------------- persistence

    public void RequestSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
        ConfigChanged?.Invoke();
    }

    public void SaveNow()
    {
        _store.BackUpIfDue(DateTime.Today); // the first save of a day keeps the file as it was
        try { _store.Save(Config); }
        catch (Exception ex) { Log.Error("Saving config failed", ex); }
    }

    // ---------------------------------------------------------------- signing out

    private bool _sessionEnding;

    /// <summary>
    /// Windows asks whether it may sign out or shut down. WPF closes Gardens right after this (it
    /// can't stay running without vetoing the sign-out), and closing brings parked icons back before
    /// Explorer saves the desktop. If the sign-out is then cancelled, the watchdog starts Gardens
    /// again (see <see cref="AppConfig.RestartAfterSessionEnd"/>).
    /// </summary>
    public void OnSessionEnding()
    {
        if (_shuttingDown) return;
        // Answer Windows now: COM calls into Explorer (to bring icons back) are refused while a
        // sent message like this one is still waiting for its reply.
        if (InSendMessage()) ReplyMessage(new IntPtr(1));
        _sessionEnding = true;
        _scrollAnims.Clear();
        try
        {
            if (GardensHidden) SetGardensHidden(false);
        }
        catch (Exception ex)
        {
            Log.Error("Showing quick-hidden icons at sign-out failed", ex);
        }
        // Only a real sign-out or shutdown: an installer closing Gardens (Restart Manager sends the
        // same message) must not get it started again afterwards.
        Config.RestartAfterSessionEnd = GetSystemMetrics(SM_SHUTTINGDOWN) != 0;
        // Explorer may save its desktop as it is now: with its icons on, where HDE showed them.
        try { GiveDesktopBack(); }
        catch (Exception ex) { Log.Error("Giving the desktop back to Explorer at sign-out failed", ex); }
        SaveNow();
    }

    // ---------------------------------------------------------------- desktop icon size

    /// <summary>Explorer's desktop icon size in pixels (32, 48 or 96 normally), or null if unknown.</summary>
    public int? DesktopIconSize => _icons.GetIconSize();

    /// <summary>
    /// Ctrl + wheel over a garden of real icons: handed to the desktop, which changes its icon size
    /// the way it does for Ctrl + wheel over itself.
    /// </summary>
    public void DesktopSizeWheel(int delta)
    {
        var listView = DesktopShell.FindListView();
        if (listView == IntPtr.Zero || !GetCursorPos(out var p)) return;
        const int MK_CONTROL = 0x8;
        PostMessage(listView, WM_MOUSEWHEEL, (IntPtr)((delta << 16) | MK_CONTROL), (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)));
        _layoutAll = true; // cells change size: lay every garden out again
        _followUpTimer.Stop();
        _followUpTimer.Start();
    }

    public (int Horizontal, int Vertical)? IconSpacingNow => Native.IconSpacing.Get();

    /// <summary>
    /// Sets Windows' desktop icon spacing. The desktop only reads it when its icon size changes, so
    /// the size is nudged and put back: the new spacing shows at once.
    /// </summary>
    public void SetIconSpacing(int horizontal, int vertical)
    {
        if (Native.IconSpacing.Get() == (horizontal, vertical) || !Native.IconSpacing.Set(horizontal, vertical)) return;
        if (_icons.GetIconSize() is { } size)
        {
            _icons.SetIconSize(size >= 256 ? size - 1 : size + 1);
            _icons.SetIconSize(size);
        }
        _layoutAll = true; // cells changed size: lay every garden out again
        _followUpTimer.Stop();
        _followUpTimer.Start();
    }

    /// <summary>Same as desktop right-click → View → Small/Medium/Large icons. Affects every desktop icon.</summary>
    public void SetDesktopIconSize(int size)
    {
        _icons.SetIconSize(size);
        _layoutAll = true; // cells changed size: lay every garden out again
        _followUpTimer.Stop();
        _followUpTimer.Start();
    }

    /// <summary>Light or dark changed: each garden's backdrop follows.</summary>
    private void OnThemeChanged()
    {
        foreach (var v in _views.Values) UpdateBackdrop(v);
    }

    public void Shutdown()
    {
        _shuttingDown = true;
        foreach (var t in new[] { _saveTimer, _displayTimer, _pollTimer, _pollSoonTimer, _followUpTimer, _liveTimer, _scrollTimer, _newItemsTimer }) t.Stop();
        _changes.Dispose();
        _desktopUse.Dispose();
        StopWhenWatching();
        DesktopPages.Clear(); // other modules' things show on every page again
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Theme.Changed -= OnThemeChanged; // otherwise the module, turned off, would stay in memory

        if (GardensHidden && !Config.DesktopDrawn) DesktopShell.SetIconsVisible(true);
        Config.IconsHiddenByGardens = false;
        try { GiveDesktopBack(); }
        catch (Exception ex) { Log.Error("Giving the desktop back to Explorer failed", ex); } // the watchdog will retry
        try { UnparkAll(); }
        catch (Exception ex) { Log.Error("Bringing parked icons back failed", ex); } // the watchdog will retry
        SaveNow();

        foreach (var v in _views.Values.ToList())
        {
            v.Backdrop.Destroy();
            v.Window.Close();
        }
        UpdateWallpaper(); // shutting down: HDE's wallpaper goes
        _backdrops.Dispose();
        _loose?.HideAll();
        Looks.Shutdown();
        _snapshot?.Dispose();
        _icons.Reset();
    }
}
