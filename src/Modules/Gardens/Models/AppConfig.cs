using System.Text.Json.Serialization;

namespace Gardens.Models;

/// <summary>A garden's position on one monitor, in DIPs relative to that monitor's work area.</summary>
public sealed class GardenPlacement
{
    /// <summary>Monitor device name, e.g. \\.\DISPLAY1.</summary>
    public string Monitor { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>X and Y as a fraction (0..1) of the work area; used when mapping onto a different resolution.</summary>
    public double RelX { get; set; }
    public double RelY { get; set; }
    public double Width { get; set; } = 340;
    /// <summary>Expanded height; kept even while rolled up.</summary>
    public double Height { get; set; } = 230;
}

public enum GardenKind
{
    /// <summary>Groups real desktop icons, which Gardens arranges inside the garden.</summary>
    Standard,
    /// <summary>Live view of a folder anywhere on disk.</summary>
    Portal,
    /// <summary>HUMA's widgets (the clock, the sound, the processor…) in a garden's frame.</summary>
    Widgets,
}

/// <summary>What a standard garden does when its icons don't fit.</summary>
public enum GardenOverflow
{
    /// <summary>Grow taller (up to the bottom of the screen).</summary>
    Grow,
    /// <summary>Keep its size and scroll; icons scrolled out of view are parked off screen.</summary>
    Scroll,
}

public enum TitleAlignment { Left, Center, Right }

/// <summary>How a garden's tabs look in its title bar.</summary>
public enum TabStyle
{
    /// <summary>Plain labels; the one shown is highlighted.</summary>
    Flat,
    /// <summary>Joined into one bar, like a segmented button.</summary>
    Segmented,
    /// <summary>Separate pills.</summary>
    Rounded,
    /// <summary>Only the tab shown, with ▾: a click lists the others (for narrow gardens).</summary>
    Menu,
}

/// <summary>Who draws the desktop's items.</summary>
public enum DesktopLook
{
    /// <summary>Explorer's own desktop icons, which gardens arrange (moving and parking them).</summary>
    ExplorerIcons,
    /// <summary>
    /// HDE draws everything: gardens draw their items, and loose items are drawn on a layer of
    /// HDE's own; Explorer's icons are switched off and never moved.
    /// </summary>
    DrawnByHde,
}

/// <summary>A loose item's cell on HDE's own desktop: its screen and its column and row there.</summary>
public sealed class LooseSpot
{
    public string Monitor { get; set; } = "";
    public int Col { get; set; }
    public int Row { get; set; }
    /// <summary>
    /// Where Explorer had the icon (its desktop view's x, y) when HDE took the desktop over, for as
    /// long as it stays in that cell: giving the desktop back puts it exactly there again. Null once moved.
    /// </summary>
    public int[]? Explorer { get; set; }
}

/// <summary>How a standard garden shows its icons.</summary>
public enum GardenIconStyle
{
    /// <summary>The real desktop icons, arranged inside the garden (Explorer's size and labels).</summary>
    Desktop,
    /// <summary>
    /// Drawn by Gardens with the garden's own icon size, labels and view; the real icons are
    /// parked off screen meanwhile (see <c>IconParking</c>).
    /// </summary>
    Drawn,
}

/// <summary>What of a garden blends into the wallpaper until the mouse is over it.</summary>
public enum GardenFade
{
    Off,
    /// <summary>Its icons and their names.</summary>
    Icons,
    /// <summary>Everything: background, title, icons.</summary>
    Garden,
}

/// <summary>Which desktop icons the icon tint applies to.</summary>
public enum IconTintScope
{
    All,
    InGardens,
    Loose,
}

/// <summary>How a portal shows its folder's contents.</summary>
public enum PortalView
{
    Icons,
    List,
    Details,
}

public enum QuickHideTrigger
{
    Off,
    DoubleClick,
    CtrlDoubleClick,
    ShiftDoubleClick,
    AltDoubleClick,
}

/// <summary>How a picture fills a garden's background.</summary>
public enum PictureFit
{
    /// <summary>Covers the whole garden, cut to fit (keeps its proportions).</summary>
    Fill,
    /// <summary>All of it shows, as large as fits; the garden's color around it.</summary>
    Fit,
    /// <summary>Repeated at its own size from the top-left corner.</summary>
    Tile,
    /// <summary>At its own size, in the middle.</summary>
    Center,
}

/// <summary>A colored label on an item (drawn behind it).</summary>
public enum ItemLabel { None, Red, Orange, Yellow, Green, Blue, Purple, Gray }

/// <summary>Days of the week a garden shows on.</summary>
[Flags]
public enum WeekDays
{
    None = 0,
    Monday = 1, Tuesday = 2, Wednesday = 4, Thursday = 8, Friday = 16, Saturday = 32, Sunday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekend = Saturday | Sunday,
    All = Weekdays | Weekend,
}

/// <summary>When a garden shows: some days of the week, between two times of day.</summary>
public sealed class GardenSchedule
{
    public WeekDays Days { get; set; } = WeekDays.All;
    /// <summary>Minutes after midnight it starts showing (0–1439).</summary>
    public int FromMinute { get; set; }
    /// <summary>Minutes after midnight it stops (1–1440). Before <see cref="FromMinute"/>: until that time the next day.</summary>
    public int ToMinute { get; set; } = 24 * 60;

