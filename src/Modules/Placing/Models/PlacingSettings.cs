using Placing.Services;

namespace Placing.Models;

/// <summary>When HDE does something Windows does beside Explorer.</summary>
public enum WhenUse
{
    /// <summary>When Windows' own isn't there: HDE as the shell, or Windows' setting turned off.</summary>
    Automatic,
    Always,
    Off,
}

/// <summary>The module's settings (placing.json).</summary>
public sealed class PlacingSettings
{
    /// <summary>Each placement's shortcut (the placement's name → keys; empty: none).</summary>
    public Dictionary<string, string?> Keys { get; set; } = new();

    /// <summary>The shortcut that opens the layouts for the window in front.</summary>
    public string? PickerKeys { get; set; } = "Ctrl+Win+Alt+Z";

    /// <summary>Dragging a window to a screen's edge snaps it.</summary>
    public WhenUse DragSnap { get; set; } = WhenUse.Automatic;

    /// <summary>Resting on a window's maximize button shows the layouts.</summary>
    public WhenUse HoverLayouts { get; set; } = WhenUse.Automatic;

    /// <summary>The keys each placement has at first: Ctrl+Win+Alt and an arrow, a letter (as Rectangle's on a Mac) or Backspace; never with Enter, C or O (Narrator, colour filters and the on-screen keyboard are Ctrl+Win and those).</summary>
    public static readonly IReadOnlyDictionary<Placement, string> DefaultKeys = new Dictionary<Placement, string>
    {
        [Placement.LeftHalf] = "Ctrl+Win+Alt+Left", [Placement.RightHalf] = "Ctrl+Win+Alt+Right",
        [Placement.TopHalf] = "Ctrl+Win+Alt+Up", [Placement.BottomHalf] = "Ctrl+Win+Alt+Down",
        [Placement.TopLeft] = "Ctrl+Win+Alt+U", [Placement.TopRight] = "Ctrl+Win+Alt+I",
        [Placement.BottomLeft] = "Ctrl+Win+Alt+J", [Placement.BottomRight] = "Ctrl+Win+Alt+K",
        [Placement.LeftThird] = "Ctrl+Win+Alt+D", [Placement.CenterThird] = "Ctrl+Win+Alt+F", [Placement.RightThird] = "Ctrl+Win+Alt+G",
        [Placement.LeftTwoThirds] = "Ctrl+Win+Alt+E", [Placement.RightTwoThirds] = "Ctrl+Win+Alt+T",
        [Placement.Center] = "Ctrl+Win+Alt+X", [Placement.Maximize] = "Ctrl+Win+Alt+M", [Placement.Restore] = "Ctrl+Win+Alt+Back",
    };

    /// <summary>The keys of a placement now (its first keys if it has none written yet).</summary>
    public string? KeysOf(Placement placement) =>
        Keys.TryGetValue(placement.ToString(), out var keys) ? keys : DefaultKeys.GetValueOrDefault(placement);

    public PlacingSettings Normalize()
    {
        Keys = new Dictionary<string, string?>(Keys ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var name in Keys.Keys.Where(k => !Enum.TryParse<Placement>(k, true, out _)).ToList()) Keys.Remove(name);
        return this;
    }
}
