using System.IO;
using System.Windows;
using MagicDocks.Models;
using MagicDocks.Views;
using Huma.Core.Widgets;
using Microsoft.Win32;

namespace MagicDocks.Services;

/// <summary>The docks: their settings, their windows, and every change to them (saved at once).</summary>
internal sealed class DockManager : IDisposable
{
    private readonly DocksStore _store;
    private readonly Dictionary<string, DockWindow> _windows = new();
    private readonly Dictionary<string, DesktopWidgetWindow> _widgetWindows = new();
    private VirtualDesktops.Watcher? _desktopsWatcher;
    private Guid? _virtualDesktop;
    private List<Guid> _virtualDesktopIds = new();
    /// <summary>Open windows, followed only while a dock shows them.</summary>
    private WindowTracker? _tracker;
    private TaskbarReports? _reports;
    private bool _reportsPending;
    private readonly RunningApps _running = new();
    private bool _runningPending;
    /// <summary>Hides Windows' taskbar where a dock asks; made the first time one does.</summary>
    private TaskbarHider? _taskbar;
    /// <summary>The taskbar's shortcuts, for the docks while a dock hides the taskbar.</summary>
    private WinKeys? _winKeys;

    public DockManager(DocksStore store)
    {
        _store = store;
        Config = store.Load();
    }

    public DocksConfig Config { get; }

    /// <summary>A dock was added or removed (the settings page lists them again).</summary>
    public event Action? DocksChanged;

    /// <summary>A dock changed (its items, for one): the settings' list of them follows.</summary>
    public event Action<DockSettings>? DockChanged;

    /// <summary>Shows every dock, and follows changes of screens and of the work area.</summary>
    public void Start()
    {
        ReadVirtualDesktops();
        HumaActions.FindButton = FindButton;
        ShellPanels.AddToDock = AddButton;
        ShellPanels.AddWidgetToDock = AddWidgetByStart;
        HumaSearch.AddSource("magicdocks", SearchEntries);
        foreach (var dock in Config.Docks) Show(dock);
        foreach (var widget in Config.DesktopWidgets) Show(widget);
        SnapshotParts.Register(SnapshotPart, () => DocksStore.ToNode(Config.DesktopWidgets), RestoreDesktopWidgets);
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Theme.Changed += RefreshAll; // light or dark: "Automatic" backgrounds follow
        DesktopPages.Changed += RefreshShown;
        DesktopPages.Deleted += OnPageDeleted;
        var ui = Application.Current?.Dispatcher;
        if (ui is not null) _desktopsWatcher = new VirtualDesktops.Watcher(() => ui.InvokeAsync(OnVirtualDesktopsChanged));
        FollowWindows();
        FollowTaskbar();
        FollowBringForward(false);
    }

    // ------------------------------------------------------------ Windows' taskbar

    /// <summary>
    /// Windows' taskbar hidden on every screen while a shown dock asks for it (with more than one screen,
    /// Windows has a taskbar on each), and back on all of them when none does.
    /// </summary>
    private void FollowTaskbar()
    {
        var screens = Config.Docks.Any(d => d.HideTaskbar && _windows.ContainsKey(d.Id) && ShowsNow(d))
            ? DisplaySetup.Current().Monitors.Select(m => m.Device).ToList()
            : [];
        // Without Explorer (HDE as the shell) nobody owns the taskbar's shortcuts: any shown dock takes them.
        var noTaskbar = TrayService.ExplorerTray() == IntPtr.Zero && Config.Docks.Any(d => _windows.ContainsKey(d.Id) && ShowsNow(d));
        if (screens.Count == 0 && !noTaskbar)
        {
            _winKeys?.Dispose();
            _winKeys = null;
        }
        else if (_winKeys is null && Application.Current?.Dispatcher is { } ui)
        {
            _winKeys = new WinKeys(ui, OnWinKey);
        }
        if (screens.Count == 0 && _taskbar is null) return;
        if (_taskbar is null)
        {
            _taskbar = new TaskbarHider((device, edge) => _bands.TryGetValue((device.ToUpperInvariant(), edge), out var band) ? band.Thickness : 0);
            _taskbar.WorkAreaChanged += PlaceAll;
        }
        _taskbar.Want(screens);
    }

    /// <summary>
    /// A taskbar shortcut: for the dock hiding the taskbar on the screen the user works on (the
    /// window in front's), or the main screen's, or any. Win+B goes to a dock with a notification area.
    /// </summary>
    private void OnWinKey(WinKey key, int number, bool shift)
    {
        var shown = Config.Docks.Where(d => _windows.ContainsKey(d.Id) && ShowsNow(d)).Select(d => (Dock: d, Window: _windows[d.Id])).ToList();
        if (shown.FirstOrDefault(d => d.Window.KeyboardActive) is { Window: { } active } && key != WinKey.Number)
        {
            WinKeys.AllowForeground();
            active.KeyboardOn(tray: key == WinKey.Tray);
            return;
        }
        var setup = DisplaySetup.Current();
        NativeMethods.GetWindowRect(NativeMethods.GetForegroundWindow(), out var front);
        var screen = setup.FromRect(front).Device;
        string DeviceOf(DockSettings d) => ((d.Monitor is { } device ? setup.ByDevice(device) : null) ?? setup.Primary).Device;
        var candidates = shown
            .Where(d => key != WinKey.Tray || d.Window.HasTray)
            .OrderBy(d => d.Dock.HideTaskbar ? 0 : 1)
            .ThenBy(d => DeviceOf(d.Dock) == screen ? 0 : DeviceOf(d.Dock) == setup.Primary.Device ? 1 : 2)
            .ToList();
        if (candidates.Count == 0) return;
        WinKeys.AllowForeground(); // what's chosen may bring a window forward (an app's, the dock itself)
        switch (key)
        {
            case WinKey.Number:
                foreach (var (_, window) in candidates)
                    if (window.PressApp(number, shift)) return;
                break;
            default:
                candidates[0].Window.KeyboardOn(tray: key == WinKey.Tray);
                break;
        }
    }

    // ------------------------------------------------------------ the space kept clear

    /// <summary>One band per screen edge, shared by the docks there that keep their edge clear.</summary>
    private readonly Dictionary<(string Device, DockEdge Edge), EdgeBand> _bands = new();

    /// <summary>
    /// The band <paramref name="dock"/> sits in at <paramref name="edge"/> of <paramref name="monitor"/>,
    /// <paramref name="thickness"/> pixels deep or more (a thicker dock shares it): null if Windows refused.
    /// </summary>
    internal NativeMethods.RECT? Band(DockWindow dock, MonitorInfo monitor, DockEdge edge, int thickness)
    {
        var key = (monitor.Device.ToUpperInvariant(), edge);
        LeaveBand(dock, key);
        if (!_bands.TryGetValue(key, out var band))
        {
            band = new EdgeBand(edge);
            var added = band;
            band.Changed += () => PlaceBand(added, null);
            band.FullScreen += CheckFullScreen;
            _bands[key] = band;
        }
        var given = band.Reserve(dock, monitor.Bounds, thickness, out var changed);
        if (changed)
        {
            PlaceBand(band, dock);
            _taskbar?.KeptChanged();
        }
        return given;
    }

    /// <summary><paramref name="dock"/> keeps no space now (hidden, floating, elsewhere, closed).</summary>
    internal void LeaveBand(DockWindow dock) => LeaveBand(dock, null);