    public static WeekDays DayOf(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => WeekDays.Monday,
        DayOfWeek.Tuesday => WeekDays.Tuesday,
        DayOfWeek.Wednesday => WeekDays.Wednesday,
        DayOfWeek.Thursday => WeekDays.Thursday,
        DayOfWeek.Friday => WeekDays.Friday,
        DayOfWeek.Saturday => WeekDays.Saturday,
        _ => WeekDays.Sunday,
    };

    /// <summary>
    /// Whether the garden shows at <paramref name="now"/>. Hours that go past midnight (22:00–02:00)
    /// belong to the day they start on.
    /// </summary>
    public bool ShowsAt(DateTime now)
    {
        var minute = now.Hour * 60 + now.Minute;
        if (FromMinute <= ToMinute)
            return Days.HasFlag(DayOf(now.DayOfWeek)) && minute >= FromMinute && minute < ToMinute;
        // Overnight: the evening part on a chosen day, or the early part after one.
        return minute >= FromMinute ? Days.HasFlag(DayOf(now.DayOfWeek))
            : minute < ToMinute && Days.HasFlag(DayOf(now.AddDays(-1).DayOfWeek));
    }

    /// <summary>Every day, all day: the same as no schedule.</summary>
    [JsonIgnore]
    public bool IsAlways => Days == WeekDays.All && FromMinute == 0 && ToMinute >= 24 * 60;

    public void Normalize()
    {
        Days &= WeekDays.All;
        FromMinute = Math.Clamp(FromMinute, 0, 24 * 60 - 1);
        ToMinute = Math.Clamp(ToMinute, 1, 24 * 60);
        if (FromMinute == ToMinute) (FromMinute, ToMinute) = (0, 24 * 60); // from 9:00 to 9:00: all day
    }
}

public sealed class IconTintSettings
{
    /// <summary>Null: off. A hex color, or "wallpaper" for a color taken from the wallpaper.</summary>
    public string? Color { get; set; }
    public IconTintScope Scope { get; set; } = IconTintScope.All;
    /// <summary>0..1: how much of the icons' own color gives way to the tint.</summary>
    public double Strength { get; set; } = 0.6;

    [JsonIgnore] public bool Enabled => !string.IsNullOrEmpty(Color) && Strength > 0;
    public const string FromWallpaper = "wallpaper";
}

public sealed class GardenModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "New Garden";
    public GardenKind Kind { get; set; } = GardenKind.Standard;
    public string? PortalPath { get; set; }

    /// <summary>
    /// Where the garden sits, per display setup (see <c>DisplaySetup.Key</c>). Switching monitors,
    /// resolution or scaling restores the placement saved for that setup.
    /// </summary>
    public Dictionary<string, GardenPlacement> Placements { get; set; } = new();

    /// <summary>The display setup the user last moved/resized this garden in; used to derive new ones.</summary>
    public string? LastLayout { get; set; }

    /// <summary>
    /// Collapsed to the title bar; hovering peeks at the contents. A standard garden's icons are
    /// parked off screen meanwhile (see <c>IconParking</c>).
    /// </summary>
    public bool IsRolledUp { get; set; }
    /// <summary>Rolls up by itself while it touches a screen edge, and opens while the mouse is over it.</summary>
    public bool RollUpWhenDocked { get; set; }

    /// <summary>Standard gardens: grow or scroll when the icons don't fit.</summary>
    public GardenOverflow Overflow { get; set; } = GardenOverflow.Grow;

    /// <summary>Standard gardens that scroll: the first icon row shown.</summary>
    public int ScrollRow { get; set; }

    /// <summary>Position and size are locked: no moving, no resizing (a locked garden scrolls instead of growing).</summary>
    public bool Locked { get; set; }

    /// <summary>What actually happens when icons don't fit: locked gardens can't grow.</summary>
    [JsonIgnore]
    public GardenOverflow EffectiveOverflow => Locked ? GardenOverflow.Scroll : Overflow;

