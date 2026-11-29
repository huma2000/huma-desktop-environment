using System.Text.Json.Serialization;

namespace Jardines.Models;

/// <summary>A fence's position on one monitor, in DIPs relative to that monitor's work area.</summary>
public sealed class FencePlacement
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

public enum FenceKind
{
    /// <summary>Holds desktop items (and links to items elsewhere).</summary>
    Standard,
    /// <summary>Live view of a folder anywhere on disk.</summary>
    Portal,
}

public sealed class FenceModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "New Fence";
    public FenceKind Kind { get; set; } = FenceKind.Standard;
    public string? PortalPath { get; set; }

    /// <summary>
    /// Where the fence sits, per display setup (see <c>DisplaySetup.Key</c>). Switching monitors,
    /// resolution or scaling restores the placement saved for that setup.
    /// </summary>
    public Dictionary<string, FencePlacement> Placements { get; set; } = new();

    /// <summary>The display setup the user last moved/resized this fence in; used to derive new ones.</summary>
    public string? LastLayout { get; set; }

    public bool IsRolledUp { get; set; }

    // v0.1 single-monitor geometry (DIPs). Only read to migrate old configs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Left { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Top { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Width { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Height { get; set; }

    public string Color { get; set; } = "#202020";
    /// <summary>Background opacity, 0..1. Icons and text stay opaque.</summary>
    public double Opacity { get; set; } = 0.55;

    /// <summary>Full paths of items shown in a Standard fence, in display order.</summary>
    public List<string> Items { get; set; } = new();

    /// <summary>Extensions (".pdf") or the keyword "folder" that new desktop items are auto-sorted by.</summary>
    public List<string> AutoCollect { get; set; } = new();
}

public sealed class AppConfig
{
    public int Version { get; set; } = 1;
    public bool QuickHideEnabled { get; set; } = true;
    public List<FenceModel> Fences { get; set; } = new();

    /// <summary>Desktop files Jardines set the Hidden attribute on, so they can always be restored.</summary>
    public List<string> HiddenByJardines { get; set; } = new();
}