    private void LeaveBand(DockWindow dock, (string, DockEdge)? except)
    {
        foreach (var (key, band) in _bands.ToList())
        {
            if (key.Equals(except)) continue;
            var changed = band.Leave(dock);
            if (band.IsEmpty)
            {
                band.Dispose();
                _bands.Remove(key);
                _taskbar?.KeptChanged();
            }
            else if (changed)
            {
                PlaceBand(band, dock);
                _taskbar?.KeptChanged();
            }
        }
    }

    /// <summary>The docks on a band that moved place themselves again (but <paramref name="except"/>, placing itself now).</summary>
    private static void PlaceBand(EdgeBand band, DockWindow? except)
    {
        foreach (var dock in band.Docks.OfType<DockWindow>().ToList())
            if (dock != except) dock.PlaceSoon();
    }

    /// <summary>Where <paramref name="dock"/> is on the screen now (physical pixels); null while it isn't shown.</summary>
    internal NativeMethods.RECT? FrameOf(DockSettings dock) => _windows.TryGetValue(dock.Id, out var window) ? window.Frame : null;

    /// <summary>How far a dock at <paramref name="edge"/> of <paramref name="device"/> moves out over the hidden taskbar's band.</summary>
    public int TaskbarOffset(string device, DockEdge edge) => _taskbar?.Offset(device, edge) ?? 0;

    private void Show(DockSettings dock)
    {
        var window = new DockWindow(this, dock);
        _windows[dock.Id] = window;
        window.SetShown(ShowsNow(dock));
        FollowFullScreen();
    }

    // ------------------------------------------------------------ programs in full screen

    private System.Windows.Threading.DispatcherTimer? _fullScreen;

    /// <summary>Looks every second which screens a program fills, only while some dock steps behind those.</summary>
    private void FollowFullScreen()
    {
        if (Config.Docks.Any(d => _windows.ContainsKey(d.Id) && !d.StaysOverFullScreen && d.Stays != DockMode.Below))
        {
            if (_fullScreen is null)
            {
                _fullScreen = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
                _fullScreen.Tick += (_, _) => CheckFullScreen();
            }
            _fullScreen.Start();
        }
        else _fullScreen?.Stop();
        CheckFullScreen();
    }

    /// <summary>Each dock told whether a program fills its own screen.</summary>
    internal void CheckFullScreen()
    {
        var filled = _fullScreen is { IsEnabled: true } ? FullScreenPrograms.Now() : null;
        var setup = filled is { Count: > 0 } ? DisplaySetup.Current() : null;
        foreach (var dock in Config.Docks)
            if (_windows.TryGetValue(dock.Id, out var window))
                window.SetFullScreen(setup is not null && filled!.Contains(((dock.Monitor is { } device ? setup.ByDevice(device) : null) ?? setup.Primary).Device));
    }

    // ------------------------------------------------------------ when it shows

    /// <summary>The dock's pages and virtual desktops allow it to show now.</summary>
    public bool ShowsNow(DockSettings dock) => ShowsNow(dock.Pages, dock.VirtualDesktops);

    private bool ShowsNow(List<int>? pages, List<Guid>? virtualDesktops) =>
        DesktopPages.Shows(pages, DesktopPages.Current, DesktopPages.Names.Count)
        && VirtualDesktops.Shows(virtualDesktops, _virtualDesktop, _virtualDesktopIds);

    /// <summary>Shows the docks (and desktop widgets) that may show now, and hides (and frees the space of) the others.</summary>
    public void RefreshShown()
    {
        foreach (var dock in Config.Docks)
            if (_windows.TryGetValue(dock.Id, out var window)) window.SetShown(ShowsNow(dock));
        foreach (var widget in Config.DesktopWidgets)
            if (_widgetWindows.TryGetValue(widget.Id, out var window)) window.SetShown(ShowsNow(widget.Pages, widget.VirtualDesktops));
        FollowTaskbar();
    }

    // ------------------------------------------------------------ widgets on the desktop

    private void Show(DesktopWidget widget)
    {
        var window = new DesktopWidgetWindow(this, widget);
        _widgetWindows[widget.Id] = window;
        window.SetShown(ShowsNow(widget.Pages, widget.VirtualDesktops));
    }

    /// <summary>A widget on the desktop: below <paramref name="near"/> (on its screen, the same size), or towards the main screen's top.</summary>
    public DesktopWidget AddDesktopWidget(WidgetKind kind, DesktopWidget? near = null)
    {
        var widget = new DesktopWidget
        {
            Widget = new WidgetSettings { Kind = kind },
            Monitor = near?.Monitor, X = near?.X ?? 0.5, Y = near is null ? 0.2 : Math.Min(1, near.Y + 0.12), Size = near?.Size ?? 64,
            Pages = near?.Pages?.ToList(), VirtualDesktops = near?.VirtualDesktops?.ToList(),
        };
        Config.DesktopWidgets.Add(widget);
        Save();
        Show(widget);
        DocksChanged?.Invoke();
        return widget;
    }

    /// <summary>The name of the desktop widgets' part in layout snapshots.</summary>
    public const string SnapshotPart = "desktopWidgets";

    /// <summary>The desktop widgets as a snapshot had them: these ones, where and as they were.</summary>
    public void RestoreDesktopWidgets(System.Text.Json.Nodes.JsonNode node)
    {
        if (DocksStore.WidgetsFrom(node) is not { } widgets) return;
        WidgetFlyout.CloseNow();
        foreach (var window in _widgetWindows.Values) window.Close();
        _widgetWindows.Clear();
        Config.DesktopWidgets = widgets;
        Save();
        foreach (var widget in widgets) Show(widget);
        DocksChanged?.Invoke();
    }

    public void RemoveDesktopWidget(DesktopWidget widget)
    {
        if (_widgetWindows.Remove(widget.Id, out var window)) window.Close();
        Config.DesktopWidgets.Remove(widget);
        Save();
        DocksChanged?.Invoke();
    }

    /// <summary>Dropped somewhere: kept there (shares of that screen's work area).</summary>
    public void MoveDesktopWidget(DesktopWidget widget, string? monitor, double x, double y)
    {
        (widget.Monitor, widget.X, widget.Y) = (monitor, x, y);
        Save();
    }

    public void SetDesktopWidgetSize(DesktopWidget widget, int size)
    {
        widget.Size = size;
        DesktopWidgetChanged(widget);
    }

    /// <summary>A desktop widget's options changed: kept, and the widget drawn again.</summary>
    public void DesktopWidgetChanged(DesktopWidget widget)
    {
        Save();
        if (_widgetWindows.TryGetValue(widget.Id, out var window)) window.Build();
    }

    /// <summary>Sets the pages and virtual desktops a desktop widget shows on (null or empty: all).</summary>
    public void SetShowOn(DesktopWidget widget, List<int>? pages, List<Guid>? virtualDesktops)
    {
        widget.Pages = pages is { Count: > 0 } ? pages.Distinct().Order().ToList() : null;
        widget.VirtualDesktops = virtualDesktops is { Count: > 0 } ? virtualDesktops.Distinct().ToList() : null;
        Save();
        RefreshShown();
    }

    /// <summary>Sets the pages and virtual desktops a dock shows on (null or empty: all).</summary>
    public void SetShowOn(DockSettings dock, List<int>? pages, List<Guid>? virtualDesktops)
    {
        dock.Pages = pages is { Count: > 0 } ? pages.Distinct().Order().ToList() : null;
        dock.VirtualDesktops = virtualDesktops is { Count: > 0 } ? virtualDesktops.Distinct().ToList() : null;
        Save();
        RefreshShown();
    }