    /// <summary>A hex color, or "auto" for the theme's color (dark or light).</summary>
    public string Color { get; set; } = "auto";
    /// <summary>Background opacity, 0..1. Icons and text stay opaque.</summary>
    public double Opacity { get; set; } = 0.55;
    /// <summary>Show the wallpaper blurred behind the garden, tinted with its color.</summary>
    public bool Blur { get; set; }
    /// <summary>
    /// With <see cref="Blur"/>: the Mica look of Windows 11 (the wallpaper melted into soft, calm
    /// color), with <see cref="Opacity"/> as its strength.
    /// </summary>
    public bool Mica { get; set; }
    /// <summary>Corner radius in DIPs; 0: square corners.</summary>
    public int CornerRadius { get; set; } = 8;
    /// <summary>Blend into the wallpaper until the mouse is over the garden.</summary>
    public GardenFade Fade { get; set; }
    /// <summary>Privacy: icon names are hidden until the mouse is over the garden.</summary>
    public bool PrivateNames { get; set; }
    /// <summary>Privacy: the title is blurred until the mouse is over the garden.</summary>
    public bool PrivateTitle { get; set; }

    /// <summary>"auto": the theme's font; otherwise a font's name.</summary>
    public string TitleFont { get; set; } = "auto";
    public double TitleSize { get; set; } = 13;
    public bool TitleBold { get; set; } = true;
    public TitleAlignment TitleAlign { get; set; } = TitleAlignment.Center;
    /// <summary>A file whose icon (or image, for picture files) is shown before the title.</summary>
    public string? TitleIcon { get; set; }
    /// <summary>Show only a thin grip; the title appears when the mouse is over it.</summary>
    public bool HideTitle { get; set; }
    /// <summary>
    /// Opacity of the title bar's own band, 0..1 (0: fully transparent, only the text shows).
    /// Null: automatic, a little stronger than the garden's background.
    /// </summary>
    public double? TitleOpacity { get; set; }
    /// <summary>How the tabs look, when the garden has more than one.</summary>
    public TabStyle TabStyle { get; set; } = TabStyle.Flat;

    /// <summary>Standard gardens: real desktop icons, or icons drawn by Gardens with the options below.</summary>
    public GardenIconStyle IconStyle { get; set; } = GardenIconStyle.Desktop;

    /// <summary>The garden draws its items itself: portals, and standard gardens in the "Drawn" style.</summary>
    [JsonIgnore]
    public bool DrawsItems => Kind == GardenKind.Portal || EffectiveIconStyle == GardenIconStyle.Drawn;

    /// <summary>
    /// HDE draws the whole desktop (<see cref="DesktopLook.DrawnByHde"/>): every standard garden draws
    /// its items, whatever its own <see cref="IconStyle"/>. Set by the garden manager.
    /// </summary>
    [JsonIgnore] internal static bool DesktopDrawnByHde { get; set; }

    /// <summary>How it shows its icons now: its own style, or drawn while HDE draws the desktop.</summary>
    [JsonIgnore] public GardenIconStyle EffectiveIconStyle =>
        Kind == GardenKind.Standard && DesktopDrawnByHde ? GardenIconStyle.Drawn : IconStyle;

    // View options for gardens that draw their items (see DrawsItems).
    /// <summary>Icons, list or details.</summary>
    public PortalView View { get; set; } = PortalView.Icons;
    /// <summary>Icon view: icon size in DIPs (32, 48, 64 or 96).</summary>
    public int IconSize { get; set; } = 48;
    /// <summary>Icon view: show names under the icons.</summary>
    public bool ShowLabels { get; set; } = true;
    /// <summary>Icon view: lines of text a name may take (1–3).</summary>
    public int LabelLines { get; set; } = 2;
    /// <summary>Icon view at 48 and up: pictures, videos and documents show their thumbnails, as Explorer does.</summary>
    public bool Thumbnails { get; set; } = true;

    /// <summary>
    /// Portals: double-clicking a folder opens it inside the portal (with Back and Up in the title
    /// bar). Off: it opens in File Explorer.
    /// </summary>
    public bool BrowseInPlace { get; set; } = true;
    /// <summary>Portals: go back to the portal's own folder when the mouse leaves it.</summary>
    public bool ReturnHomeOnLeave { get; set; }
    /// <summary>Portals: details-view column widths for the portal's own folder (null: the defaults).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<double>? ColumnWidths { get; set; }
    /// <summary>Portals: the view of each subfolder opened inside the portal, the most recently used last.</summary>
    public List<PortalFolderView> FolderViews { get; set; } = new();

