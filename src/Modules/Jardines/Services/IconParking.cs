using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Hiding single desktop icons without hiding files: icons a garden doesn't show right now (it's
/// rolled up, or they're scrolled out of view) are "parked" at a fixed spot far below every
/// monitor. They stay ordinary desktop icons; Explorer just draws them where nobody can see.
///
/// Parked icons are always brought back: when Jardines exits, by the watchdog process if Jardines
/// dies, and on the next start (any icon found at the parking spot is rescued). Because the spot
/// is a fixed position, a rescuer needs nothing but the icon positions to find them.
/// </summary>
public static class IconParking
{
    /// <summary>Desktop-view position of parked icons (fits the 16-bit positions older APIs use).</summary>
    public static readonly POINT Point = new(0, 30000);

    public static bool IsParked(POINT pos, POINT spacing) =>
        Math.Abs(pos.X - Point.X) <= Math.Max(8, spacing.X / 2) &&
        Math.Abs(pos.Y - Point.Y) <= Math.Max(8, spacing.Y / 2);

    /// <summary>Screen rectangle of an icon cell at a desktop-view position.</summary>
    public static RECT Cell(IconSnapshot snap, POINT pos) => new()
    {
        Left = snap.Origin.X + pos.X,
        Top = snap.Origin.Y + pos.Y,
        Right = snap.Origin.X + pos.X + snap.Spacing.X,
        Bottom = snap.Origin.Y + pos.Y + snap.Spacing.Y,
    };

    /// <summary>
    /// Plans moving icons back into view: each one goes to the free icon cell nearest its anchor
    /// (a screen point, e.g. the top-left of its garden), in the order given.
    /// </summary>
    /// <param name="keepClear">Screen areas to avoid (e.g. gardens that stay on screen).</param>
    public static List<(IntPtr Pidl, POINT At)> PlanRescue(
        IconSnapshot snap, DisplaySetup display, IReadOnlyList<(DesktopIcon Icon, POINT AnchorPx)> icons, IReadOnlyList<RECT> keepClear) =>
        PlanMoves(snap, icons.Select(i => (i.Icon, i.AnchorPx, display.Monitors)).ToList(), keepClear);

    /// <summary>
    /// Like <see cref="PlanRescue"/>, but each icon only takes a cell on the screens given for it
    /// (moving icons to another screen must not spill back onto the one they leave).
    /// </summary>
    public static List<(IntPtr Pidl, POINT At)> PlanMoves(
        IconSnapshot snap, IReadOnlyList<(DesktopIcon Icon, POINT AnchorPx, IReadOnlyList<MonitorInfo> Onto)> icons, IReadOnlyList<RECT> keepClear)
    {
        var moves = new List<(IntPtr, POINT)>();
        if (icons.Count == 0 || snap.Spacing.X <= 0 || snap.Spacing.Y <= 0) return moves;

        var moving = icons.Select(i => i.Icon.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var occupied = snap.Icons.Where(i => !moving.Contains(i.Name)).Select(i => Cell(snap, i.Position)).ToList();

        foreach (var (icon, anchor, onto) in icons)
        {
            var from = new POINT(anchor.X - snap.Origin.X, anchor.Y - snap.Origin.Y);
            if (FreeCells.Find(from, snap.Spacing, p => Cell(snap, p), onto, keepClear, occupied, firstRing: 0) is not { } at)
                continue;
            moves.Add((icon.Pidl, at));
            occupied.Add(Cell(snap, at));
        }
        return moves;
    }
}

/// <summary>Finds free spots for icons on the desktop.</summary>
public static class FreeCells
{
    /// <summary>
    /// The nearest icon position (stepping in whole icon cells from <paramref name="from"/>, a
    /// desktop-view position) whose cell is fully on a monitor's work area and clear of the given
    /// areas and other icons.
    /// </summary>
    public static POINT? Find(POINT from, POINT spacing, Func<POINT, RECT> cell, IReadOnlyList<MonitorInfo> monitors,
                              IReadOnlyList<RECT> keepClear, IReadOnlyList<RECT> occupied, int firstRing = 1)
    {
        const int maxRings = 60;
        for (var ring = firstRing; ring <= maxRings; ring++)
        {
            POINT? best = null;
            var bestDist = long.MaxValue;
            for (var dy = -ring; dy <= ring; dy++)
            {
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue; // ring perimeter only
                    var pos = new POINT(from.X + dx * spacing.X, from.Y + dy * spacing.Y);
                    var r = cell(pos);
                    if (!monitors.Any(m => Inside(r, m.Work))) continue;
                    if (keepClear.Any(g => Intersects(g, r)) || occupied.Any(o => Intersects(o, r))) continue;

                    var dist = (long)dx * dx * spacing.X * spacing.X + (long)dy * dy * spacing.Y * spacing.Y;
                    if (dist < bestDist) (best, bestDist) = (pos, dist);
                }
            }
            if (best is not null) return best;
        }
        return null;
    }

    public static bool Contains(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    public static bool Inside(RECT inner, RECT outer) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    public static bool Intersects(RECT a, RECT b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
}
