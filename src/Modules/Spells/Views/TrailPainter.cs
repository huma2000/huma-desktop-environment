using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Spells.Models;

namespace Spells.Views;

/// <summary>
/// Draws a spell being cast in one of the <see cref="TrailStyle"/>s: the path itself (a line, a
/// glow, a comet's tail, a rainbow) and, for some styles, sparks, bubbles or stars thrown off along
/// it that fade away. Used by the trail over the screen and by the try-it box in Settings. It only
/// redraws while something changes, at most once a frame, and stops as soon as all is still.
/// </summary>
internal sealed class TrailPainter : FrameworkElement
{
    private const int MaxPoints = 5000, MaxParticles = 400, CometPoints = 60;

    private struct Particle
    {
        public double X, Y, Vx, Vy, Age, Life, Size, Spin;
        public int Tint; // 0: the accent, 1: white, 2: gold
    }

    private readonly List<Point> _points = new();
    private readonly List<Particle> _particles = new();
    private readonly Random _random = new();
    private readonly Stopwatch _clock = new();
    private double _lastTime, _sinceEmit;
    private bool _dirty, _running;
    private Color _accent = Color.FromRgb(0x4A, 0x90, 0xE2);
    private SolidColorBrush[] _tints = [];
    private Pen[] _pens = [];        // the path's pens for the style, made again when the accent changes
    private Pen? _bubblePen;
    private Pen?[] _cometPens = new Pen?[CometPoints + 1];
    private StreamGeometry? _path;   // the whole path, made again only when it changes (not for every frame of particles)

    private static readonly Geometry Star = MakeStar();

    /// <summary>The rainbow's pens, a hue every 18 degrees (a stretch of 6 points each).</summary>
    private static readonly Pen[] RainbowPens = Enumerable.Range(0, 20).Select(i => PathPen(Frozen(Hue(i * 18)), 5)).ToArray();