    /// <summary>
    /// A picture as the background, instead of the color, blur or Mica: a file in the settings folder
    /// (e.g. "pictures/3fa2c1d0e9b84a57.jpg", see <c>GardenPictures</c>). Null: none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Picture { get; set; }
    public PictureFit PictureFit { get; set; } = PictureFit.Fill;

    /// <summary>The desktop page the garden is on (index into <see cref="AppConfig.Pages"/>).</summary>
    public int Page { get; set; }

    /// <summary>Shown only on these virtual desktops (Windows' IDs). Null or empty: on all of them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Guid>? VirtualDesktops { get; set; }

    /// <summary>Shown only on some days and hours. Null: always.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GardenSchedule? Schedule { get; set; }

    /// <summary>
    /// The "New on the desktop" garden: new desktop items land here first and leave after this many
    /// days (1–30) for where the rules send them, or the desktop. Null: an ordinary garden.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NewItemsDays { get; set; }

    public const int MaxNewItemsDays = 30;

    /// <summary>Widget gardens: their widgets, in order, with their options. Null in other gardens.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Huma.Core.Widgets.WidgetSettings>? Widgets { get; set; }

    /// <summary>
    /// Standard gardens: groups of desktop items, shown one at a time (a single tab shows no tab
    /// strip). Items are parsing names (full paths or ::{CLSID}) in display order. The icons stay on
    /// the desktop: Gardens positions the active tab's icons inside the garden and parks the rest.
    /// </summary>
    public List<GardenTab> Tabs { get; set; } = new();
    public int ActiveTab { get; set; }

    /// <summary>The active tab's items (the list itself, so changes go straight into the tab).</summary>
    [JsonIgnore]
    public List<string> Items
    {
        get
        {
            Normalize();
            return Tabs[ActiveTab].Items;
        }
    }

    /// <summary>Items of every tab: everything that belongs to this garden.</summary>
    [JsonIgnore]
    public IEnumerable<string> AllItems
    {
        get
        {
            Normalize();
            return Tabs.SelectMany(t => t.Items);
        }
    }

    /// <summary>Items of the tabs that aren't shown (their icons are parked).</summary>
    [JsonIgnore]
    public IEnumerable<string> InactiveItems
    {
        get
        {
            Normalize();
            return Tabs.Where((_, i) => i != ActiveTab).SelectMany(t => t.Items);
        }
    }

    public GardenTab? TabContaining(string name) =>
        Tabs.FirstOrDefault(t => t.Items.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Before v0.8 a garden had one list of items; read it into the first tab.</summary>
    [JsonPropertyName("Items")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LegacyItems { get; set; }

    /// <summary>Before v0.8 rules were extensions per garden; turned into <see cref="AppConfig.Rules"/> on start.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? AutoCollect { get; set; }

    /// <summary>Makes sure there's at least one tab and the active one exists.</summary>
    public void Normalize()
    {
        // A hand-edited file can hold nulls where lists belong.
        Tabs ??= new();
        Tabs.RemoveAll(t => t is null);
        foreach (var t in Tabs) t.Items ??= new();
        Placements ??= new();
        FolderViews ??= new();
        if (Tabs.Count == 0)
        {
            Tabs.Add(new GardenTab { Items = LegacyItems ?? new() });
            LegacyItems = null;
        }
        else if (LegacyItems is { Count: > 0 })
        {
            Tabs[0].Items.AddRange(LegacyItems.Where(i => !Tabs[0].Items.Contains(i, StringComparer.OrdinalIgnoreCase)));
            LegacyItems = null;
        }
        ActiveTab = Math.Clamp(ActiveTab, 0, Tabs.Count - 1);
        CornerRadius = Math.Clamp(CornerRadius, 0, MaxCornerRadius);
        if (Kind != GardenKind.Standard) NewItemsDays = null; // only standard gardens hold desktop items
        if (Kind == GardenKind.Widgets) Widgets ??= new();
        else Widgets = null;
        if (NewItemsDays is { } days) NewItemsDays = Math.Clamp(days, 1, MaxNewItemsDays);
        Schedule?.Normalize();
        if (Schedule is { IsAlways: true }) Schedule = null;
        if (VirtualDesktops is { Count: 0 }) VirtualDesktops = null;
        if (string.IsNullOrWhiteSpace(Picture)) Picture = null;
    }

    public const int MaxCornerRadius = 24;
}

/// <summary>How a portal shows one of the subfolders opened inside it.</summary>
public sealed class PortalFolderView
{
    public string Path { get; set; } = "";
    public PortalView View { get; set; } = PortalView.Icons;
    public int IconSize { get; set; } = 48;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<double>? ColumnWidths { get; set; }
}

/// <summary>One group of icons in a garden.</summary>
public sealed class GardenTab
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = new();
    /// <summary>The tab's own color in the tab strip (a hex color or "auto"); null: the garden's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Color { get; set; }
}

public enum RuleKind
{
    Any,
    Files,
    Folders,
}

/// <summary>
/// Sends new desktop items into a garden. Every condition that is set must match; rules are tried
/// in order (the first match wins), so their order is their priority.
/// </summary>
public sealed class SortRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    /// <summary>The garden items go to, and optionally which of its tabs (null: the tab shown at the time).</summary>
    public Guid Garden { get; set; }
    public Guid? Tab { get; set; }

