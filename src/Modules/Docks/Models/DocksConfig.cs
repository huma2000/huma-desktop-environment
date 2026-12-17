using System.Text.Json.Serialization;
using Huma.Core.Widgets;

namespace Docks.Models;

/// <summary>Everything the Docks module keeps (docks.json in %APPDATA%\HUMA\Docks).</summary>
public sealed class DocksConfig
{
    public List<DockSettings> Docks { get; set; } = new();

    /// <summary>
    /// Programs' progress and badges shown on docks' open windows: HUMA receives what programs tell
    /// Explorer's taskbar, and passes it on. Off unless chosen (see <c>TaskbarReports</c>).
    /// </summary>
    public bool AppReports { get; set; }

    /// <summary>
    /// Where notification-area icons go, by their identity (see <c>NotificationIcon.Identity</c>);
    /// shown ones in this order. Icons not listed go to the overflow, as on Windows' taskbar.
    /// </summary>
    public List<TrayIconSetting> TrayIcons { get; set; } = new();

    /// <summary>The keys that bring every dock to the front while they're held ("" for none).</summary>
    public string BringForwardKeys { get; set; } = "Win+Alt+C";

    /// <summary>Widgets on their own on the desktop (each in a small window of its own).</summary>
    public List<DesktopWidget> DesktopWidgets { get; set; } = new();

    /// <summary>The Windows build on which hiding the taskbar didn't hold: not tried again until Windows updates.</summary>
    public string? TaskbarFailedBuild { get; set; }
}

/// <summary>A widget on its own on the desktop, below windows: which one, where and how big.</summary>
public sealed class DesktopWidget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public WidgetSettings Widget { get; set; } = new();

    /// <summary>The screen's device name; null or not connected: the main screen.</summary>
    public string? Monitor { get; set; }

    /// <summary>Where on the screen's work area, from its left (0) to its right (1): kept when the resolution changes.</summary>
    public double X { get; set; } = 0.5;

    /// <summary>From the top (0) to the bottom (1).</summary>
    public double Y { get; set; } = 0.2;

    /// <summary>How big, in device-independent pixels (as a dock's icon size): 40, 64 or 96.</summary>
    public int Size { get; set; } = 64;

    /// <summary>Shown only on these desktop pages (the gardens' pages). Null: on every page.</summary>
    public List<int>? Pages { get; set; }

    /// <summary>Shown only on these virtual desktops. Null: on all of them.</summary>
    public List<Guid>? VirtualDesktops { get; set; }

    public static readonly int[] Sizes = { 40, 64, 96 };
}

/// <summary>Where a notification-area icon goes on docks.</summary>
public enum TrayPlace
{
    /// <summary>In the overflow, opened from the chevron.</summary>
    Overflow,
    /// <summary>On the dock.</summary>
    Shown,
    /// <summary>Nowhere on docks (Explorer's taskbar keeps it).</summary>
    Hidden,
}

/// <summary>A notification-area icon's place, and (from the list's order) its order.</summary>
public sealed class TrayIconSetting
{
    public string Identity { get; set; } = "";
    public TrayPlace Place { get; set; }
    /// <summary>What it was called when last seen (its program's name), for the settings page.</summary>
    public string? Name { get; set; }
}

public enum DockEdge { Left, Top, Right, Bottom }

/// <summary>Where on its edge a dock that doesn't fill the edge sits.</summary>
public enum DockAlign { Start, Center, End }

/// <summary>How a dock shares the screen with windows.</summary>
public enum DockMode
{
    /// <summary>Above every window (topmost).</summary>
    Float,
    /// <summary>Below every window, on the desktop, like a garden.</summary>
    Below,
    /// <summary>Above windows, and its edge of the screen is kept clear for it: maximized windows stop at it (an app bar).</summary>
    Reserve,
    /// <summary>Hidden at the edge, a thin strip showing, until the pointer (or a dragged file) reaches it.</summary>
    AutoHide,
}

