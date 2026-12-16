namespace Gardens.Services;

/// <summary>
/// The edges and corners a garden is resized by, and the pointer each shows. Windows does this for
/// ordinary windows, but only for those with a sizing frame, which gardens don't have (it's what
/// Windows Snap keys on).
/// </summary>
internal static class GardenEdges
{
    /// <summary>What WM_NCHITTEST answers for each edge and corner.</summary>
    public const int None = 0, Left = 10, Right = 11, Top = 12, TopLeft = 13, TopRight = 14, Bottom = 15, BottomLeft = 16, BottomRight = 17;

    /// <summary>
    /// The edge or corner at (<paramref name="x"/>, <paramref name="y"/>), from the window's top left;
    /// <see cref="None"/> inside. <paramref name="band"/>: how deep the edges are; <paramref name="corner"/>:
    /// how far along them a corner reaches. <paramref name="sidesOnly"/>: a rolled-up garden only gets
    /// wider or narrower.
    /// </summary>
    public static int At(int x, int y, int width, int height, int band, int corner, bool sidesOnly)
    {
        if (x < 0 || y < 0 || x >= width || y >= height) return None;
        bool left = x < band, right = x >= width - band, top = y < band, bottom = y >= height - band;
        if (sidesOnly) return left ? Left : right ? Right : None;
        if (!left && !right && !top && !bottom) return None;
        // On an edge and near its end: the corner. Never more than a third of a small garden's side.
        int across = Math.Min(corner, width / 3), down = Math.Min(corner, height / 3);
        left |= x < across;
        right |= x >= width - across;
        top |= y < down;
        bottom |= y >= height - down;
        return (left, right, top, bottom) switch
        {
            (true, _, true, _) => TopLeft,
            (_, true, true, _) => TopRight,
            (true, _, _, true) => BottomLeft,
            (_, true, _, true) => BottomRight,
            (true, _, _, _) => Left,
            (_, true, _, _) => Right,
            (_, _, true, _) => Top,
            _ => Bottom,
        };
    }

    /// <summary>The system pointer (IDC_…) for an edge or corner; null for anywhere else.</summary>
    public static int? Cursor(int edge) => edge switch
    {
        Left or Right => 32644,              // IDC_SIZEWE
        Top or Bottom => 32645,              // IDC_SIZENS
        TopLeft or BottomRight => 32642,     // IDC_SIZENWSE
        TopRight or BottomLeft => 32643,     // IDC_SIZENESW
        _ => null,
    };
}