    public RuleKind Kind { get; set; } = RuleKind.Any;
    /// <summary>Extensions with their dot (".pdf").</summary>
    public List<string> Extensions { get; set; } = new();
    /// <summary>Wildcard patterns on the name, separated by ";" (e.g. "invoice*;*report*").</summary>
    public string? NamePattern { get; set; }
    /// <summary>A regular expression on the name (case-insensitive).</summary>
    public string? Regex { get; set; }
    /// <summary>Exact names separated by ";" (any case; the extension may be left out: "Steam" matches "Steam.lnk").</summary>
    public string? ExactNames { get; set; }
    /// <summary>
    /// Wildcard patterns, separated by ";", on what a shortcut points to: the program or file of a .lnk
    /// (with its arguments) or the address of a .url/.website (e.g. "steam://*"). Only shortcuts match.
    /// </summary>
    public string? TargetPattern { get; set; }
    public long? MinSizeKB { get; set; }
    public long? MaxSizeKB { get; set; }
    /// <summary>Last modified at most this many days ago.</summary>
    public int? ModifiedWithinDays { get; set; }
    /// <summary>Last modified at least this many days ago.</summary>
    public int? OlderThanDays { get; set; }

    /// <summary>Then also gives the item this label (null or None: no label).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ItemLabel? Label { get; set; }
}

/// <summary>Only read from config files written before shortcuts moved to <see cref="ShortcutSettings"/>.</summary>
public sealed class HotkeySettings
{
    public string? Peek { get; set; }
    public string? Search { get; set; }
    public string? NextPage { get; set; }
    public string? PreviousPage { get; set; }
}

public enum MouseButtonChoice { Left, Right, Middle, X1, X2 }

public enum ClickKind { DoubleClick, Click }

/// <summary>What double-clicking a garden's title does.</summary>
public enum TitleDoubleClickAction { RollUp, Rename, OpenSettings, Nothing }

/// <summary>What double-clicking one of a garden's tabs does.</summary>
public enum TabDoubleClickAction { Rename, Nothing }

/// <summary>A mouse gesture on empty desktop space: a button, how it's clicked, and the keys held down.</summary>
public sealed class MouseGestureSetting
{
    public bool Enabled { get; set; } = true;
    public MouseButtonChoice Button { get; set; } = MouseButtonChoice.Left;
    /// <summary>Click or double-click (ignored for gestures that are drags).</summary>
    public ClickKind Click { get; set; } = ClickKind.DoubleClick;
    /// <summary>Keys that must be held, exactly, e.g. "Ctrl+Shift" ("" for none).</summary>
    public string Modifiers { get; set; } = "";
}

/// <summary>
/// Every keyboard shortcut and mouse gesture Gardens reacts to. Keys are text like "Win+Alt+Space"
/// or "Escape"; modifier sets are text like "Ctrl+Shift". An empty shortcut is off.
/// </summary>
public sealed class ShortcutSettings
{
    // ---- global keyboard shortcuts (work in every app)
    // Defaults chosen among combinations Windows and common tools leave free (many Win+Alt+letter ones are taken).
    public string Peek { get; set; } = "Win+Alt+Space";
    public string Search { get; set; } = "Win+Alt+J";
    public string NextPage { get; set; } = "Win+Alt+PageDown";
    public string PreviousPage { get; set; } = "Win+Alt+PageUp";
    public string ToggleGardens { get; set; } = "";
    public string NewGarden { get; set; } = "";
    public string OpenSettings { get; set; } = "";

    // ---- while peeking
    public string EndPeek { get; set; } = "Escape";
    public bool ClickOutsideEndsPeek { get; set; } = true;

    // ---- the search box
    public string SearchOpen { get; set; } = "Enter";
    public string SearchReveal { get; set; } = "Alt+Enter";
    public string SearchClose { get; set; } = "Escape";
    public string SearchNext { get; set; } = "Down";
    public string SearchPrevious { get; set; } = "Up";
    /// <summary>In the search box: a magic look at the selected result (Space types a space there).</summary>
    public string SearchPreview { get; set; } = "Ctrl+Space";
    /// <summary>With the desktop focused, typing a letter or digit opens the search with it (off: Explorer's own type-to-select).</summary>
    public bool TypeToSearch { get; set; }