/// <summary>Which open windows a dock shows, grouped by app as on the taskbar.</summary>
public enum DockWindows
{
    /// <summary>None: the dock shows only its items.</summary>
    None,
    /// <summary>Every one, on any screen and virtual desktop.</summary>
    All,
    /// <summary>Those on the virtual desktop shown now (as the taskbar does).</summary>
    ThisDesktop,
    /// <summary>Those on the dock's screen.</summary>
    ThisScreen,
    /// <summary>Those on the dock's screen and the virtual desktop shown now.</summary>
    ThisScreenAndDesktop,
}

public sealed class DockSettings
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";

    /// <summary>The screen's device name (\\.\DISPLAY2); null or not connected: the main screen.</summary>
    public string? Monitor { get; set; }

    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public DockAlign Align { get; set; } = DockAlign.Center;

    /// <summary>Dragged along its edge: how far, 0 (its start) to 1 (its end). Null: where <see cref="Align"/> says.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Along { get; set; }

    /// <summary>
    /// Anywhere on the screen instead of on an edge, at <see cref="X"/>, <see cref="Y"/>. <see cref="Edge"/>
    /// then says how it lies (a row or a column) and which side of it is the outer one.
    /// </summary>
    public bool Floating { get; set; }

    /// <summary>Floating: where on the screen's work area, from its left (0) to its right (1): kept when the resolution changes.</summary>
    public double X { get; set; } = 0.5;

    /// <summary>Floating: from the top (0) to the bottom (1).</summary>
    public double Y { get; set; } = 0.5;

    /// <summary>The dock shows a grip and can be dragged along the screen (off at first, so it isn't moved by accident).</summary>
    public bool Movable { get; set; }

    /// <summary>Share of the edge it takes, in percent; null: as long as its items.</summary>
    public int? LengthPercent { get; set; }

    /// <summary>
    /// From end to end of its edge and looking like a taskbar: square, its items from the start, the
    /// notification area at the far end. Whatever <see cref="LengthPercent"/> and <see cref="Align"/> say.
    /// </summary>
    public bool FullEdge { get; set; }

    /// <summary>It fills its edge as a taskbar now (a floating dock has no edge to fill).</summary>
    [JsonIgnore]
    public bool Fills => FullEdge && !Floating;

    /// <summary>The smallest and biggest icons a dock can have.</summary>
    public const int MinIconSize = 8, MaxIconSize = 128;

    /// <summary>Icon size in device-independent pixels, any whole number in between.</summary>
    public int IconSize { get; set => field = Math.Clamp(value, MinIconSize, MaxIconSize); } = 40;

    public DockMode Mode { get; set; } = DockMode.Float;

    /// <summary>The same as it applies now: a floating dock has no edge to keep clear or to hide at, so it's above windows.</summary>
    [JsonIgnore]
    public DockMode Stays => Floating && Mode is (DockMode.Reserve or DockMode.AutoHide) ? DockMode.Float : Mode;

    /// <summary>
    /// With a program full screen on its screen (a game, a video): the dock stays in front of it (true)
    /// or steps behind (false). Null, not chosen: a dock that keeps its edge clear steps behind, as the
    /// taskbar does; others stay.
    /// </summary>
    public bool? OverFullScreen { get; set; }

    /// <summary>The same as it applies now.</summary>
    [JsonIgnore]
    public bool StaysOverFullScreen => OverFullScreen ?? Stays != DockMode.Reserve;

    /// <summary>How big icons grow under the pointer, in percent; 100: they don't.</summary>
    public int ZoomPercent { get; set; } = 100;

    /// <summary>Names under the icons (otherwise only in their tooltips).</summary>
    public bool ShowLabels { get; set; }

    /// <summary>
    /// On a dock at the left or right edge: each item a row, its name beside its icon (as BeOS's
    /// Deskbar lists its apps). Names show then whether or not <see cref="ShowLabels"/> is on.
    /// </summary>
    public bool LabelsBeside { get; set; }

    /// <summary>"auto" (light or dark, as HUMA's theme) or a color ("#1E3A5F").</summary>
    public string Background { get; set; } = "auto";

    /// <summary>The dock's and its tabs' outline: "auto" (the theme's), "none", or a color.</summary>
    public string BorderColor { get; set; } = "auto";

    /// <summary>Labels' and tab names' color: "auto" (readable on what's behind them) or a color.</summary>
    public string TextColor { get; set; } = "auto";

    /// <summary>How opaque the background is, in percent (the icons always are).</summary>
    public int OpacityPercent { get; set; } = 100;

    /// <summary>How round its corners are, in device-independent pixels.</summary>
    public int Corners { get; set; } = 10;

    /// <summary>Shown only on these desktop pages (the gardens' pages, by index). Null: on every page.</summary>
    public List<int>? Pages { get; set; }

    /// <summary>Shown only on these virtual desktops (Windows' IDs). Null: on all of them.</summary>
    public List<Guid>? VirtualDesktops { get; set; }

    /// <summary>The program windows open shown after the items, as on a taskbar; and which of them.</summary>
    public DockWindows RunningWindows { get; set; } = DockWindows.None;

    /// <summary>An app's windows on one button (true), or each window on its own (as the taskbar's "never combine").</summary>
    public bool CombineWindows { get; set; } = true;

    /// <summary>Windows' taskbar is hidden on the dock's screen while the dock shows (off by default).</summary>
    public bool HideTaskbar { get; set; }

    /// <summary>Sets of items (Apps, Games, Work…); the dock shows one at a time. Never empty.</summary>
    public List<DockTab> Tabs { get; set; } = new() { new DockTab() };

    /// <summary>The tab shown (an index into <see cref="Tabs"/>).</summary>
    public int ActiveTab { get; set; }

    /// <summary>The tab shown now.</summary>
    [JsonIgnore]
    public DockTab Current
    {
        get
        {
            if (Tabs.Count == 0) Tabs.Add(new DockTab());
            ActiveTab = Math.Clamp(ActiveTab, 0, Tabs.Count - 1);
            return Tabs[ActiveTab];
        }
    }

    /// <summary>The items of the tab shown now.</summary>
    [JsonIgnore]
    public List<DockItem> Items => Current.Items;
}

