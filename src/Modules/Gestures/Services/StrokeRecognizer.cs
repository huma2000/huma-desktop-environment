namespace Gestures.Services;

/// <summary>
/// Turns the path of a sign drawn with the mouse into its strokes: "DR" is down, then right. Each
/// step of the path goes up, down, left or right (whichever it moved most); steps the same way
/// make a stroke, and strokes too short to be meant (a wobble, a corner cut) are left out. No
/// interface, no Windows: tested alone.
/// </summary>
internal sealed class StrokeRecognizer
{
    /// <summary>A sign has at most this many strokes; a longer one is no sign.</summary>
    public const int MaxStrokes = 6;

    /// <summary>The steps it is cut into, and the shortest stroke kept (pixels at 100 %).</summary>
    public const double Step = 14, MinStroke = 32;

    /// <summary>A stroke shorter than this share of the longest one is a wobble.</summary>
    public const double MinShare = 0.2;

    private readonly double _scale;
    private readonly List<(char Way, double Length)> _runs = new();
    private double _anchorX, _anchorY;
    private bool _started;

    /// <param name="scale">Pixels per pixel at 100 % (the screen's scale), so a sign is the same size on every screen.</param>
    public StrokeRecognizer(double scale = 1) => _scale = scale <= 0 ? 1 : scale;

    /// <summary>How far the pointer has gone from where it started, the longest way (pixels).</summary>
    public double Extent { get; private set; }
    private double _startX, _startY;

    public void Reset()
    {
        _runs.Clear();
        _started = false;
        Extent = 0;
    }

    /// <summary>The pointer at (<paramref name="x"/>, <paramref name="y"/>), in screen pixels (y grows downwards).</summary>
    public void Add(double x, double y)
    {
        if (!_started)
        {
            _started = true;
            _anchorX = _startX = x;
            _anchorY = _startY = y;
            return;
        }
        Extent = Math.Max(Extent, Math.Max(Math.Abs(x - _startX), Math.Abs(y - _startY)));
        var dx = x - _anchorX;
        var dy = y - _anchorY;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < Step * _scale) return;
        var way = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? 'R' : 'L') : (dy > 0 ? 'D' : 'U');
        if (_runs.Count > 0 && _runs[^1].Way == way) _runs[^1] = (way, _runs[^1].Length + length);
        else _runs.Add((way, length));
        _anchorX = x;
        _anchorY = y;
    }

    /// <summary>The strokes so far ("" for none, null if there are too many to be a sign).</summary>
    public string? Strokes => Read(_runs, _scale);

    /// <summary>The strokes from the steps' runs: short ones left out, the same way twice in a row joined.</summary>
    internal static string? Read(IReadOnlyList<(char Way, double Length)> runs, double scale = 1)
    {
        if (runs.Count == 0) return "";
        var longest = runs.Max(r => r.Length);
        var shortest = Math.Max(MinStroke * scale, longest * MinShare);
        var strokes = new System.Text.StringBuilder();
        foreach (var (way, length) in runs)
        {
            if (length < shortest) continue;
            if (strokes.Length > 0 && strokes[^1] == way) continue;
            strokes.Append(way);
            if (strokes.Length > MaxStrokes) return null;
        }
        return strokes.ToString();
    }

    /// <summary>The strokes as arrows ("DR": "↓→").</summary>
    public static string Arrows(string strokes) =>
        new(strokes.Select(c => c switch { 'U' => '↑', 'D' => '↓', 'L' => '←', 'R' => '→', _ => '?' }).ToArray());
}