    // ---- the mouse on empty desktop space
    /// <summary>Shows/hides all gardens and icons. Ctrl by default so it doesn't clash with tools like Directory Opus.</summary>
    public MouseGestureSetting QuickHide { get; set; } = new() { Button = MouseButtonChoice.Left, Click = ClickKind.DoubleClick, Modifiers = "Ctrl" };
    /// <summary>Dragging with this button draws a new garden.</summary>
    public MouseGestureSetting DrawGarden { get; set; } = new() { Button = MouseButtonChoice.Right, Modifiers = "" };
    public string DrawCancel { get; set; } = "Escape";
    /// <summary>Keys to hold for the wheel to switch pages ("" for none).</summary>
    public string PageWheelModifiers { get; set; } = "";
    public bool InvertPageWheel { get; set; }
    /// <summary>Rows a scrolling garden moves per wheel notch.</summary>
    public int WheelRowsPerNotch { get; set; } = 1;

    // ---- moving and dropping
    /// <summary>Held while moving or resizing a garden: no snapping.</summary>
    public string FreeMoveModifiers { get; set; } = "Alt";
    /// <summary>Held while dropping files on a garden: copy them.</summary>
    public string DropCopyModifiers { get; set; } = "Ctrl";
    /// <summary>Held while dropping files on a garden: move them.</summary>
    public string DropMoveModifiers { get; set; } = "Shift";
    /// <summary>Held while right-clicking an icon a garden draws: the extended Windows menu.</summary>
    public string ExtendedMenuModifiers { get; set; } = "Shift";

    // ---- gardens
    public TitleDoubleClickAction TitleDoubleClick { get; set; } = TitleDoubleClickAction.RollUp;
    public TabDoubleClickAction TabDoubleClick { get; set; } = TabDoubleClickAction.Rename;
    /// <summary>Hovering over a rolled-up garden's title opens it for a look.</summary>
    public bool HoverOpensRolledUp { get; set; } = true;
    public int HoverDelayMs { get; set; }
    /// <summary>Clicking a rolled-up garden's title opens it for a look (until the mouse leaves).</summary>
    public bool ClickOpensRolledUp { get; set; }
}

/// <summary>What's behind the gardens while peeking.</summary>
public enum PeekBackground { None, Dim, Blur }

/// <summary>What the search shortcut opens: Gardens' own search, or PowerToys' Command Palette on the Gardens page.</summary>
public enum SearchWith { Gardens, CommandPalette }

public sealed class AppConfig
{
    public int Version { get; set; } = 8;

    /// <summary>In a layout snapshot only: what other modules keep in it (the docks' desktop widgets), by name.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, System.Text.Json.Nodes.JsonNode>? Parts { get; set; }

    /// <summary>UI language code ("en", "es") or "auto" to follow Windows.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Every shortcut and mouse gesture (see <see cref="ShortcutSettings"/>).</summary>
    public ShortcutSettings Shortcuts { get; set; } = new();

    // Settings from older versions, moved into Shortcuts on start (see MigrateShortcuts).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public QuickHideTrigger? QuickHideTrigger { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DrawToCreate { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public HotkeySettings? Hotkeys { get; set; }

    /// <summary>Quick-hide hides the gardens and their icons, but leaves loose icons on the desktop.</summary>
    public bool QuickHideKeepsLooseIcons { get; set; }
    /// <summary>Quick-hide comes on whenever the desktop isn't in use, and goes off while it is (it has the focus).</summary>
    public bool HideWhenDesktopNotInUse { get; set; }
    /// <summary>A "Peek" button on the taskbar shows the gardens above all windows.</summary>
    public bool PeekTaskbarButton { get; set; }
    /// <summary>Behind the gardens while peeking: the windows blurred, dimmed, or as they are.</summary>
    public PeekBackground PeekBackground { get; set; } = PeekBackground.None;
    /// <summary>
    /// Items quick-hide leaves on the desktop: name patterns separated by ";" (wildcards, e.g.
    /// "*.website; Recycle Bin"). A pattern without an extension also matches with one.
    /// </summary>
    public string QuickHideExceptions { get; set; } = "";
    /// <summary>Scrollbars of gardens and portals show only while the mouse is over them.</summary>
    public bool AutoHideScrollbars { get; set; } = true;
    /// <summary>"Configure Gardens" on the desktop's right-click menu, "Always put files like this…" on desktop items.</summary>
    public bool ShellMenuEntries { get; set; } = true;

    /// <summary>
    /// The search: Gardens' own, or the Command Palette (if PowerToys' Command Palette and the
    /// Gardens extension are installed; Gardens' own search otherwise).
    /// </summary>
    public SearchWith SearchWith { get; set; } = SearchWith.Gardens;

