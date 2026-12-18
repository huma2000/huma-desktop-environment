using static Huma.Core.Native.WindowFrames;

namespace MagicSnap.Services;

/// <summary>Where a window can be put on its screen.</summary>
public enum Placement
{
    LeftHalf, RightHalf, TopHalf, BottomHalf,
    TopLeft, TopRight, BottomLeft, BottomRight,
    LeftThird, CenterThird, RightThird, LeftTwoThirds, RightTwoThirds,
    Center, Maximize, Restore,
}

/// <summary>
/// The geometry of placing: each placement's rectangle in a screen's work area, what pressing the
/// same key again does (left half, two thirds, a third, round again), and which placement a
/// window dragged to a screen's edge or corner gets. No windows: tested alone.
/// </summary>
public static class Placements
{
    /// <summary>The frame for <paramref name="placement"/> in <paramref name="work"/>; <paramref name="size"/>: the window's (for Center). Null for Maximize and Restore (no rectangle of their own).</summary>
    public static RECT? Frame(Placement placement, RECT work, (int Width, int Height) size = default)
    {
        int l = work.Left, t = work.Top, r = work.Right, b = work.Bottom, w = r - l, h = b - t;
        int midX = l + w / 2, midY = t + h / 2, third = l + w / 3, twoThirds = l + w * 2 / 3;
        return placement switch
        {
            Placement.LeftHalf => R(l, t, midX, b),
            Placement.RightHalf => R(midX, t, r, b),
            Placement.TopHalf => R(l, t, r, midY),
            Placement.BottomHalf => R(l, midY, r, b),
            Placement.TopLeft => R(l, t, midX, midY),
            Placement.TopRight => R(midX, t, r, midY),
            Placement.BottomLeft => R(l, midY, midX, b),
            Placement.BottomRight => R(midX, midY, r, b),
            Placement.LeftThird => R(l, t, third, b),
            Placement.CenterThird => R(third, t, twoThirds, b),
            Placement.RightThird => R(twoThirds, t, r, b),
            Placement.LeftTwoThirds => R(l, t, twoThirds, b),
            Placement.RightTwoThirds => R(third, t, r, b),
            Placement.Center => Centered(work, size),
            _ => null,
        };
    }

    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    /// <summary>The window's size (no bigger than the screen; a sixth of it at least) in the middle of the screen.</summary>
    private static RECT Centered(RECT work, (int Width, int Height) size)
    {
        int w = work.Right - work.Left, h = work.Bottom - work.Top;
        var width = Math.Clamp(size.Width > 0 ? size.Width : w * 2 / 3, Math.Min(w, Math.Max(w / 6, 200)), w);
        var height = Math.Clamp(size.Height > 0 ? size.Height : h * 2 / 3, Math.Min(h, Math.Max(h / 6, 150)), h);
        var left = work.Left + (w - width) / 2;
        var top = work.Top + (h - height) / 2;
        return R(left, top, left + width, top + height);
    }

    /// <summary>
    /// The same key pressed for a window already there: the left and right halves go on to two
    /// thirds, then a third, then the half again (as Rectangle and Magnet do). Others stay.
    /// </summary>
    public static Placement Next(Placement asked, Placement? now) => (asked, now) switch
    {
        (Placement.LeftHalf, Placement.LeftHalf) => Placement.LeftTwoThirds,
        (Placement.LeftHalf, Placement.LeftTwoThirds) => Placement.LeftThird,
        (Placement.RightHalf, Placement.RightHalf) => Placement.RightTwoThirds,
        (Placement.RightHalf, Placement.RightTwoThirds) => Placement.RightThird,
        _ => asked,
    };

    /// <summary>Which placement <paramref name="frame"/> is in <paramref name="work"/> (within a few pixels), if any.</summary>
    public static Placement? Which(RECT frame, RECT work)
    {
        foreach (var p in Enum.GetValues<Placement>())
            if (p != Placement.Center && Frame(p, work) is { } f && Near(f, frame)) return p;
        return null;
    }

    public static bool Near(RECT a, RECT b, int slack = 3) =>
        Math.Abs(a.Left - b.Left) <= slack && Math.Abs(a.Top - b.Top) <= slack && Math.Abs(a.Right - b.Right) <= slack && Math.Abs(a.Bottom - b.Bottom) <= slack;

    /// <summary>How far from a corner, along an edge, the pointer counts as in the corner (pixels at 100 %).</summary>
    public const int CornerReach = 60;

    /// <summary>
    /// Where a window being dragged goes if dropped with the pointer at <paramref name="x"/>,
    /// <paramref name="y"/>: the top edge maximizes, the left and right edges take halves, their ends
    /// quarters. Only edges with no screen beyond (<paramref name="open"/> says which are: left, top,
    /// right, bottom) count, where the pointer stops. Null: nowhere in particular.
    /// </summary>
    public static Placement? DragZone(int x, int y, RECT screen, (bool Left, bool Top, bool Right, bool Bottom) open, double scale = 1)
    {
        var reach = (int)(CornerReach * scale);
        // The pointer stops on the screen's last pixel row or column when there's no screen beyond.
        bool atLeft = open.Left && x <= screen.Left;
        bool atRight = open.Right && x >= screen.Right - 1;
        bool atTop = open.Top && y <= screen.Top;
        bool nearTop = y < screen.Top + reach, nearBottom = y >= screen.Bottom - reach;
        bool nearLeft = x < screen.Left + reach, nearRight = x >= screen.Right - reach;
        if (atLeft) return nearTop ? Placement.TopLeft : nearBottom ? Placement.BottomLeft : Placement.LeftHalf;
        if (atRight) return nearTop ? Placement.TopRight : nearBottom ? Placement.BottomRight : Placement.RightHalf;
        if (atTop) return nearLeft ? Placement.TopLeft : nearRight ? Placement.TopRight : Placement.Maximize;
        return null;
    }
}
