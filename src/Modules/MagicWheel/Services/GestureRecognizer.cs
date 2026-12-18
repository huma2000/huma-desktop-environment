using MagicWheel.Models;

namespace MagicWheel.Services;

/// <summary>
/// Tells a gesture from the pointer's path (screen pixels, milliseconds). Fed every move while no
/// button is down; only the last moments count, so ordinary pointing never adds up to one. Made to
/// be strict: a gesture has to be quick and clearly shaped. No interface, no Windows: tested alone.
/// </summary>
internal sealed class GestureRecognizer
{
    /// <summary>How long a gesture may take.</summary>
    public const int CircleMs = 900, ShakeMs = 700;

    /// <summary>A circle at least this wide and tall (and no bigger than <see cref="MaxCircle"/>).</summary>
    public const int MinCircle = 50, MaxCircle = 700;

    /// <summary>A shake: this many turns back, each stroke at least this long.</summary>
    public const int ShakeTurns = 4, MinStroke = 30;

    private readonly record struct Sample(double X, double Y, long Ms);

    private readonly List<Sample> _path = new();
    private long _quietUntil;

    public WheelGesture Watching { get; set; }

    /// <summary>A move to (<paramref name="x"/>, <paramref name="y"/>) at <paramref name="ms"/>; true when it completes the gesture.</summary>
    public bool Add(double x, double y, long ms)
    {
        if (Watching == WheelGesture.None) return false;
        if (_path.Count > 0)
        {
            var last = _path[^1];
            if (ms < last.Ms || ms - last.Ms > 250) _path.Clear(); // a pause: a new path
            else if (Math.Abs(x - last.X) + Math.Abs(y - last.Y) < 3) return false; // too small a step to tell anything
        }
        _path.Add(new Sample(x, y, ms));
        var keep = Watching == WheelGesture.Circle ? CircleMs : ShakeMs;
        while (_path.Count > 0 && ms - _path[0].Ms > keep) _path.RemoveAt(0);
        if (ms < _quietUntil) return false;
        var found = Watching == WheelGesture.Circle ? IsCircle() : IsShake();
        if (!found) return false;
        _path.Clear();
        _quietUntil = ms + 600; // the end of a gesture isn't the start of another
        return true;
    }

    public void Reset() => _path.Clear();

    /// <summary>The path turned a whole way round (by its direction), was round enough and came back near its start.</summary>
    private bool IsCircle()
    {
        if (_path.Count < 8) return false;
        double turned = 0;
        for (var start = _path.Count - 2; start >= 1; start--)
        {
            var a = Math.Atan2(_path[start].Y - _path[start - 1].Y, _path[start].X - _path[start - 1].X);
            var b = Math.Atan2(_path[start + 1].Y - _path[start].Y, _path[start + 1].X - _path[start].X);
            var d = b - a;
            while (d > Math.PI) d -= 2 * Math.PI;
            while (d < -Math.PI) d += 2 * Math.PI;
            turned += d;
            if (Math.Abs(turned) < 2 * Math.PI * 0.92) continue;
            // From here (start - 1) to the end it went round: is it a circle, not a scribble?
            var part = _path.Skip(start - 1).ToList();
            var (minX, maxX, minY, maxY) = (part.Min(p => p.X), part.Max(p => p.X), part.Min(p => p.Y), part.Max(p => p.Y));
            var (w, h) = (maxX - minX, maxY - minY);
            if (w < MinCircle || h < MinCircle || w > MaxCircle || h > MaxCircle) return false;
            if (Math.Max(w, h) / Math.Min(w, h) > 2.2) return false; // too flat to be a circle
            var (cx, cy, r) = ((minX + maxX) / 2, (minY + maxY) / 2, (w + h) / 4);
            // Every point near the circle's line: not in the middle, not far out.
            if (part.Any(p => Distance(p.X - cx, p.Y - cy) < r * 0.45 || Distance(p.X - cx, p.Y - cy) > r * 1.6)) return false;
            return Distance(part[^1].X - part[0].X, part[^1].Y - part[0].Y) < r * 1.1;
        }
        return false;
    }

    /// <summary>Strokes left and right, turning back often, staying level.</summary>
    private bool IsShake()
    {
        if (_path.Count < 6) return false;
        var turns = 0;
        var direction = 0;
        var strokeStart = _path[0].X;
        double minY = _path[0].Y, maxY = _path[0].Y, minX = _path[0].X, maxX = _path[0].X;
        for (var i = 1; i < _path.Count; i++)
        {
            var p = _path[i];
            (minY, maxY, minX, maxX) = (Math.Min(minY, p.Y), Math.Max(maxY, p.Y), Math.Min(minX, p.X), Math.Max(maxX, p.X));
            var dx = p.X - _path[i - 1].X;
            if (dx == 0) continue;
            var now = Math.Sign(dx);
            if (direction == 0) direction = now;
            else if (now != direction)
            {
                if (Math.Abs(_path[i - 1].X - strokeStart) >= MinStroke) turns++;
                strokeStart = _path[i - 1].X;
                direction = now;
            }
        }
        return turns >= ShakeTurns && maxY - minY < Math.Max(MinStroke, (maxX - minX) * 0.5);
    }

    private static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}