    /// <summary>A gardens' page went: docks on it move to the page before it, as its gardens do.</summary>
    private void OnPageDeleted(int page)
    {
        var changed = false;
        foreach (var dock in Config.Docks.Where(d => d.Pages is not null))
        {
            dock.Pages = DesktopPages.AfterDelete(dock.Pages, page);
            changed = true;
        }
        foreach (var widget in Config.DesktopWidgets.Where(w => w.Pages is not null))
        {
            widget.Pages = DesktopPages.AfterDelete(widget.Pages, page);
            changed = true;
        }
        if (changed) Save();
    }

    private void ReadVirtualDesktops()
    {
        _virtualDesktop = VirtualDesktops.Current();
        _virtualDesktopIds = VirtualDesktops.List().Select(d => d.Id).ToList();
    }

    private void OnVirtualDesktopsChanged()
    {
        if (_desktopsWatcher is null) return; // stopped
        var before = (_virtualDesktop, string.Join(",", _virtualDesktopIds));
        ReadVirtualDesktops();
        if (before == (_virtualDesktop, string.Join(",", _virtualDesktopIds))) return;
        RefreshShown();
        RunningChanged(); // other windows are on this desktop
    }

    /// <summary>A dock where the user chose, with the look of the last one added (its colours, size, length, how it stays…) and nothing on it.</summary>
    public DockSettings AddDock(string? monitor, DockEdge edge, bool floating = false)
    {
        var number = 1;
        while (Config.Docks.Any(d => d.Name == Loc.Format("DockDefaultName", number))) number++;
        var dock = Like(Config.Docks.LastOrDefault(), monitor, edge, floating);
        dock.Name = Loc.Format("DockDefaultName", number);
        while (floating && dock.Y < 0.9 && Config.Docks.Any(d => d.Floating && d.Monitor == monitor && Math.Abs(d.X - dock.X) < 0.05 && Math.Abs(d.Y - dock.Y) < 0.05)) dock.Y += 0.1; // not on top of another
        Config.Docks.Add(dock);
        Save();
        FollowWindows(); // what it shows (running apps, the tray) started before it's made
        Show(dock);
        FollowFullScreen();
        DocksChanged?.Invoke();
        return dock;
    }

    /// <summary>
    /// A new dock like <paramref name="last"/> (none: as docks come), at a place of its own. Not its
    /// content (items, tabs, the open apps), the taskbar it hides, where it was dragged, or the only pages and desktops it shows on: those are
    /// that dock's, and the new one must be seen where it's added.
    /// </summary>
    internal static DockSettings Like(DockSettings? last, string? monitor, DockEdge edge, bool floating)
    {
        var dock = last is null
            ? new DockSettings { Corners = (int)Math.Round(Theme.Corners.Surface) }
            : System.Text.Json.JsonSerializer.Deserialize<DockSettings>(System.Text.Json.JsonSerializer.Serialize(last))!;
        dock.Id = Guid.NewGuid().ToString("N");
        (dock.Tabs, dock.ActiveTab) = ([new DockTab()], 0);
        (dock.RunningWindows, dock.HideTaskbar) = (DockWindows.None, false);
        (dock.Pages, dock.VirtualDesktops) = (null, null);
        (dock.Monitor, dock.Edge, dock.Floating) = (monitor, edge, floating);
        (dock.Along, dock.X, dock.Y) = (null, 0.5, 0.5);
        if (floating) dock.Movable = true; // in the middle of the screen: to be put somewhere
        return dock;
    }

    /// <summary>A new install's dock, before <see cref="Start"/> shows it. Nothing happens once docks have been kept (even if none are left).</summary>
    public void AddFirstDock()
    {
        if (Config.Docks.Count > 0 || File.Exists(_store.FilePath)) return;
        Config.Docks.Add(FirstDock(Loc.Format("DockDefaultName", 1)));
        Save();
    }

    /// <summary>
    /// Laid out as a taskbar: the start button, the open programs, and the notification area and
    /// the clock at the end. Its edge is kept clear, so maximized windows don't go under it; Windows' taskbar stays.
    /// </summary>
    internal static DockSettings FirstDock(string name)
    {
        var dock = new DockSettings
        {
            Name = name, Edge = DockEdge.Bottom, Mode = DockMode.Reserve, RunningWindows = DockWindows.ThisDesktop,
            Corners = (int)Math.Round(Theme.Corners.Surface),
        };
        dock.Items.Add(new DockItem { Kind = DockItemKind.Start });
        dock.Items.Add(new DockItem { Kind = DockItemKind.NotificationArea });
        dock.Items.Add(new DockItem { Kind = DockItemKind.Widget, Widget = new WidgetSettings { Kind = WidgetKind.Clock } });
        return dock;
    }

    /// <summary>
    /// A dock laid out as BeOS's and Haiku's Deskbar: upright at the top right, the start button
    /// (the leaf) on top, the clock under it, then the open apps, a row each, names beside icons.
    /// </summary>
    public DockSettings AddDeskbar()
    {
        var dock = Deskbar(Loc.Get("DockDeskbarName"));
        Config.Docks.Add(dock);
        Save();
        FollowWindows(); // it lists the open apps: they're followed from now on
        Show(dock);
        DocksChanged?.Invoke();
        return dock;
    }

    internal static DockSettings Deskbar(string name)
    {
        var dock = new DockSettings
        {
            Name = name, Edge = DockEdge.Right, Align = DockAlign.Start, Mode = DockMode.Float, IconSize = 16, ZoomPercent = 100,
            LabelsBeside = true, RunningWindows = DockWindows.ThisDesktop, CombineWindows = true, Corners = 0,
        };
        dock.Items.Add(new DockItem { Kind = DockItemKind.Start });
        dock.Items.Add(new DockItem { Kind = DockItemKind.Widget, Widget = new WidgetSettings { Kind = WidgetKind.Clock } });
        return dock;
    }

    public void RemoveDock(DockSettings dock)
    {
        if (_windows.Remove(dock.Id, out var window)) window.Close();
        Config.Docks.Remove(dock);
        Save();
        FollowWindows(); // the window tracker, the tray and the taskbar reports stop if no dock needs them now
        FollowTaskbar();
        FollowFullScreen();
        DocksChanged?.Invoke();
    }

    /// <summary>A dock's settings changed: saved, and its window updated.</summary>
    public void Changed(DockSettings dock)
    {
        Save();
        FollowWindows();
        FollowTaskbar(); // its screen, or whether it hides the taskbar, may have changed
        if (_windows.TryGetValue(dock.Id, out var window)) window.Refresh();
        FollowFullScreen(); // what it does then, or its screen, may have changed
        DockChanged?.Invoke(dock);
    }

    /// <summary>A tab's items in another order. <paramref name="keep"/> false: only shown (they're still being dragged), not saved.</summary>
    public void Reorder(DockSettings dock, DockTab tab, IReadOnlyList<DockItem> items, bool keep = true)
    {
        tab.Items.Clear();
        tab.Items.AddRange(items);
        if (keep) Changed(dock);
        else if (tab == dock.Current && _windows.TryGetValue(dock.Id, out var window)) window.Refresh();
    }

    public void ShowTab(DockSettings dock, DockTab tab) => SwitchTab(dock, dock.Tabs.IndexOf(tab));