    public TrailPainter()
    {
        IsHitTestVisible = false;
        Tints();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>How the trail looks.</summary>
    public TrailStyle Look { get; set; } = TrailStyle.Line;

    /// <summary>The points of the path and the particles alive now (for the tests).</summary>
    internal int PointCount => _points.Count;
    internal int ParticleCount => _particles.Count;

    /// <summary>The colour the trail is drawn in (the theme's accent).</summary>
    public Color Accent
    {
        get => _accent;
        set
        {
            if (_accent == value) return;
            _accent = value;
            Tints();
            Changed();
        }
    }

    private void Tints()
    {
        _tints = [Frozen(_accent), Frozen(Colors.White), Frozen(Color.FromRgb(0xFF, 0xD2, 0x5A))];
        _pens = [PathPen(_tints[0], 16), PathPen(_tints[0], 8), PathPen(_tints[1], 2.5), PathPen(_tints[0], 2), PathPen(_tints[0], 4)];
        _bubblePen = new Pen(_tints[0], 1.4);
        _bubblePen.Freeze();
        Array.Clear(_cometPens);
    }

    private static Pen PathPen(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Everything drawn so far, gone.</summary>
    public void Reset()
    {
        _points.Clear();
        _particles.Clear();
        _path = null;
        _sinceEmit = 1000; // the first stretch throws one off at once
        Changed();
    }

    /// <summary>The path moved on to <paramref name="at"/> (in this element's own units).</summary>
    public void Add(Point at)
    {
        var from = _points.Count > 0 ? _points[^1] : at;
        if (_points.Count < MaxPoints)
        {
            _points.Add(at);
            _path = null;
        }
        Emit(from, at);
        Changed();
    }

    /// <summary>Everything moved by (<paramref name="dx"/>, <paramref name="dy"/>): the window under it moved the other way.</summary>
    public void Offset(double dx, double dy)
    {
        for (var i = 0; i < _points.Count; i++) _points[i] = new Point(_points[i].X + dx, _points[i].Y + dy);
        _path = null;
        for (var i = 0; i < _particles.Count; i++)
        {
            var p = _particles[i];
            p.X += dx;
            p.Y += dy;
            _particles[i] = p;
        }
        Changed();
    }

    // ------------------------------------------------------------ particles

    /// <summary>Sparks, bubbles or stars along the stretch just drawn: more the faster it moves.</summary>
    private void Emit(Point from, Point to)
    {
        var spacing = Look switch { TrailStyle.Sparks => 5.0, TrailStyle.Bubbles => 14.0, TrailStyle.Stars => 16.0, _ => 0 };
        if (spacing == 0) return;
        var length = (to - from).Length;
        if (length == 0) return;
        // _sinceEmit: how far the path has gone since the last one; the next one comes after `spacing`.
        var next = Math.Max(0, spacing - _sinceEmit);
        while (next <= length)
        {
            var at = from + (to - from) * (next / length);
            if (_particles.Count >= MaxParticles) _particles.RemoveAt(0);
            _particles.Add(Look switch
            {
                TrailStyle.Sparks => Spark(at),
                TrailStyle.Bubbles => Bubble(at),
                _ => StarAt(at),
            });
            next += spacing;
        }
        _sinceEmit = length - (next - spacing);
    }

    private double Between(double a, double b) => a + _random.NextDouble() * (b - a);

    private Particle Spark(Point at)
    {
        var angle = Between(0, Math.PI * 2);
        var speed = Between(60, 260);
        return new Particle { X = at.X, Y = at.Y, Vx = Math.Cos(angle) * speed, Vy = Math.Sin(angle) * speed - 40, Life = Between(0.35, 0.8), Size = Between(1.2, 2.8), Tint = _random.Next(3) };
    }

    private Particle Bubble(Point at) =>
        new() { X = at.X + Between(-6, 6), Y = at.Y + Between(-6, 6), Vx = Between(-12, 12), Vy = Between(-70, -30), Life = Between(1.0, 1.8), Size = Between(3, 7), Tint = 0 };

    private Particle StarAt(Point at) =>
        new() { X = at.X + Between(-10, 10), Y = at.Y + Between(-10, 10), Vx = Between(-15, 15), Vy = Between(-25, 10), Life = Between(0.7, 1.3), Size = Between(4, 9), Spin = Between(-3, 3), Tint = _random.Next(2) + 1 };

    // ------------------------------------------------------------ the frame loop

    private void Changed()
    {
        _dirty = true;
        if (_running) return;
        _running = true;
        _clock.Restart();
        _lastTime = 0;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Min(now - _lastTime, 0.05);
        _lastTime = now;
        if (_particles.Count > 0)
        {
            var gravity = Look == TrailStyle.Sparks ? 420 : 0;
            for (var i = _particles.Count - 1; i >= 0; i--)
            {
                var p = _particles[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    _particles.RemoveAt(i);
                    continue;
                }
                p.Vy += gravity * dt;
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt;
                if (Look == TrailStyle.Bubbles) p.X += Math.Sin((p.Age + p.Size) * 6) * 12 * dt; // a little wobble
                _particles[i] = p;
            }
            _dirty = true;
        }
        if (_dirty)
        {
            _dirty = false;
            InvalidateVisual();
        }
        else if (_particles.Count == 0) Stop(); // all still: no more frames until something changes
    }

    // ------------------------------------------------------------ drawing

    protected override void OnRender(DrawingContext dc)
    {
        switch (Look)
        {
            case TrailStyle.Glow:
                Path(dc, _pens[0], 0.18);
                Path(dc, _pens[1], 0.35);
                Path(dc, _pens[2], 0.95);
                break;
            case TrailStyle.Comet:
                Comet(dc);
                break;
            case TrailStyle.Rainbow:
                Rainbow(dc);
                break;
            case TrailStyle.Sparks:
            case TrailStyle.Stars:
                Path(dc, _pens[3], 0.55);
                break;
            case TrailStyle.Bubbles:
                Path(dc, _pens[3], 0.3);
                break;
            default:
                Path(dc, _pens[4], 0.85);
                break;
        }
        foreach (var p in _particles) Draw(dc, p);
    }

    private void Path(DrawingContext dc, Pen pen, double opacity)
    {
        if (_points.Count < 2) return;
        if (_path is null)
        {
            _path = new StreamGeometry();
            using (var g = _path.Open())
            {
                g.BeginFigure(_points[0], false, false);
                g.PolyLineTo(_points, true, true);
            }
            _path.Freeze();
        }
        dc.PushOpacity(opacity);
        dc.DrawGeometry(null, pen, _path);
        dc.Pop();
    }

    /// <summary>Only the newest stretch, thick and bright at the pointer, thin and faint at its tail.</summary>
    private void Comet(DrawingContext dc)
    {
        var start = Math.Max(0, _points.Count - CometPoints);
        var count = _points.Count - start;
        for (var i = start + 1; i < _points.Count; i++)
        {
            var t = (double)(i - start) / count;
            var pen = count == CometPoints ? _cometPens[i - start] ??= CometPen(t) : CometPen(t);
            dc.PushOpacity(0.15 + 0.85 * t);
            dc.DrawLine(pen, _points[i - 1], _points[i]);
            dc.Pop();
        }
    }

    private Pen CometPen(double t)
    {
        var pen = new Pen(_tints[t > 0.85 ? 1 : 0], 1 + 9 * t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>The colours of the rainbow along the path, a stretch of a few points each.</summary>
    private void Rainbow(DrawingContext dc)
    {
        const int chunk = 6;
        for (var from = 0; from < _points.Count - 1; from += chunk)
        {
            var to = Math.Min(from + chunk, _points.Count - 1);
            var pen = RainbowPens[from / chunk % RainbowPens.Length];
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(_points[from], false, false);
                for (var i = from + 1; i <= to; i++) g.LineTo(_points[i], true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }
    }

    private void Draw(DrawingContext dc, Particle p)
    {
        var left = 1 - p.Age / p.Life;
        var brush = _tints[p.Tint];
        switch (Look)
        {
            case TrailStyle.Sparks:
                dc.PushOpacity(left);
                dc.DrawEllipse(brush, null, new Point(p.X, p.Y), p.Size, p.Size);
                dc.Pop();
                break;
            case TrailStyle.Bubbles:
            {
                var r = p.Size * (1 + p.Age * 0.8);
                dc.PushOpacity(0.85 * left);
                dc.DrawEllipse(null, _bubblePen, new Point(p.X, p.Y), r, r);
                dc.PushOpacity(0.6);
                dc.DrawEllipse(_tints[1], null, new Point(p.X - r * 0.35, p.Y - r * 0.35), r * 0.22, r * 0.22); // the shine
                dc.Pop();
                dc.Pop();
                break;
            }
            default:
            {
                var twinkle = 0.6 + 0.4 * Math.Sin(p.Age * 18 + p.Size);
                var size = p.Size * (0.6 + 0.4 * left);
                dc.PushOpacity(left * twinkle);
                var turn = p.Spin * p.Age;
                var (sin, cos) = Math.SinCos(turn);
                dc.PushTransform(new MatrixTransform(size * cos, size * sin, -size * sin, size * cos, p.X, p.Y)); // scaled, turned, then moved
                dc.DrawGeometry(brush, null, Star);
                dc.Pop();
                dc.Pop();
                break;
            }
        }
    }

    /// <summary>A four-pointed star one unit across each way, centred on 0,0.</summary>
    private static Geometry MakeStar()
    {
        var star = Geometry.Parse("M 0,-1 Q 0.12,-0.12 1,0 Q 0.12,0.12 0,1 Q -0.12,0.12 -1,0 Q -0.12,-0.12 0,-1 Z");
        star.Freeze();
        return star;
    }

    private static Color Hue(double degrees)
    {
        var h = degrees / 60;
        var x = 1 - Math.Abs(h % 2 - 1);
        var (r, g, b) = (int)h switch
        {
            0 => (1.0, x, 0.0),
            1 => (x, 1.0, 0.0),
            2 => (0.0, 1.0, x),
            3 => (0.0, x, 1.0),
            4 => (x, 0.0, 1.0),
            _ => (1.0, 0.0, x),
        };
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }
}
