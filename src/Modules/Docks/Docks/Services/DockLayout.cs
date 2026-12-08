using static Huma.Core.Native.NativeMethods;
using Docks.Models;

namespace Docks.Services;

/// <summary>Where a dock goes on its screen. All results are physical pixels.</summary>
internal static class DockLayout
{
    /// <summary>Whether the dock lies along a horizontal edge (its items in a row).</summary>
    public static bool IsHorizontal(DockEdge edge) => edge is DockEdge.Top or DockEdge.Bottom;

    /// <summary>
    /// The dock's rectangle on <paramref name="monitor"/>'s work area (the screen minus Windows'
    /// taskbar). <paramref name="contentLength"/> and <paramref name="thickness"/>: what its items
    /// need, in physical pixels, along the edge and across it. A dock never gets longer than the edge.
    /// </summary>
    public static RECT Place(MonitorInfo monitor, DockSettings dock, int contentLength, int thickness)
    {
        var area = monitor.Work;
        var horizontal = IsHorizontal(dock.Edge);
        var edgeLength = horizontal ? area.Width : area.Height;
        // A share of the edge, unless the items need more: they win, up to the whole edge.
        var share = dock.LengthPercent is { } percent ? (int)Math.Round(edgeLength * Math.Clamp(percent, 1, 100) / 100.0) : 0;
        var length = Math.Clamp(Math.Max(share, contentLength), 1, edgeLength);

        var start = dock.Align switch
        {
            DockAlign.Start => 0,
            DockAlign.End => edgeLength - length,
            _ => (edgeLength - length) / 2,
        };

        return dock.Edge switch
        {
            DockEdge.Top => Rect(area.Left + start, area.Top, length, thickness),
            DockEdge.Bottom => Rect(area.Left + start, area.Bottom - thickness, length, thickness),
            DockEdge.Left => Rect(area.Left, area.Top + start, thickness, length),
            _ => Rect(area.Right - thickness, area.Top + start, thickness, length),
        };
    }

    private static RECT Rect(int x, int y, int width, int height) =>
        new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
}