    /// <summary>A dock in front of everything (a hidden one comes out) while its items are dragged in the settings, or its page in the welcome is open.</summary>
    public void BringForward(DockSettings dock, bool on)
    {
        if (_windows.TryGetValue(dock.Id, out var window)) window.BringForward(on);
    }

    /// <summary>Unlocks a dock's items, to drag them on the dock itself.</summary>
    public void Arrange(DockSettings dock)
    {
        if (_windows.TryGetValue(dock.Id, out var window)) window.Rearrange(true);
    }

    /// <summary>A dock was dragged somewhere: kept there.</summary>
    internal void MoveDock(DockSettings dock, string? monitor, DockSpot spot)
    {
        dock.Monitor = monitor;
        spot.ApplyTo(dock);
        Changed(dock);
        DocksChanged?.Invoke(); // the settings page says where it is
    }

    /// <summary>Which open windows a dock shows.</summary>
    public void SetRunningWindows(DockSettings dock, DockWindows which)
    {
        dock.RunningWindows = which;
        Changed(dock);
        DocksChanged?.Invoke(); // the settings page says which
    }

    /// <summary>The choices of <see cref="SetRunningWindows"/>, with their text's key, as the settings and the docks' menus list them.</summary>
    internal static readonly (string Key, DockWindows Which)[] RunningChoices =
    {
        ("DockRunningAll", DockWindows.All), ("DockRunningThisDesktop", DockWindows.ThisDesktop), ("DockRunningThisScreen", DockWindows.ThisScreen),
        ("DockRunningThisScreenAndDesktop", DockWindows.ThisScreenAndDesktop), ("DockRunningNone", DockWindows.None),
    };

    /// <summary>Whether a dock can be dragged (it shows a grip then).</summary>
    public void SetMovable(DockSettings dock, bool movable)
    {
        dock.Movable = movable;
        Changed(dock);
        DocksChanged?.Invoke();
    }

    /// <summary>Whether a dock fills its edge, as a taskbar does (a floating one goes to its edge for it).</summary>
    public void SetFullEdge(DockSettings dock, bool full)
    {
        dock.FullEdge = full;
        if (full) dock.Floating = false;
        Changed(dock);
        DocksChanged?.Invoke();
    }

    // ------------------------------------------------------------ brought forward while keys are held

    private GlobalHotkey? _bringForward;
    private System.Windows.Threading.DispatcherTimer? _held;

    /// <summary>False when the keys are set but Windows didn't give them (another program has them).</summary>
    public bool BringForwardWorks => _bringForward?.Working ?? string.IsNullOrWhiteSpace(Config.BringForwardKeys);

    public void SetBringForwardKeys(string? keys)
    {
        Config.BringForwardKeys = keys ?? "";
        Save();
        FollowBringForward(false);
    }

    /// <summary>Registers the keys; <paramref name="pause"/> lets go of them while a shortcut is being typed in.</summary>
    public void FollowBringForward(bool pause)
    {
        EndBringForward();
        _bringForward?.Dispose();
        _bringForward = null;
        if (pause || GlobalHotkey.Parse(Config.BringForwardKeys) is not { } keys) return;
        _bringForward = new GlobalHotkey(Config.BringForwardKeys, () => BringForward((int)keys.Key), "bringing the docks forward");
    }

    /// <summary>Every dock in front until the key goes up. Windows only tells of the press, so the key is looked at meanwhile.</summary>
    private void BringForward(int key)
    {
        if (_held is not null) return;
        foreach (var window in _windows.Values) window.BringForward(true);
        _held = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        _held.Tick += (_, _) =>
        {
            if (!NativeMethods.IsKeyDown(key)) EndBringForward();
        };
        _held.Start();
    }

    private void EndBringForward()
    {
        if (_held is null) return;
        _held.Stop();
        _held = null;
        foreach (var window in _windows.Values) window.BringForward(false);
    }

    // ------------------------------------------------------------ open windows

    /// <summary>Follows open windows while some dock shows them; stops (and forgets them) otherwise.</summary>
    private void FollowWindows()
    {
        var needed = Config.Docks.Any(d => d.RunningWindows != DockWindows.None);
        if (needed && _tracker is null)
        {
            try
            {
                _tracker = new WindowTracker();
            }
            catch (Exception ex)
            {
                Log.Error("Following open windows for the docks failed", ex);
                return;
            }
            _tracker.Added += OnWindowChanged;
            _tracker.Changed += OnWindowChanged;
            _tracker.Removed += OnWindowChanged;
            _tracker.ForegroundChanged += OnForegroundChanged;
            WindowGroupInfo.Changed += RunningChanged; // a window group's windows are one button
            _running.Activated(_tracker.Foreground);
            RunningChanged(); // the windows open already
        }
        else if (!needed && _tracker is not null)
        {
            WindowGroupInfo.Changed -= RunningChanged;
            _tracker.Dispose();
            _tracker = null;
        }
        if (_tracker is not null)
            _tracker.FollowScreens = Config.Docks.Any(d => d.RunningWindows is DockWindows.ThisScreen or DockWindows.ThisScreenAndDesktop)
                && DisplaySetup.Current().Monitors.Count > 1;
        FollowReports(needed && Config.AppReports);
        FollowTray();
    }

    // ------------------------------------------------------------ the notification area

    private TrayService? _tray;

    /// <summary>Programs' notification-area icons, while some dock shows them.</summary>
    public TrayService? Tray => _tray;

    /// <summary>The icons, their places or their order changed.</summary>
    public event Action? TrayChanged;

    /// <summary>Receives programs' icons while some dock has a notification area; stops otherwise.</summary>
    private void FollowTray()
    {
        var needed = Config.Docks.Any(d => d.Tabs.Any(t => t.Items.Any(i => i.Kind == DockItemKind.NotificationArea)));
        if (needed && _tray is null)
        {
            try
            {
                _tray = new TrayService();
                if (!_tray.Running)
                {
                    _tray.Dispose();
                    _tray = null;
                    return;
                }
                _tray.IconRect = key => _trayRects.TryGetValue(key, out var r) ? r : null;
                _tray.Changed += () => TrayChanged?.Invoke();
                _tray.Balloon += Views.BalloonToast.Show; // only without Explorer, which shows them itself
            }
            catch (Exception ex)
            {
                Log.Error("HUMA's notification area couldn't start", ex);
                _tray = null;
            }
        }
        else if (!needed && _tray is not null)
        {
            _tray.Dispose();
            _tray = null;
            _trayRects.Clear();
            TrayChanged?.Invoke();
        }
    }

    /// <summary>Where docks show icons now (screen pixels), for programs that ask: read on the tray's thread.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, NativeMethods.RECT> _trayRects = new();

    /// <summary>A dock shows an icon there now (null: not any more).</summary>
    public void TrayIconAt(string key, NativeMethods.RECT? rect)
    {
        if (rect is { } r) _trayRects[key] = r;
        else _trayRects.TryRemove(key, out _);
    }

    /// <summary>Where an icon goes: as set, else the overflow.</summary>
    public TrayPlace PlaceOf(NotificationIcon icon) => TrayLayout.PlaceOf(Config.TrayIcons, icon.Identity);

    /// <summary>The icons that go <paramref name="place"/>: shown ones in their set order, then the rest as they came.</summary>
    public IReadOnlyList<NotificationIcon> TrayIcons(TrayPlace place)
    {
        return _tray is null ? Array.Empty<NotificationIcon>() : TrayLayout.Arrange(_tray.Icons, Config.TrayIcons, place);
    }

