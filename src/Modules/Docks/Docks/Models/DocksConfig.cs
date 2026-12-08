namespace Docks.Models;

/// <summary>Everything the Docks module keeps (docks.json in %APPDATA%\HUMA\Docks).</summary>
public sealed class DocksConfig
{
    public List<DockSettings> Docks { get; set; } = new();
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

public sealed class DockSettings
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";

    /// <summary>The screen's device name (\\.\DISPLAY2); null or not connected: the main screen.</summary>
    public string? Monitor { get; set; }

    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public DockAlign Align { get; set; } = DockAlign.Center;

    /// <summary>Share of the edge it takes, in percent; null: as long as its items.</summary>
    public int? LengthPercent { get; set; }

    /// <summary>Icon size in device-independent pixels.</summary>
    public int IconSize { get; set; } = 40;

    public DockMode Mode { get; set; } = DockMode.Float;

    public List<DockItem> Items { get; set; } = new();
}

public enum DockItemKind { Action, Separator }

/// <summary>One thing on a dock: something to click (an action) or a separator.</summary>
public sealed class DockItem
{
    public DockItemKind Kind { get; set; } = DockItemKind.Action;

    /// <summary>What clicking it does (Action items).</summary>
    public HumaAction? Action { get; set; }
}
