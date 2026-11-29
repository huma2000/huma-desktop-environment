using Jardines.Models;
using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Snaps a garden being moved or resized to the screen edges, to other gardens and to a grid.
/// Works on the visible garden rectangle (without the invisible resize frame), in screen pixels.
/// </summary>
public static class Snapping
{
    private const double ThresholdDip = 10;
    /// <summary>Space left between gardens snapped side by side.</summary>
    private const double GapDip = 8;

    public enum Edge { None, Left, Right, Top, Bottom }

    /// <summary>Which edges a WM_SIZING "wParam" moves.</summary>
    public static (Edge X, Edge Y) SizingEdges(int wmsz) => wmsz switch
    {
        1 => (Edge.Left, Edge.None),
        2 => (Edge.Right, Edge.None),
        3 => (Edge.None, Edge.Top),
        4 => (Edge.Left, Edge.Top),
        5 => (Edge.Right, Edge.Top),
        6 => (Edge.None, Edge.Bottom),
        7 => (Edge.Left, Edge.Bottom),
        8 => (Edge.Right, Edge.Bottom),
        _ => (Edge.None, Edge.None),
    };

    /// <param name="r">Proposed visible rectangle.</param>
    /// <param name="moving">True when moving (both edges shift together); false when resizing.</param>
    /// <param name="edges">For resizing: the edges being dragged.</param>
    public static RECT Snap(RECT r, bool moving, (Edge X, Edge Y) edges, double scale,
                            IReadOnlyList<RECT> others, DisplaySetup display, AppConfig config)
    {
        if (!config.SnapToEdges && !config.SnapToGardens && !config.SnapToGrid) return r;

        var threshold = (int)Math.Round(ThresholdDip * scale);
        var gap = (int)Math.Round(GapDip * scale);
        var work = display.FromRect(r).Work;

        var xs = new List<int>();
        var ys = new List<int>();
        if (config.SnapToEdges)
        {
            xs.Add(work.Left);
            xs.Add(work.Right);
            ys.Add(work.Top);
            ys.Add(work.Bottom);
        }
        if (config.SnapToGardens)
        {
            foreach (var o in others)
            {
                // Only gardens alongside this one count (overlapping in the other direction).
                if (o.Top - threshold < r.Bottom && r.Top - threshold < o.Bottom)
                    xs.AddRange(new[] { o.Left, o.Right, o.Left - gap, o.Right + gap });
                if (o.Left - threshold < r.Right && r.Left - threshold < o.Right)
                    ys.AddRange(new[] { o.Top, o.Bottom, o.Top - gap, o.Bottom + gap });
            }
        }
        var grid = config.SnapToGrid ? Math.Max(2, (int)Math.Round(Math.Clamp(config.GridSize, 4, 200) * scale)) : 0;

        int Best(int value, List<int> lines, int origin)
        {
            var best = value;
            var bestDist = threshold + 1;
            foreach (var line in lines)
            {
                var d = Math.Abs(line - value);
                if (d < bestDist) (best, bestDist) = (line, d);
            }
            if (bestDist > threshold && grid > 0) best = origin + (int)Math.Round((value - origin) / (double)grid) * grid;
            return best;
        }

        if (moving)
        {
            // Snap whichever edge gets closer; the size stays the same.
            var dl = Best(r.Left, xs, work.Left) - r.Left;
            var dr = Best(r.Right, xs, work.Left) - r.Right;
            var dx = Math.Abs(dl) <= Math.Abs(dr) ? dl : dr;
            var dt = Best(r.Top, ys, work.Top) - r.Top;
            var db = Best(r.Bottom, ys, work.Top) - r.Bottom;
            var dy = Math.Abs(dt) <= Math.Abs(db) ? dt : db;
            return new RECT { Left = r.Left + dx, Right = r.Right + dx, Top = r.Top + dy, Bottom = r.Bottom + dy };
        }

        var s = r;
        if (edges.X == Edge.Left) s.Left = Best(r.Left, xs, work.Left);
        if (edges.X == Edge.Right) s.Right = Best(r.Right, xs, work.Left);
        if (edges.Y == Edge.Top) s.Top = Best(r.Top, ys, work.Top);
        if (edges.Y == Edge.Bottom) s.Bottom = Best(r.Bottom, ys, work.Top);
        // Never snap a garden smaller than it can be.
        return s.Width >= (int)(100 * scale) && s.Height >= (int)(30 * scale) ? s : r;
    }
}
