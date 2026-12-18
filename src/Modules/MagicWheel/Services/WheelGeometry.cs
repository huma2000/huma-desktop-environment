namespace MagicWheel.Services;

/// <summary>
/// Where the slices are: angles in degrees, 0 straight up, growing clockwise (as on the screen). The
/// first ring's slices share the whole circle, the first centred straight up. A submenu's ring sits
/// outside its slice, its slices centred on it. Distances in device-independent pixels from the
/// middle.
/// </summary>
internal static class WheelGeometry
{
    /// <summary>A ring's slices: the first one's start, each one's width, how many.</summary>
    public readonly record struct Arc(double Start, double Sweep, int Count)
    {
        public double CenterOf(int index) => Normal(Start + Sweep * (index + 0.5));

        /// <summary>The slice at <paramref name="angle"/>; null where the ring has none (a submenu's ring is only part of a circle).</summary>
        public int? IndexAt(double angle)
        {
            if (Count == 0) return null;
            var offset = Normal(angle - Start);
            var index = (int)Math.Floor(offset / Sweep);
            return index < Count ? index : null;
        }
    }

    /// <summary>The narrowest a submenu's slice gets, so a long submenu still has slices you can hit.</summary>
    public const double MinChildSweep = 30;

    /// <summary>The first ring: <paramref name="count"/> slices around the whole circle, the first straight up.</summary>
    public static Arc FirstRing(int count)
    {
        if (count <= 0) return new Arc(0, 360, 0);
        var sweep = 360.0 / count;
        return new Arc(Normal(-sweep / 2), sweep, count);
    }

    /// <summary>A submenu's ring: its slices as wide as its parent's (but not narrower than <see cref="MinChildSweep"/>), centred on it, and never more than the whole circle.</summary>
    public static Arc ChildRing(Arc parent, int parentIndex, int count)
    {
        if (count <= 0) return new Arc(0, 360, 0);
        var sweep = Math.Min(360.0 / count, Math.Max(parent.Sweep, MinChildSweep));
        return new Arc(Normal(parent.CenterOf(parentIndex) - sweep * count / 2), sweep, count);
    }

    /// <summary>The angle of a point (pixels or not: only its direction counts) seen from the middle.</summary>
    public static double Angle(double dx, double dy) => Normal(Math.Atan2(dx, -dy) * 180 / Math.PI);

    /// <summary>
    /// Which ring a point at <paramref name="distance"/> is in: -1 the middle, 0 the first ring, and
    /// so on; past the last ring shown counts as the last (a flick goes as far as it likes).
    /// </summary>
    public static int RingAt(double distance, double centerRadius, double ringWidth, int ringsShown)
    {
        if (distance < centerRadius) return -1;
        var ring = (int)Math.Floor((distance - centerRadius) / ringWidth);
        return Math.Min(ring, Math.Max(0, ringsShown - 1));
    }

    public static double Normal(double angle)
    {
        angle %= 360;
        return angle < 0 ? angle + 360 : angle;
    }
}
