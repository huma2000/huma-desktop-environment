using static Huma.Core.Native.NativeMethods;
using MagicDocks.Models;

namespace MagicDocks.Services;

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
    public static RECT Place(MonitorInfo monitor, DockSettings dock, int contentLength, int thickness) =>
        Place(monitor.Work, dock, contentLength, thickness);

    /// <summary>The smallest the items are squeezed to, as a share of their size.</summary>
    public const double SmallestSqueeze = 0.35;

    /// <summary>
    /// Where the open windows go among a dock's items: after them, but before a notification area at
    /// the end (and the clock, other widgets or the show-desktop button past it), as on the taskbar.
    /// </summary>
    public static int RunningIndex(IReadOnlyList<DockItem> items)
    {
        var index = items.Count;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (items[i].Kind == DockItemKind.NotificationArea) index = i;
            else if (items[i].Kind is not (DockItemKind.Widget or DockItemKind.ShowDesktop or DockItemKind.Separator)) break;
        }
        return index;
    }

    /// <summary>
    /// How much the items shrink so the dock fits its edge, as the taskbar squeezes its buttons:
    /// 1 when everything fits. <paramref name="need"/>: the whole dock's length; <paramref name="items"/>:
    /// the part of it the items take (the rest, tabs and padding, keeps its size); <paramref name="room"/>:
    /// the edge's length.
    /// </summary>
    public static double Squeeze(double need, double items, double room)
    {
        if (need <= room || items <= 0) return 1;
        return Math.Clamp((room - (need - items)) / items, SmallestSqueeze, 1);
    }

    /// <summary>How long a dock is: a share of its edge, unless the items need more (they win, up to the whole edge).</summary>
    public static int Length(int edgeLength, int? percent, int content)
    {
        var share = percent is { } p ? (int)Math.Round(edgeLength * Math.Clamp(p, 1, 100) / 100.0) : 0;
        return Math.Clamp(Math.Max(share, content), 1, Math.Max(1, edgeLength));
    }

    /// <summary>The same within <paramref name="area"/> (a reserved band, say).</summary>
    public static RECT Place(RECT area, DockSettings dock, int contentLength, int thickness)
    {
        var horizontal = IsHorizontal(dock.Edge);
        var edgeLength = horizontal ? area.Width : area.Height;
        // Floating: as long as its items, wherever it was left.
        var length = Length(edgeLength, dock.Floating ? null : dock.FullEdge ? 100 : dock.LengthPercent, contentLength);
        if (dock.Floating)
        {
            var (width, height) = horizontal ? (length, thickness) : (thickness, length);
            var (x, y) = Views.DesktopWidgetPlace.At(dock.X, dock.Y, width, height, area);
            return Rect(x, y, width, height);
        }

        var start = dock.Along is { } along ? (int)Math.Round((edgeLength - length) * Math.Clamp(along, 0, 1)) : dock.Align switch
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

    /// <summary>
    /// The band to ask Windows to keep clear (an app bar): the whole edge of the screen,
    /// <paramref name="thickness"/> deep. Windows then moves it off the taskbar and other app bars.
    /// </summary>
    public static RECT Band(RECT bounds, DockEdge edge, int thickness) => edge switch
    {
        DockEdge.Top => Rect(bounds.Left, bounds.Top, bounds.Width, thickness),
        DockEdge.Bottom => Rect(bounds.Left, bounds.Bottom - thickness, bounds.Width, thickness),
        DockEdge.Left => Rect(bounds.Left, bounds.Top, thickness, bounds.Height),
        _ => Rect(bounds.Right - thickness, bounds.Top, thickness, bounds.Height),
    };

    /// <summary>After Windows moved a band (off the taskbar): <paramref name="thickness"/> deep again, from its outer side.</summary>
    public static RECT Fit(RECT band, DockEdge edge, int thickness) => edge switch
    {
        DockEdge.Top => band with { Bottom = band.Top + thickness },
        DockEdge.Bottom => band with { Top = band.Bottom - thickness },
        DockEdge.Left => band with { Right = band.Left + thickness },
        _ => band with { Left = band.Right - thickness },
    };

    /// <summary>
    /// A hidden dock: only a <paramref name="peek"/>-pixel strip of it, along its edge. Shrunk
    /// rather than moved past the edge, which would show it on a screen next to this one.
    /// </summary>
    public static RECT Hidden(RECT r, DockEdge edge, int peek) => edge switch
    {
        DockEdge.Top => r with { Bottom = r.Top + peek },
        DockEdge.Bottom => r with { Top = r.Bottom - peek },
        DockEdge.Left => r with { Right = r.Left + peek },
        _ => r with { Left = r.Right - peek },
    };

    private static RECT Rect(int x, int y, int width, int height) =>
        new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
}
