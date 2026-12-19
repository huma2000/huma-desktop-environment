using MagicDocks.Models;
using static Huma.Core.Native.NativeMethods;

namespace MagicDocks.Services;

/// <summary>Where a dock is: on an edge, or floating.</summary>
/// <param name="Align">On an edge: where, unless <paramref name="Along"/> says exactly.</param>
/// <param name="Along">On an edge: how far along it, 0 (its start) to 1 (its end).</param>
/// <param name="X">Floating: how far across the screen, 0 to 1 (and <paramref name="Y"/> down it).</param>
internal sealed record DockSpot(DockEdge Edge, bool Floating, DockAlign Align, double? Along, double X, double Y)
{
    public static DockSpot Of(DockSettings dock) => new(dock.Edge, dock.Floating, dock.Align, dock.Along, dock.X, dock.Y);

    public void ApplyTo(DockSettings dock) =>
        (dock.Edge, dock.Floating, dock.Align, dock.Along, dock.X, dock.Y) = (Edge, Floating, Align, Along, X, Y);
}

/// <summary>Dragging a dock: where it stays if let go here. Physical pixels, except where said.</summary>
internal static class DockDrag
{
    /// <summary>How near an edge the pointer takes the dock to it, in device-independent pixels.</summary>
    public const double EdgeReach = 36;

    /// <summary>How near the middle or an end of the edge a dock goes exactly there.</summary>
    public const double AlignReach = 14;

    /// <summary>
    /// The edge of <paramref name="work"/> the pointer is at, or null. In a corner, the one the dock
    /// lies along already (<paramref name="horizontal"/>) wins: it's being moved along that edge.
    /// </summary>
    public static DockEdge? EdgeAt(POINT pointer, RECT work, double scale, bool horizontal)
    {
        var near = new (DockEdge Edge, int Distance)[]
            {
                (DockEdge.Left, pointer.X - work.Left), (DockEdge.Right, work.Right - pointer.X),
                (DockEdge.Top, pointer.Y - work.Top), (DockEdge.Bottom, work.Bottom - pointer.Y),
            }
            .Where(e => e.Distance <= EdgeReach * scale)
            .OrderBy(e => DockLayout.IsHorizontal(e.Edge) == horizontal ? 0 : 1).ThenBy(e => e.Distance).ToList();
        return near.Count == 0 ? null : near[0].Edge;
    }

    /// <summary>
    /// Where the dock stays. <paramref name="frame"/>: where it's being held now; <paramref name="content"/>:
    /// the length its items need; <paramref name="grab"/>: how far along the dock the pointer holds it.
    /// </summary>
    public static DockSpot Drop(DockSettings dock, POINT pointer, RECT frame, int grab, int content, RECT work, double scale)
    {
        var horizontal = DockLayout.IsHorizontal(dock.Edge);
        var spot = DockSpot.Of(dock);
        if (EdgeAt(pointer, work, scale, horizontal) is not { } edge)
        {
            // Floating: as long as its items, held where it was. It keeps its direction, and opens
            // things (tabs, previews, menus) towards the screen's middle.
            var length = DockLayout.Length(horizontal ? work.Width : work.Height, null, content);
            if (horizontal && frame.Width != length) frame = Shrunk(frame, pointer, grab, length, horizontal);
            else if (!horizontal && frame.Height != length) frame = Shrunk(frame, pointer, grab, length, horizontal);
            var (x, y) = Views.DesktopWidgetPlace.Share(frame, work);
            var side = horizontal
                ? frame.Top + frame.Bottom >= work.Top + work.Bottom ? DockEdge.Bottom : DockEdge.Top
                : frame.Left + frame.Right >= work.Left + work.Right ? DockEdge.Right : DockEdge.Left;
            return spot with { Floating = true, Edge = side, X = x, Y = y };
        }

        var along = DockLayout.IsHorizontal(edge);
        var edgeLength = along ? work.Width : work.Height;
        var room = edgeLength - DockLayout.Length(edgeLength, dock.FullEdge ? 100 : dock.LengthPercent, content);
        var start = (along ? pointer.X - work.Left : pointer.Y - work.Top) - Math.Min(grab, edgeLength - room);
        spot = spot with { Floating = false, Edge = edge };
        if (room <= 0) return spot; // it fills the edge
        spot = spot with { Along = null };
        var reach = AlignReach * scale;
        if (Math.Abs(start - room / 2.0) <= reach) return spot with { Align = DockAlign.Center };
        if (start <= reach) return spot with { Align = DockAlign.Start };
        if (start >= room - reach) return spot with { Align = DockAlign.End };
        return spot with { Along = Math.Round((double)start / room, 4) };
    }

    /// <summary>The dock as long as it will be, still under the pointer (it filled a share of its edge before).</summary>
    private static RECT Shrunk(RECT frame, POINT pointer, int grab, int length, bool horizontal)
    {
        var start = (horizontal ? pointer.X : pointer.Y) - Math.Min(grab, length);
        return horizontal ? frame with { Left = start, Right = start + length } : frame with { Top = start, Bottom = start + length };
    }

    /// <summary>The work area with the band this dock keeps clear itself given back: the dock may go there.</summary>
    public static RECT WithBand(RECT work, RECT? band, DockEdge edge)
    {
        if (band is not { } b) return work;
        // Only if it's right at this work area's edge: another screen's band changes nothing here.
        var across = DockLayout.IsHorizontal(edge) ? b.Left < work.Right && b.Right > work.Left : b.Top < work.Bottom && b.Bottom > work.Top;
        if (!across) return work;
        return edge switch
        {
            DockEdge.Top when b.Bottom == work.Top => work with { Top = b.Top },
            DockEdge.Bottom when b.Top == work.Bottom => work with { Bottom = b.Bottom },
            DockEdge.Left when b.Right == work.Left => work with { Left = b.Left },
            DockEdge.Right when b.Left == work.Right => work with { Right = b.Right },
            _ => work,
        };
    }
}