    /// <summary>How often each item was opened from a garden, peek or search (for "sort by times opened"). Keyed by path.</summary>
    public Dictionary<string, int> OpenCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Colored labels on items, keyed by path (desktop items and files in portals).</summary>
    public Dictionary<string, ItemLabel> Labels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When each item in a "New on the desktop" garden arrived there, keyed by path.</summary>
    public Dictionary<string, DateTime> NewSince { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loose icons a garden is moved or resized over are moved out of its way.</summary>
    public bool PushIconsAside { get; set; } = true;

    /// <summary>Light or dark, as chosen here last; HUMA's theme (theme.json) is what's used.</summary>
    public AppTheme Theme { get; set; } = AppTheme.Auto;

    /// <summary>Desktop icons tinted one color (off by default).</summary>
    public IconTintSettings IconTint { get; set; } = new();
    /// <summary>Loose desktop icons blend into the wallpaper until the mouse is over them.</summary>
    public bool FadeLooseIcons { get; set; }
    /// <summary>Privacy: names of loose desktop icons are hidden until the mouse is over them.</summary>
    public bool PrivateLooseNames { get; set; }
    /// <summary>Real icons in gardens are shown without shortcut arrows and sync badges (drawn icons never have them).</summary>
    public bool HideIconOverlays { get; set; }
    /// <summary>Faded and hidden things also come back while the desktop itself is in use (it has the focus).</summary>
    public bool RevealWhenDesktopActive { get; set; }

    /// <summary>While moving/resizing, edges snap to the screen edges (hold Alt to move freely).</summary>
    public bool SnapToEdges { get; set; } = true;
    /// <summary>... and to the edges of other gardens.</summary>
    public bool SnapToGardens { get; set; } = true;
    /// <summary>... and to a grid of <see cref="GridSize"/> DIPs.</summary>
    public bool SnapToGrid { get; set; }
    public int GridSize { get; set; } = 16;

    /// <summary>
    /// Who draws the desktop. Null in settings from before v0.31, which keep Explorer's icons; new
    /// settings start with HDE's own desktop.
    /// </summary>
    public DesktopLook? Desktop { get; set; }

    /// <summary>HDE draws the desktop (see <see cref="Desktop"/>).</summary>
    [JsonIgnore] public bool DesktopDrawn => Desktop == DesktopLook.DrawnByHde;

    /// <summary>The cells of the loose items on HDE's own desktop, by item (its parsing name).</summary>
    public Dictionary<string, LooseSpot> LooseSpots { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True while HDE's own desktop has Explorer's icons switched off, so a crash can't leave them
    /// off: the watchdog or the next start switches them back on (an Explorer restart does too).
    /// </summary>
    public bool ExplorerIconsOffForHde { get; set; }

    /// <summary>
    /// True while quick-hide has the desktop icons switched off, so a crash can't leave them hidden:
    /// the next start switches them back on.
    /// </summary>
    public bool IconsHiddenByGardens { get; set; }

    /// <summary>
    /// True while some icons are parked off screen (rolled-up or scrolled gardens). If Gardens
    /// stops without bringing them back, the watchdog or the next start does.
    /// </summary>
    public bool IconsParkedByGardens { get; set; }

    /// <summary>
    /// Loose icons quick-hide parked (when it has exceptions) and where each was ([x, y] in desktop
    /// coordinates), so they go back to their spots, even after a crash.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, int[]>? QuickHiddenAt { get; set; }

    /// <summary>
    /// Gardens closed because Windows was signing out. If the sign-out is cancelled, the watchdog
    /// starts it again; a normal start clears it.
    /// </summary>
    public bool RestartAfterSessionEnd { get; set; }

    /// <summary>
    /// The desktop's items when last looked at: one that's there and not among them is new, though it
    /// came while HDE wasn't running. Null: never looked (an earlier version's settings).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public HashSet<string>? DesktopSeen { get; set; }

    public List<GardenModel> Gardens { get; set; } = new();

    /// <summary>Sorting rules, in priority order.</summary>
    public List<SortRule> Rules { get; set; } = new();

    /// <summary>Desktop page names (at least one). Each garden lives on one page.</summary>
    public List<string> Pages { get; set; } = new();
    public int CurrentPage { get; set; }
    /// <summary>
    /// Each page's own wallpaper on HDE's desktop (a kept picture's name, as for gardens), by page;
    /// null: Windows' wallpaper. Only HDE's own desktop draws them.
    /// </summary>
    public List<string?> PageWallpapers { get; set; } = new();
    /// <summary>How the pages' wallpapers cover each screen.</summary>
    public PictureFit WallpaperFit { get; set; } = PictureFit.Fill;
    /// <summary>The mouse wheel (or a touchpad swipe) over empty desktop space switches pages.</summary>
    public bool WheelSwitchesPages { get; set; } = true;

    /// <summary>Fills in what older config files lack and keeps indexes in range.</summary>
    public void Normalize()
    {
        Pages ??= new();
        Gardens ??= new();
        Gardens.RemoveAll(g => g is null);
        Rules ??= new();
        Rules.RemoveAll(r => r is null);
        if (Pages.Count == 0) Pages.Add("");
        Desktop ??= DesktopLook.ExplorerIcons;
        LooseSpots = LooseSpots is null ? new(StringComparer.OrdinalIgnoreCase) : new(LooseSpots.Where(p => p.Value is not null), StringComparer.OrdinalIgnoreCase);
        CurrentPage = Math.Clamp(CurrentPage, 0, Pages.Count - 1);
        PageWallpapers ??= new();
        while (PageWallpapers.Count < Pages.Count) PageWallpapers.Add(null);
        if (PageWallpapers.Count > Pages.Count) PageWallpapers.RemoveRange(Pages.Count, PageWallpapers.Count - Pages.Count);
        Shortcuts ??= new ShortcutSettings();
        Shortcuts.QuickHide ??= new MouseGestureSetting();
        Shortcuts.DrawGarden ??= new MouseGestureSetting { Button = MouseButtonChoice.Right };
        Shortcuts.WheelRowsPerNotch = Math.Clamp(Shortcuts.WheelRowsPerNotch, 1, 10);
        Shortcuts.HoverDelayMs = Math.Clamp(Shortcuts.HoverDelayMs, 0, 3000);
        IconTint ??= new IconTintSettings();
        IconTint.Strength = Math.Clamp(IconTint.Strength, 0, 1);
        // Read from a file, the dictionary compares names case-sensitively: paths don't.
        OpenCounts = Services.OpenCounts.Clean(OpenCounts);
        Labels = new Dictionary<string, ItemLabel>((Labels ?? new()).Where(kv => kv.Value != ItemLabel.None && Enum.IsDefined(kv.Value)), StringComparer.OrdinalIgnoreCase);
        if (DesktopSeen is not null) DesktopSeen = new HashSet<string>(DesktopSeen.Where(p => p is not null), StringComparer.OrdinalIgnoreCase);
        NewSince = new Dictionary<string, DateTime>(NewSince ?? new(), StringComparer.OrdinalIgnoreCase);
        if (QuickHiddenAt is { } spots)
        {
            // Paths ignore case; spots that aren't two numbers are dropped (the icon is rescued as usual).
            QuickHiddenAt = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, xy) in spots) if (xy is { Length: 2 }) QuickHiddenAt[name] = xy;
            if (QuickHiddenAt.Count == 0) QuickHiddenAt = null;
        }
        MigrateShortcuts();
        foreach (var g in Gardens)
        {
            g.Normalize();
            g.Page = Math.Clamp(g.Page, 0, Pages.Count - 1);
        }
    }

