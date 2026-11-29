namespace Paddock.Models;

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

    public double Left { get; set; } = 100;
    public double Top { get; set; } = 100;
    public double Width { get; set; } = 340;
    /// <summary>Expanded height; kept even while rolled up.</summary>
    public double Height { get; set; } = 230;
    public bool IsRolledUp { get; set; }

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

    /// <summary>Desktop files Paddock set the Hidden attribute on, so they can always be restored.</summary>
    public List<string> HiddenByPaddock { get; set; } = new();
}