    /// <summary>Puts an icon on docks, in the overflow, or nowhere.</summary>
    public void SetTrayPlace(NotificationIcon icon, TrayPlace place)
    {
        var setting = TraySetting(icon);
        setting.Place = place;
        if (place == TrayPlace.Shown)
        {
            // Newly shown icons go last among the shown ones.
            Config.TrayIcons.Remove(setting);
            Config.TrayIcons.Add(setting);
        }
        Save();
        TrayChanged?.Invoke();
    }

    /// <summary>An icon dragged onto a dock: shown there, at <paramref name="index"/> among the shown ones.</summary>
    public void ShowTrayIconAt(NotificationIcon icon, int index)
    {
        var shown = TrayIcons(TrayPlace.Shown);
        foreach (var each in shown) TraySetting(each);
        TraySetting(icon);
        Config.TrayIcons = TrayLayout.ShowAt(Config.TrayIcons, shown.Select(i => i.Identity).ToList(), icon.Identity, index);
        Save();
        TrayChanged?.Invoke();
    }

    /// <summary>The icon a program has in the tray now with this identity (what a drag carries).</summary>
    public NotificationIcon? TrayIconOf(string identity) => _tray?.Icons.FirstOrDefault(i => i.Identity == identity);

    /// <summary>Moves a shown icon one place earlier (-1) or later (+1) among the shown ones.</summary>
    public void MoveTrayIcon(NotificationIcon icon, int by)
    {
        var shown = TrayIcons(TrayPlace.Shown);
        foreach (var each in shown) TraySetting(each); // every shown icon has its setting (and name)
        Config.TrayIcons = TrayLayout.Move(Config.TrayIcons, shown.Select(i => i.Identity).ToList(), icon.Identity, by);
        Save();
        TrayChanged?.Invoke();
    }

    private TrayIconSetting TraySetting(NotificationIcon icon)
    {
        var setting = Config.TrayIcons.FirstOrDefault(s => s.Identity == icon.Identity);
        if (setting is null)
        {
            setting = new TrayIconSetting { Identity = icon.Identity, Place = TrayPlace.Overflow };
            Config.TrayIcons.Add(setting);
        }
        setting.Name = TrayName(icon);
        return setting;
    }

    /// <summary>What to call an icon: its program's name, else its tip.</summary>
    public static string TrayName(NotificationIcon icon) =>
        icon.Program is { } program ? WindowApps.Name(null, program) : icon.Tip;

    /// <summary>Receives programs' progress and badges while some dock shows windows and they're wanted.</summary>
    private void FollowReports(bool needed)
    {
        if (needed && _reports is null)
        {
            try
            {
                _reports = new TaskbarReports();
                _reports.Changed += _ => ReportsChanged();
            }
            catch (Exception ex)
            {
                Log.Error("Receiving programs' progress and badges failed", ex);
            }
        }
        else if (!needed && _reports is not null)
        {
            _reports.Dispose();
            _reports = null;
            ReportsChanged(); // what was shown goes
        }
    }

    /// <summary>Programs' progress and badges for docks, when wanted.</summary>
    public TaskbarReports? Reports => _reports;

    /// <summary>Shows programs' progress and badges on docks, or stops.</summary>
    public void SetAppReports(bool on)
    {
        Config.AppReports = on;
        Save();
        FollowWindows();
    }

