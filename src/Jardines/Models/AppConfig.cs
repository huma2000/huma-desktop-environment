using System.Text.Json.Serialization;

namespace Jardines.Models;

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
    /// <summary>Groups real desktop icons, which Jardines arranges inside the garden.</summary>
    Standard,
    /// <summary>Live view of a folder anywhere on disk.</summary>
    Portal,
}

/// <summary>What a standard garden does when its icons don't fit.</summary>
public enum GardenOverflow
{
    /// <summary>Grow taller (up to the bottom of the screen).</summary>
    Grow,
    /// <summary>Keep its size and scroll; icons scrolled out of view are parked off screen.</summary>
    Scroll,
}

public enum QuickHideTrigger
{
    Off,
    DoubleClick,
    CtrlDoubleClick,
    ShiftDoubleClick,
    AltDoubleClick,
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

    /// <summary>Standard gardens: grow or scroll when the icons don't fit.</summary>
    public GardenOverflow Overflow { get; set; } = GardenOverflow.Grow;

    /// <summary>Standard gardens that scroll: the first icon row shown.</summary>
    public int ScrollRow { get; set; }

    public string Color { get; set; } = "#202020";
    /// <summary>Background opacity, 0..1. Icons and text stay opaque.</summary>
    public double Opacity { get; set; } = 0.55;

    /// <summary>
    /// Standard gardens: desktop items (parsing names, i.e. full paths or ::{CLSID}) in display order.
    /// The icons themselves stay on the desktop; Jardines only positions them inside the garden.
    /// </summary>
    public List<string> Items { get; set; } = new();

    /// <summary>Extensions (".pdf") or the keyword "folder" that new desktop items are auto-sorted by.</summary>
    public List<string> AutoCollect { get; set; } = new();
}

public sealed class AppConfig
{
    public int Version { get; set; } = 6;

    /// <summary>UI language code ("en", "es") or "auto" to follow Windows.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>What shows/hides all gardens and icons. Ctrl by default so it doesn't clash with tools like Directory Opus.</summary>
    public QuickHideTrigger QuickHideTrigger { get; set; } = QuickHideTrigger.CtrlDoubleClick;

    /// <summary>Right-drag on empty desktop space draws a new garden.</summary>
    public bool DrawToCreate { get; set; } = true;

    /// <summary>Loose icons a garden is moved or resized over are moved out of its way.</summary>
    public bool PushIconsAside { get; set; } = true;

    /// <summary>
    /// True while quick-hide has the desktop icons switched off, so a crash can't leave them hidden:
    /// the next start switches them back on.
    /// </summary>
    public bool IconsHiddenByJardines { get; set; }

    /// <summary>
    /// True while some icons are parked off screen (rolled-up or scrolled gardens). If Jardines
    /// stops without bringing them back, the watchdog or the next start does.
    /// </summary>
    public bool IconsParkedByJardines { get; set; }

    public List<GardenModel> Gardens { get; set; } = new();

    /// <summary>v0.1–v0.2 hid grouped files with the Hidden attribute; these get un-hidden on start.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? HiddenByJardines { get; set; }
}