/// <summary>One set of a dock's items, with a name for its tab.</summary>
public sealed class DockTab
{
    public string Name { get; set; } = "";

    /// <summary>The tab's color, which the dock takes while the tab is shown. Null: the dock's background.</summary>
    public string? Color { get; set; }
    public List<DockItem> Items { get; set; } = new();
}

/// <summary>
/// What an item is. Start: the start button (Windows' Start for now; HUMA's own in v0.26).
/// Search, TaskView, Widgets, ShowDesktop: the taskbar's buttons of those names. NotificationArea:
/// programs' icons (the system tray). Widget: one of HUMA's widgets (the clock, the volume…).
/// </summary>
public enum DockItemKind { Action, Separator, Start, Search, TaskView, Widgets, ShowDesktop, NotificationArea, Widget }

/// <summary>One thing on a dock: something to click (an action) or a separator.</summary>
public sealed class DockItem
{
    public DockItemKind Kind { get; set; } = DockItemKind.Action;

    /// <summary>What clicking it does (Action items).</summary>
    public HumaAction? Action { get; set; }

    /// <summary>A folder item: how clicking it shows the folder.</summary>
    public DockFolderView FolderView { get; set; }

    /// <summary>Widget items: which widget, and its options.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WidgetSettings? Widget { get; set; }
}

/// <summary>How a folder on a dock opens.</summary>
public enum DockFolderView
{
    /// <summary>In a File Explorer window.</summary>
    Window,
    /// <summary>As a list next to the dock.</summary>
    Stack,
    /// <summary>As a grid of icons next to the dock, where subfolders open in place.</summary>
    Grid,
}