    /// <summary>Progress can change many times a second: docks update once per burst.</summary>
    private void ReportsChanged()
    {
        if (_reportsPending || Application.Current is not { } app) return;
        _reportsPending = true;
        app.Dispatcher.InvokeAsync(() =>
        {
            _reportsPending = false;
            foreach (var window in _windows.Values) window.RefreshReports();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnWindowChanged(TrackedWindow window) => RunningChanged();

    private void OnForegroundChanged(IntPtr window)
    {
        _running.Activated(window);
        RunningChanged();
    }

    /// <summary>Docks showing windows update once the burst of changes is over (one update for many events).</summary>
    private void RunningChanged()
    {
        if (_runningPending || _tracker is null || Application.Current is not { } app) return;
        _runningPending = true;
        app.Dispatcher.InvokeAsync(() =>
        {
            _runningPending = false;
            foreach (var dock in Config.Docks.Where(d => d.RunningWindows != DockWindows.None))
                if (_windows.TryGetValue(dock.Id, out var window)) window.RefreshRunning();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// The window in front now, asked of Windows: its foreground events can come late, or not at
    /// all (seen when a window is brought forward by another program). Docks never take the front.
    /// </summary>
    public IntPtr Foreground => NativeMethods.GetForegroundWindow();

    /// <summary>The open windows a dock shows, grouped by app.</summary>
    public IReadOnlyList<RunningGroup> Running(DockSettings dock, string dockScreen)
    {
        if (_tracker is null || dock.RunningWindows == DockWindows.None) return Array.Empty<RunningGroup>();
        var screens = new Dictionary<IntPtr, string?>();
        string? ScreenOf(IntPtr monitor) => screens.TryGetValue(monitor, out var known) ? known : screens[monitor] = DisplaySetup.DeviceOf(monitor);
        return _running.Groups(_tracker.Windows, w =>
            RunningApps.Shows(dock.RunningWindows, w, dockScreen, ScreenOf(w.Monitor), _virtualDesktop));
    }

    private readonly Dictionary<string, AppKey?> _appKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The app a pinned item starts (its open windows are shown on it): a program, a shortcut to
    /// one (with the app ID it may set), or a registered app; null for anything else. Read once per target.
    /// </summary>
    public AppKey? AppKeyOf(DockItem item)
    {
        if (item.Action is not { Kind: HumaActionKind.Open or HumaActionKind.Run } action || string.IsNullOrWhiteSpace(action.Target)) return null;
        var target = Environment.ExpandEnvironmentVariables(action.Target.Trim('"'));
        if (_appKeys.TryGetValue(target, out var known)) return known;
        AppKey? key = null;
        try { key = AppKeyFor(target); }
        catch (Exception) { /* not a path */ }
        return _appKeys[target] = key;
    }

    /// <summary>The app a target starts (see <see cref="AppKeyOf"/>); shortcuts are read from the disk.</summary>
    internal static AppKey? AppKeyFor(string target, Func<string, (string? AppId, string? Target)>? readShortcut = null)
    {
        const string Apps = @"shell:AppsFolder\";
        if (target.StartsWith(Apps, StringComparison.OrdinalIgnoreCase)) return new AppKey(target[Apps.Length..], null);
        var extension = Path.GetExtension(target).ToLowerInvariant();
        if (extension == ".exe") return new AppKey(null, Path.GetFullPath(target));
        if (extension != ".lnk") return null;
        var (appId, linked) = (readShortcut ?? WindowApps.Shortcut)(target);
        if (appId is not null) return new AppKey(appId, null);
        return linked is not null && Path.GetExtension(linked).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? new AppKey(null, linked) : null;
    }

    /// <summary>
    /// Pins an open app to the dock at <paramref name="index"/> (-1: the end): by its app ID if
    /// Windows knows the app by it (store apps and the like), otherwise by its program.
    /// </summary>
    public void Pin(DockSettings dock, RunningGroup group, int index = -1)
    {
        var first = group.First;
        var target = WindowApps.StartTarget(first.AppId, first.ProgramPath);
        if (target is null) return;
        // Store apps are pinned by ID: their name is kept, as the ID says nothing.
        var action = new HumaAction
        {
            Kind = HumaActionKind.Open, Target = target,
            Title = target != first.ProgramPath ? WindowApps.Name(first.AppId, first.ProgramPath) : null,
        };
        if (index < 0 || index > dock.Items.Count) index = dock.Items.Count;
        dock.Items.Insert(index, new DockItem { Action = action });
        Changed(dock);
    }

    /// <summary>
    /// Starts another window of an open app (middle-click or Shift+click, as on the taskbar);
    /// <paramref name="elevated"/>: as administrator (Ctrl+Shift+click).
    /// </summary>
    public static void NewWindow(RunningGroup group, bool elevated = false)
    {
        if (WindowApps.StartTarget(group.First.AppId, group.First.ProgramPath) is not { } target) return;
        try
        {
            if (elevated) Launch.OpenElevated(target);
            else Launch.Open(target);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user said no when Windows asked.
        }
        catch (Exception ex)
        {
            Log.Error($"Starting another window of {target} failed", ex);
        }
    }

    /// <summary>
    /// A file from an app's recent ones, opened with that app: its program, unless the app is a
    /// packaged one or Explorer, which open what they're given their own way.
    /// </summary>
    public static void OpenRecent(string path, string? appId, string? program)
    {
        try
        {
            var packaged = appId is not null && appId.Contains('!');
            if (!packaged && program is not null && File.Exists(program) && !WindowApps.IsHost(program))
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program) { ArgumentList = { path }, UseShellExecute = false })) { }
            else Launch.Open(path);
        }
        catch (Exception ex)
        {
            Log.Error($"Opening {path} failed", ex);
        }
    }

    /// <summary>
    /// A group clicked: its only window minimized if it's in front; otherwise the next of its
    /// windows (or the one used last) brought forward.
    /// </summary>
    public void Activate(RunningGroup group)
    {
        // Windows closed since the dock last updated are left out.
        if (group.Windows.Where(w => NativeMethods.IsWindow(w.Handle)).ToList() is not { Count: > 0 } open) return;
        group = group with { Windows = open };
        var foreground = Foreground;
        _running.Activated(foreground);
        if (group.Windows.Count == 1 && group.First.Handle == foreground && !group.First.Minimized)
            WindowApps.Minimize(group.First.Handle);
        else
            WindowApps.Activate(_running.Next(group, foreground).Handle);
    }

    /// <summary>Brings the app's window forward, unless one of its windows is in front already (something dragged rests on it).</summary>
    public void BringForward(RunningGroup group)
    {
        if (group.Windows.Where(w => NativeMethods.IsWindow(w.Handle)).ToList() is not { Count: > 0 } open) return;
        var foreground = Foreground;
        if (open.Any(w => w.Handle == foreground)) return;
        _running.Activated(foreground);
        WindowApps.Activate(_running.Next(group with { Windows = open }, foreground).Handle);
    }

    /// <summary>Adds files, folders or programs (dropped or picked) at <paramref name="index"/> (-1: the end).</summary>
    public void AddItems(DockSettings dock, IEnumerable<string> paths, int index = -1)
    {
        var items = paths.Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new DockItem { Action = new HumaAction { Kind = HumaActionKind.Open, Target = p } })
            .ToList();
        if (items.Count == 0) return;
        if (index < 0 || index > dock.Items.Count) index = dock.Items.Count;
        dock.Items.InsertRange(index, items);
        Changed(dock);
    }

    /// <summary>Adds an action made in the action editor, at the end.</summary>
    public void AddAction(DockSettings dock, HumaAction action)
    {
        dock.Items.Add(new DockItem { Action = action });
        Changed(dock);
    }

    /// <summary>
    /// For <see cref="ShellPanels.AddToDock"/>: a button for the action on the first dock, before the
    /// notification area (or Show desktop), where the taskbar has such buttons. Nothing is added if a
    /// dock has it already, on any tab. False: there is no dock.
    /// </summary>
    internal bool AddButton(HumaAction action)
    {
        if (Config.Docks.Count == 0) return false;
        if (Config.Docks.SelectMany(d => d.Tabs).SelectMany(t => t.Items)
            .Any(i => i.Action is { } has && has.Kind == action.Kind && has.Target.Equals(action.Target, StringComparison.OrdinalIgnoreCase))) return true;
        var dock = Config.Docks[0];
        var end = dock.Items.FindIndex(i => i.Kind is DockItemKind.NotificationArea or DockItemKind.ShowDesktop);
        dock.Items.Insert(end >= 0 ? end : dock.Items.Count, new DockItem { Action = action });
        Changed(dock);
        return true;
    }

    /// <summary>
    /// For <see cref="ShellPanels.AddWidgetToDock"/>: a widget on the first dock, right after its start
    /// button (first, if it has none). Nothing is added if a dock has one already, on any tab. False: there is no dock.
    /// </summary>
    internal bool AddWidgetByStart(WidgetKind kind)
    {
        if (Config.Docks.Count == 0) return false;
        if (Config.Docks.SelectMany(d => d.Tabs).SelectMany(t => t.Items).Any(i => i.Kind == DockItemKind.Widget && i.Widget?.Kind == kind)) return true;
        var dock = Config.Docks[0];
        var items = (dock.Tabs.FirstOrDefault(t => t.Items.Any(i => i.Kind == DockItemKind.Start)) ?? dock.Tabs[dock.ActiveTab]).Items;
        items.Insert(items.FindIndex(i => i.Kind == DockItemKind.Start) + 1, new DockItem { Kind = DockItemKind.Widget, Widget = new WidgetSettings { Kind = kind } });
        Changed(dock);
        return true;
    }

    public void UpdateAction(DockSettings dock, DockItem item, HumaAction action)
    {
        item.Action = action;
        Changed(dock);
    }

    public void SetFolderView(DockSettings dock, DockItem item, DockFolderView view)
    {
        item.FolderView = view;
        Changed(dock);
    }

    /// <summary>
    /// Moves an item of <paramref name="from"/>'s tab shown now to <paramref name="to"/>'s, at
    /// <paramref name="at"/> (-1: the end). The same dock: the items are reordered.
    /// </summary>
    public void MoveItem(DockSettings from, int index, DockSettings to, int at = -1)
    {
        if (index < 0 || index >= from.Items.Count) return;
        var item = from.Items[index];
        from.Items.RemoveAt(index);
        if (from == to && at > index) at--;
        if (at < 0 || at > to.Items.Count) at = to.Items.Count;
        to.Items.Insert(at, item);
        if (from != to) Changed(from);
        Changed(to);
    }

    /// <summary>File types that are programs: files dropped on such an item are opened with it.</summary>
    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".bat", ".cmd", ".com", ".appref-ms" };

    /// <summary>Whether files dropped on this item open with it (it's a program).</summary>
    public static bool OpensFiles(DockItem item) =>
        item.Action is { Kind: HumaActionKind.Open or HumaActionKind.Run } action && Programs.Contains(Path.GetExtension(action.Target));

    /// <summary>
    /// A path as one argument: in quotes, with the backslashes before the closing quote doubled (a
    /// drive's root, C:\, would otherwise escape it and run into the next argument). Paths can't hold quotes.
    /// </summary>
    internal static string Quote(string path) =>
        "\"" + path + new string('\\', path.Length - path.TrimEnd('\\').Length) + "\"";

    /// <summary>What opening <paramref name="files"/> with a program item runs: the program, its own arguments, then the files.</summary>
    public static HumaAction OpenWith(DockItem item, IEnumerable<string> files)
    {
        var action = item.Action!;
        var quoted = string.Join(" ", files.Select(Quote));
        return new HumaAction
        {
            Kind = HumaActionKind.Run, Target = action.Target, WorkingFolder = action.WorkingFolder,
            Arguments = string.IsNullOrWhiteSpace(action.Arguments) ? quoted : action.Arguments + " " + quoted,
        };
    }

    /// <summary>What the start button does: opens Windows' Start, as the Windows key does.</summary>
    /// <summary>HUMA's Start menu's command (offered while its module is on).</summary>
    internal const string StartCommand = "magicstart.Open";

    /// <summary>HUMA's Win+X menu's command (offered while Start's module is on and its setting is).</summary>
    internal const string QuickLinksCommand = "magicstart.quicklinks";

    /// <summary>What the start button does: opens HUMA's Start if it's on, Windows' otherwise.</summary>
    public static HumaAction StartAction() => HumaActions.Offers(StartCommand)
        ? new() { Kind = HumaActionKind.Command, Target = StartCommand, Title = Loc.Get("DockStart") }
        : new() { Kind = HumaActionKind.Keys, Target = "Win", Title = Loc.Get("DockStart") };

    /// <summary>
    /// For <see cref="HumaActions.FindButton"/>: a shown button that runs the command (for Start, a start
    /// button), the one on the screen the user works on (the window in front's) first, then the main screen's.
    /// </summary>
    private ActionOrigin? FindButton(string command)
    {
        var start = command.Equals(StartCommand, StringComparison.OrdinalIgnoreCase);
        var buttons = _windows.Values.Select(w => start ? w.StartButton() : w.CommandButton(command)).OfType<ActionOrigin>().ToList();
        if (buttons.Count == 0) return null;
        var setup = DisplaySetup.Current();
        NativeMethods.GetWindowRect(NativeMethods.GetForegroundWindow(), out var front);
        var screen = setup.FromRect(front).Device;
        string DeviceAt(Rect r) => setup.FromRect(new NativeMethods.RECT { Left = (int)r.Left, Top = (int)r.Top, Right = (int)r.Right, Bottom = (int)r.Bottom }).Device;
        return buttons.OrderBy(b => DeviceAt(b.Bounds) == screen ? 0 : DeviceAt(b.Bounds) == setup.Primary.Device ? 1 : 2).First();
    }

    /// <summary>The taskbar's own buttons a dock can have (besides Start), with the keys that do what they do and their symbols.</summary>
    public static readonly IReadOnlyList<(DockItemKind Kind, string Keys, string Name, string Glyph)> TaskbarButtons = new[]
    {
        (DockItemKind.Search, "Win+S", "DockSearch", "\uE721"),
        (DockItemKind.TaskView, "Win+Tab", "DockTaskView", "\uE7C4"),
        (DockItemKind.Widgets, "Win+W", "DockWidgets", "\uECA5"),
        (DockItemKind.ShowDesktop, "Win+D", "DockShowDesktop", "\uE7F4"),
    };

    /// <summary>What a built-in item (Start, the taskbar's buttons) does; null for the others.</summary>
    public static HumaAction? BuiltInAction(DockItemKind kind) =>
        kind == DockItemKind.Start ? StartAction()
        : TaskbarButtons.FirstOrDefault(b => b.Kind == kind) is { Keys: not null } b
            ? new HumaAction { Kind = HumaActionKind.Keys, Target = b.Keys, Title = Loc.Get(b.Name) }
            : null;

    /// <summary>A start button, first on the dock (where Start usually is).</summary>
    public void AddStart(DockSettings dock)
    {
        dock.Items.Insert(0, new DockItem { Kind = DockItemKind.Start });
        Changed(dock);
    }

    /// <summary>
    /// One of the taskbar's buttons, where the taskbar has it: Show desktop at the end, the others
    /// after the start button (or first).
    /// </summary>
    public void AddTaskbarButton(DockSettings dock, DockItemKind kind)
    {
        var item = new DockItem { Kind = kind };
        if (kind == DockItemKind.ShowDesktop) dock.Items.Add(item);
        else if (kind == DockItemKind.NotificationArea)
        {
            // At the end, as on the taskbar, before Show desktop if it's there.
            var desktop = dock.Items.FindIndex(i => i.Kind == DockItemKind.ShowDesktop);
            dock.Items.Insert(desktop >= 0 ? desktop : dock.Items.Count, item);
        }
        else
        {
            // After Start and the taskbar buttons already there, in the taskbar's order.
            var order = TaskbarButtons.Select(b => b.Kind).ToList();
            var index = 0;
            while (index < dock.Items.Count && (dock.Items[index].Kind == DockItemKind.Start
                || (order.IndexOf(dock.Items[index].Kind) is var at and >= 0 && at < order.IndexOf(kind)))) index++;
            dock.Items.Insert(index, item);
        }
        Changed(dock);
    }

    /// <summary>A widget, at the end as the taskbar's clock is (before Show desktop if it's there).</summary>
    public void AddWidget(DockSettings dock, WidgetKind kind)
    {
        var desktop = dock.Items.FindIndex(i => i.Kind == DockItemKind.ShowDesktop);
        dock.Items.Insert(desktop >= 0 ? desktop : dock.Items.Count, new DockItem { Kind = DockItemKind.Widget, Widget = new WidgetSettings { Kind = kind } });
        Changed(dock);
    }

    private static bool IsClock(DockItem item) => item is { Kind: DockItemKind.Widget, Widget.Kind: WidgetKind.Clock };

    /// <summary>Whether a dock has a clock, on any of its tabs.</summary>
    internal static bool HasClock(DockSettings dock) => dock.Tabs.Any(t => t.Items.Any(IsClock));

    /// <summary>The clock put on a dock (on the tab shown), or taken off it: a tick in its menu and its settings.</summary>
    public void SetClock(DockSettings dock, bool shown)
    {
        if (HasClock(dock) == shown) return;
        if (shown) AddWidget(dock, WidgetKind.Clock);
        else
        {
            foreach (var tab in dock.Tabs) tab.Items.RemoveAll(IsClock);
            Changed(dock);
        }
        DocksChanged?.Invoke(); // the settings page has its tick
    }

    public void AddSeparator(DockSettings dock)
    {
        dock.Items.Add(new DockItem { Kind = DockItemKind.Separator });
        Changed(dock);
    }

    public void RemoveItem(DockSettings dock, DockItem item)
    {
        dock.Items.Remove(item);
        Changed(dock);
        if (IsClock(item)) DocksChanged?.Invoke(); // the settings page has its tick
    }

    // ------------------------------------------------------------ searches

    /// <summary>
    /// For HUMA's searches (Start, the Command Palette): each tab of the docks shown now (to switch
    /// to), and each widget in them or on the desktop (to open its flyout).
    /// </summary>
    private IEnumerable<HumaFind> SearchEntries()
    {
        foreach (var dock in Config.Docks)
        {
            if (!_windows.ContainsKey(dock.Id) || !ShowsNow(dock)) continue;
            var dockName = string.IsNullOrWhiteSpace(dock.Name) ? Loc.Get("DockPageTitle") : dock.Name;
            for (var t = 0; t < dock.Tabs.Count; t++)
            {
                var tab = t;
                var where = dock.Tabs.Count > 1 ? $"{dockName} › {TabName(dock, t)}" : dockName;
                if (dock.Tabs.Count > 1 && t != dock.ActiveTab)
                    yield return new HumaFind($"dock:{dock.Id}:tab:{t}", Loc.Format("DockFindTab", TabName(dock, t)), dockName, "", "dock",
                        () => SwitchTab(dock, tab));
                foreach (var item in dock.Tabs[t].Items)
                {
                    if (item.Kind != DockItemKind.Widget || item.Widget is null) continue;
                    var widget = item;
                    yield return new HumaFind($"widget:{dock.Id}:{t}:{dock.Tabs[t].Items.IndexOf(item)}", Widget.KindName(item.Widget.Kind), where, "", "widget",
                        () => OpenWidget(dock, tab, widget));
                }
            }
        }
        foreach (var widget in Config.DesktopWidgets)
        {
            if (!_widgetWindows.TryGetValue(widget.Id, out var window) || !ShowsNow(widget.Pages, widget.VirtualDesktops)) continue;
            yield return new HumaFind($"widget:desktop:{widget.Id}", Widget.KindName(widget.Widget.Kind), Loc.Get("DockFindOnDesktop"), "", "widget", window.OpenWidget);
        }
    }

    /// <summary>A widget's flyout, its tab shown first (the dock made again for it, so after that).</summary>
    private void OpenWidget(DockSettings dock, int tab, DockItem item)
    {
        SwitchTab(dock, tab);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (_windows.TryGetValue(dock.Id, out var window)) window.OpenWidget(item);
        });
    }

    // ------------------------------------------------------------ tabs

    public DockSettings? Find(string id) => Config.Docks.Find(d => d.Id == id);

    /// <summary>The name a tab shows: its own, or "Tab 2".</summary>
    public static string TabName(DockSettings dock, int index) =>
        string.IsNullOrWhiteSpace(dock.Tabs[index].Name) ? Loc.Format("DockTabName", index + 1) : dock.Tabs[index].Name;

    /// <summary>A new, empty tab at the end, shown at once.</summary>
    public void AddTab(DockSettings dock)
    {
        dock.Tabs.Add(new DockTab());
        dock.ActiveTab = dock.Tabs.Count - 1;
        Changed(dock);
    }

    public void SwitchTab(DockSettings dock, int index)
    {
        if (index < 0 || index >= dock.Tabs.Count || index == dock.ActiveTab) return;
        dock.ActiveTab = index;
        Changed(dock);
    }

    public void RenameTab(DockSettings dock, int index, string name)
    {
        dock.Tabs[index].Name = name.Trim();
        Changed(dock);
    }

    /// <summary>The tab a deleted tab's items move to: the one before it (the next one, for the first).</summary>
    public static int MergeTarget(int index) => index == 0 ? 1 : index - 1;

    /// <summary>
    /// Deletes a tab. Its items move to the tab <paramref name="moveTo"/> (an index before the
    /// deletion), or go with it when null. The last tab can't be deleted.
    /// </summary>
    public void DeleteTab(DockSettings dock, int index, int? moveTo)
    {
        if (dock.Tabs.Count < 2 || index < 0 || index >= dock.Tabs.Count) return;
        var into = moveTo is { } m && m != index && m >= 0 && m < dock.Tabs.Count ? dock.Tabs[m] : null;
        into?.Items.AddRange(dock.Tabs[index].Items);
        var shown = into ?? dock.Tabs[MergeTarget(index)];
        dock.Tabs.RemoveAt(index);
        dock.ActiveTab = dock.Tabs.IndexOf(shown);
        Changed(dock);
    }

    /// <summary>A tab's color (null: the dock's background).</summary>
    public void SetTabColor(DockSettings dock, int index, string? color)
    {
        if (index < 0 || index >= dock.Tabs.Count) return;
        dock.Tabs[index].Color = string.IsNullOrWhiteSpace(color) ? null : color;
        Changed(dock);
    }

    /// <summary>
    /// Moves a tab, with its items, to <paramref name="to"/> at <paramref name="at"/> (-1: the end),
    /// and shows it there. The same dock: the tabs are reordered. A dock left without tabs gets an
    /// empty one.
    /// </summary>
    public void MoveTab(DockSettings from, int index, DockSettings to, int at = -1)
    {
        if (index < 0 || index >= from.Tabs.Count) return;
        var tab = from.Tabs[index];
        from.Tabs.RemoveAt(index);
        if (from == to && at > index) at--;
        if (at < 0 || at > to.Tabs.Count) at = to.Tabs.Count;
        to.Tabs.Insert(at, tab);
        to.ActiveTab = at;
        if (from != to)
        {
            if (from.Tabs.Count == 0) from.Tabs.Add(new DockTab());
            from.ActiveTab = Math.Clamp(from.ActiveTab > index ? from.ActiveTab - 1 : from.ActiveTab, 0, from.Tabs.Count - 1);
            Changed(from);
        }
        Changed(to);
    }

    /// <summary>The folder an item's file is in, with the file selected.</summary>
    public static void OpenLocation(DockItem item)
    {
        if (item.Action?.Target is { } path && (File.Exists(path) || Directory.Exists(path)))
            Launch.Explorer($"/select,\"{path}\"");
    }

    private void Save() => _store.Save(Config);

    /// <summary>A widget's state changed (a note, a timer): saved, nothing built again.</summary>
    public void KeepWidgets() => Save();

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            FollowTaskbar(); // a dock's screen may have come or gone
            FollowWindows();
            _tracker?.Refresh(); // the windows are on other screens now
            PlaceAll();
            RunningChanged();
        });

    /// <summary>Every dock in the theme's colours and corners again (its tabs without their own colours).</summary>
    public void FollowTheme()
    {
        foreach (var dock in Config.Docks)
        {
            dock.Background = dock.BorderColor = dock.TextColor = "auto";
            dock.Corners = (int)Math.Round(Theme.Corners.Surface);
            foreach (var tab in dock.Tabs) tab.Color = null;
        }
        Save();
        RefreshAll();
    }

    private void RefreshAll()
    {
        foreach (var window in _windows.Values) window.Refresh();
        foreach (var window in _widgetWindows.Values) window.Build();
    }

    private void PlaceAll()
    {
        foreach (var window in _windows.Values) window.Place();
        foreach (var window in _widgetWindows.Values) window.Place();
    }

    public void Dispose()
    {
        if (HumaActions.FindButton == FindButton) HumaActions.FindButton = null;
        if (ShellPanels.AddToDock == AddButton) ShellPanels.AddToDock = null;
        if (ShellPanels.AddWidgetToDock == AddWidgetByStart) ShellPanels.AddWidgetToDock = null;
        HumaSearch.RemoveSource("magicdocks");
        SnapshotParts.Unregister(SnapshotPart);
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        Theme.Changed -= RefreshAll;
        DesktopPages.Changed -= RefreshShown;
        DesktopPages.Deleted -= OnPageDeleted;
        _desktopsWatcher?.Dispose();
        _desktopsWatcher = null;
        WindowGroupInfo.Changed -= RunningChanged;
        _tracker?.Dispose();
        _tracker = null;
        _reports?.Dispose();
        _reports = null;
        _tray?.Dispose();
        _tray = null;
        _winKeys?.Dispose();
        _winKeys = null;
        FollowBringForward(true);
        _fullScreen?.Stop();
        _taskbar?.Dispose(); // the taskbar back before the docks go
        _taskbar = null;
        foreach (var window in _windows.Values) window.Close();
        _windows.Clear();
        foreach (var window in _widgetWindows.Values) window.Close();
        _widgetWindows.Clear();
        foreach (var band in _bands.Values) band.Dispose();
        _bands.Clear();
    }
}
