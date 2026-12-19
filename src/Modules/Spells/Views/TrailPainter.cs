using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Spells.Models;

namespace Spells.Views;

/// <summary>
/// Draws a spell being cast in one of the <see cref="TrailStyle"/>s. Only <see cref="TrailStyle.Line"/>
/// draws the path as a line; every other style is made of things left along it that fade away: soft
/// lights, a comet's shrinking tail, coloured dots, sparks, bubbles or stars, with no line under
/// them. Used by the trail over the screen and by the try-it box in Settings. It only
/// redraws while something changes, at most once a frame, and stops as soon as all is still.
/// </summary>
internal sealed class TrailPainter : FrameworkElement
{
    private const int MaxPoints = 5000, MaxParticles = 400;

    private struct Particle
    {
        public double X, Y, Vx, Vy, Age, Life, Size, Spin;
        public int Tint; // 0: the accent, 1: white, 2: gold (the rainbow: its hue)
    }

    private readonly List<Point> _points = new();
    private readonly List<Particle> _particles = new();
    private readonly Random _random = new();
    private readonly Stopwatch _clock = new();
    private double _lastTime, _sinceEmit;
    private bool _dirty, _running;
    private Color _accent = Color.FromRgb(0x4A, 0x90, 0xE2);
    private SolidColorBrush[] _tints = [];
    private Pen? _linePen, _bubblePen;
    private Brush? _light;           // a soft round light in the accent, for the glow and the comet
    private int _hue;                // the rainbow's next colour
    private StreamGeometry? _path;   // the whole path, made again only when it changes (not for every frame of particles)

    private static readonly Geometry Star = MakeStar();

    /// <summary>The rainbow's colours, a hue every 18 degrees.</summary>
    private static readonly SolidColorBrush[] Rainbow = Enumerable.Range(0, 20).Select(i => Frozen(Hue(i * 18))).ToArray();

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
        _linePen = new Pen(_tints[0], 4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        _linePen.Freeze();
        _bubblePen = new Pen(_tints[0], 1.4);
        _bubblePen.Freeze();
        Color Faint(byte alpha) => Color.FromArgb(alpha, _accent.R, _accent.G, _accent.B);
        _light = new RadialGradientBrush(new GradientStopCollection { new(Colors.White, 0), new(Faint(0xC0), 0.3), new(Faint(0x40), 0.65), new(Faint(0), 1) });
        _light.Freeze();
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

    /// <summary>What the style leaves along the stretch just drawn (a line: nothing).</summary>
    private void Emit(Point from, Point to)
    {
        var spacing = Look switch {
            TrailStyle.Glow => 24.0, TrailStyle.Comet => 15.0, TrailStyle.Rainbow => 14.0, // wider than what they leave: apart, never joined in a line
            TrailStyle.Sparks => 5.0, TrailStyle.Bubbles => 14.0, TrailStyle.Stars => 16.0, _ => 0,
        };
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
                TrailStyle.Glow => new Particle { X = at.X, Y = at.Y, Vx = Between(-6, 6), Vy = Between(-10, 4), Life = Between(0.9, 1.4), Size = Between(8, 11) },
                TrailStyle.Comet => new Particle { X = at.X, Y = at.Y, Life = 0.7, Size = 7 }, // all alike: the oldest, at the tail, is the smallest
                TrailStyle.Rainbow => new Particle { X = at.X, Y = at.Y, Life = 1.3, Size = 4.5, Tint = _hue = (_hue + 1) % Rainbow.Length },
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
        if (Look == TrailStyle.Line) Path(dc);
        foreach (var p in _particles) Draw(dc, p);
        if (Look == TrailStyle.Comet && _particles.Count > 0) // its head, bright, at the newest of its lights
        {
            var head = _particles[^1];
            var left = 1 - head.Age / head.Life;
            dc.PushOpacity(left);
            dc.DrawEllipse(_light, null, new Point(head.X, head.Y), 14 * left, 14 * left);
            dc.Pop();
        }
    }

    private void Path(DrawingContext dc)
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
        dc.PushOpacity(0.85);
        dc.DrawGeometry(null, _linePen, _path);
        dc.Pop();
    }

    private void Draw(DrawingContext dc, Particle p)
    {
        var left = 1 - p.Age / p.Life;
        var brush = Look == TrailStyle.Rainbow ? Rainbow[p.Tint] : _tints[p.Tint];
        switch (Look)
        {
            case TrailStyle.Glow:
            case TrailStyle.Comet:
            {
                var r = Look == TrailStyle.Comet ? p.Size * left : p.Size * (0.7 + 0.3 * left);
                dc.PushOpacity(Look == TrailStyle.Comet ? left : 0.75 * left);
                dc.DrawEllipse(_light, null, new Point(p.X, p.Y), r, r);
                dc.Pop();
                break;
            }
            case TrailStyle.Rainbow:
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
