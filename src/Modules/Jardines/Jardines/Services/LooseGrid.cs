using Jardines.Models;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>A screen's work area, for laying out loose items (screen pixels).</summary>
internal sealed record LooseScreen(string Device, RECT Work, bool Primary);

/// <summary>
/// Where the loose items of HDE's own desktop go (those in no garden): a grid of cells on each
/// screen's work area, as Explorer's desktop has, kept clear of the gardens. Items keep their cells;
/// a dropped item goes to the free cell nearest the drop; a new one to the first free cell, column
/// by column from the top left of the main screen, as Windows puts new desktop icons. No windows
/// here: it's only the arithmetic, so it can be tested.
/// </summary>
internal static class LooseGrid
{
    /// <summary>A cell's rectangle in screen pixels.</summary>
    public static RECT Cell(LooseScreen screen, POINT size, int col, int row) => new()
    {
        Left = screen.Work.Left + col * size.X,
        Top = screen.Work.Top + row * size.Y,
        Right = screen.Work.Left + (col + 1) * size.X,
        Bottom = screen.Work.Top + (row + 1) * size.Y,
    };

    public static int Cols(LooseScreen screen, POINT size) => Math.Max(1, screen.Work.Width / Math.Max(1, size.X));

    public static int Rows(LooseScreen screen, POINT size) => Math.Max(1, screen.Work.Height / Math.Max(1, size.Y));

    /// <summary>The cell a point is in: on the screen it's on (or the nearest one), kept inside its grid.</summary>
    public static LooseSpot? CellAt(IReadOnlyList<LooseScreen> screens, POINT size, POINT p)
    {
        if (screens.Count == 0 || size.X <= 0 || size.Y <= 0) return null;
        var screen = screens.FirstOrDefault(s => p.X >= s.Work.Left && p.X < s.Work.Right && p.Y >= s.Work.Top && p.Y < s.Work.Bottom)
                     ?? screens.MinBy(s => Distance(s.Work, p))!;
        var col = Math.Clamp((int)Math.Floor((p.X - screen.Work.Left) / (double)size.X), 0, Cols(screen, size) - 1);
        var row = Math.Clamp((int)Math.Floor((p.Y - screen.Work.Top) / (double)size.Y), 0, Rows(screen, size) - 1);
        return new LooseSpot { Monitor = screen.Device, Col = col, Row = row };
    }

    /// <summary>
    /// A cell for each of <paramref name="names"/>: first, those with a cell that's still good
    /// (its screen is there, it's inside the grid, under no garden, and not taken by one before it)
    /// keep it; then those dropped somewhere (<paramref name="anchors"/>, screen pixels) take the
    /// free cell nearest the drop; then those whose cell was lost take the free cell nearest it;
    /// then new ones take the first free cell, column by column on the main screen.
    /// </summary>
    public static Dictionary<string, LooseSpot> Arrange(
        IReadOnlyList<string> names,
        IReadOnlyDictionary<string, LooseSpot> spots,
        IReadOnlyDictionary<string, POINT> anchors,
        IReadOnlyList<LooseScreen> screens,
        POINT size,
        IReadOnlyList<RECT> keepClear)
    {
        var result = new Dictionary<string, LooseSpot>(StringComparer.OrdinalIgnoreCase);
        if (screens.Count == 0 || size.X <= 0 || size.Y <= 0) return result;
        var byDevice = screens.ToDictionary(s => s.Device, StringComparer.OrdinalIgnoreCase);
        var primary = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        var taken = new HashSet<(string, int, int)>(new CellComparer());

        bool Free(LooseScreen s, int col, int row)
        {
            if (col < 0 || row < 0 || col >= Cols(s, size) || row >= Rows(s, size) || taken.Contains((s.Device, col, row))) return false;
            var cell = Cell(s, size, col, row);
            return !keepClear.Any(r => Overlap(r, cell));
        }

        void Take(string name, LooseScreen s, int col, int row)
        {
            taken.Add((s.Device, col, row));
            result[name] = new LooseSpot { Monitor = s.Device, Col = col, Row = row };
        }

        // The free cell nearest (col, row) on this screen, else the first free one on any screen.
        bool Nearest(string name, LooseScreen s, int col, int row)
        {
            var best = (Col: -1, Row: -1, D: long.MaxValue);
            for (var c = 0; c < Cols(s, size); c++)
            {
                for (var r = 0; r < Rows(s, size); r++)
                {
                    if (!Free(s, c, r)) continue;
                    var d = (long)(c - col) * (c - col) * size.X * size.X + (long)(r - row) * (r - row) * size.Y * size.Y;
                    if (d < best.D) best = (c, r, d);
                }
            }
            if (best.Col >= 0)
            {
                Take(name, s, best.Col, best.Row);
                return true;
            }
            return First(name, screens.Where(o => o != s).OrderByDescending(o => o.Primary));
        }

        bool First(string name, IEnumerable<LooseScreen> order)
        {
            foreach (var s in order)
                for (var c = 0; c < Cols(s, size); c++)
                    for (var r = 0; r < Rows(s, size); r++)
                        if (Free(s, c, r))
                        {
                            Take(name, s, c, r);
                            return true;
                        }
            return false;
        }

        var lost = new List<(string Name, LooseSpot Spot)>();
        foreach (var name in names)
        {
            if (anchors.ContainsKey(name) || result.ContainsKey(name)) continue;
            if (!spots.TryGetValue(name, out var spot)) continue;
            if (byDevice.TryGetValue(spot.Monitor, out var s) && Free(s, spot.Col, spot.Row)) Take(name, s, spot.Col, spot.Row);
            else lost.Add((name, spot));
        }
        foreach (var name in names)
        {
            if (result.ContainsKey(name) || !anchors.TryGetValue(name, out var at)) continue;
            if (CellAt(screens, size, at) is { } wanted) Nearest(name, byDevice[wanted.Monitor], wanted.Col, wanted.Row);
        }
        foreach (var (name, spot) in lost)
        {
            if (result.ContainsKey(name)) continue;
            var s = byDevice.GetValueOrDefault(spot.Monitor) ?? primary;
            Nearest(name, s, Math.Min(spot.Col, Cols(s, size) - 1), Math.Min(spot.Row, Rows(s, size) - 1));
        }
        foreach (var name in names)
            if (!result.ContainsKey(name)) First(name, screens.OrderByDescending(s => s.Primary));
        return result;
    }

    private static bool Overlap(RECT a, RECT b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static long Distance(RECT r, POINT p)
    {
        long dx = p.X < r.Left ? r.Left - p.X : p.X >= r.Right ? p.X - r.Right + 1 : 0;
        long dy = p.Y < r.Top ? r.Top - p.Y : p.Y >= r.Bottom ? p.Y - r.Bottom + 1 : 0;
        return dx * dx + dy * dy;
    }

    private sealed class CellComparer : IEqualityComparer<(string Device, int Col, int Row)>
    {
        public bool Equals((string Device, int Col, int Row) a, (string Device, int Col, int Row) b) =>
            a.Col == b.Col && a.Row == b.Row && string.Equals(a.Device, b.Device, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Device, int Col, int Row) c) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(c.Device), c.Col, c.Row);
    }
}