    /// <summary>Moves the quick-hide choice, the draw toggle and the first shortcuts of older versions into <see cref="Shortcuts"/>.</summary>
    private void MigrateShortcuts()
    {
        if (QuickHideTrigger is { } trigger)
        {
            var q = Shortcuts.QuickHide;
            q.Button = MouseButtonChoice.Left;
            q.Click = ClickKind.DoubleClick;
            q.Enabled = trigger != Models.QuickHideTrigger.Off;
            q.Modifiers = trigger switch
            {
                Models.QuickHideTrigger.CtrlDoubleClick => "Ctrl",
                Models.QuickHideTrigger.ShiftDoubleClick => "Shift",
                Models.QuickHideTrigger.AltDoubleClick => "Alt",
                _ => "",
            };
            QuickHideTrigger = null;
        }
        if (DrawToCreate is { } draw)
        {
            Shortcuts.DrawGarden.Enabled = draw;
            DrawToCreate = null;
        }
        if (Hotkeys is { } keys)
        {
            if (keys.Peek is not null) Shortcuts.Peek = keys.Peek;
            if (keys.Search is not null) Shortcuts.Search = keys.Search;
            if (keys.NextPage is not null) Shortcuts.NextPage = keys.NextPage;
            if (keys.PreviousPage is not null) Shortcuts.PreviousPage = keys.PreviousPage;
            Hotkeys = null;
        }
    }

    /// <summary>v0.1–v0.2 hid grouped files with the Hidden attribute; these get un-hidden on start.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? HiddenByGardens { get; set; }
}
