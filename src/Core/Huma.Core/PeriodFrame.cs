using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core;

/// <summary>
/// The frames of the themes after Windows' and the Mac's older versions, for HDE's own windows: a
/// title bar across the window with that version's buttons in their places, and its edges. All of it
/// is drawn here, from the theme's title and menu colours; nothing of those systems is copied.
/// </summary>
internal sealed class PeriodFrame : OwnFrame
{
    /// <summary>How a frame is laid out: its bar's height and edges' thickness (at the usual text size), where its buttons and title go.</summary>
    internal sealed record Shape(double Bar, double Edge, bool ButtonsLeft, bool Centered, Size Button, double Gap, bool Bold, bool Rounded);

    internal static Shape ShapeOf(ThemeFrame look) => look switch
    {
        ThemeFrame.Windows3 => new(20, 4, false, true, new Size(20, 20), 0, true, false),
        ThemeFrame.Windows95 => new(20, 4, false, false, new Size(17, 15), 0, true, false),
        ThemeFrame.WindowsXP => new(29, 4, false, false, new Size(21, 21), 2, true, true),
        ThemeFrame.WindowsVista => new(29, 8, false, false, new Size(27, 18), 0, false, true),
        ThemeFrame.Windows7 => new(28, 8, false, false, new Size(29, 18), 0, false, true),
        ThemeFrame.Windows8 => new(30, 6, false, true, new Size(34, 20), 0, false, false),
        ThemeFrame.System7 => new(20, 1, true, true, new Size(12, 12), 0, true, false),
        ThemeFrame.MacOS9 => new(22, 6, true, true, new Size(13, 13), 4, true, false),
        ThemeFrame.MacOSX => new(24, 1, true, true, new Size(14, 14), 7, false, true),
        _ => new(30, 1, true, true, new Size(12, 12), 8, true, true),
    };

    internal ThemeFrame Kind => Look;

    private readonly Shape _shape;
    private readonly List<FrameButton> _buttons = new();

    public PeriodFrame(Window window, UIElement content, ThemeFrame look) : base(window, content, look)
    {
        _shape = ShapeOf(look);
        var mac = look is ThemeFrame.System7 or ThemeFrame.MacOS9 or ThemeFrame.MacOSX or ThemeFrame.MacOS;
        Button(FrameButtonKind.Close, "HaikuClose", window.Close);
        var small = window.ResizeMode != ResizeMode.NoResize && window.ShowInTaskbar && look != ThemeFrame.System7; // nowhere to come back from otherwise
        if (small && (look != ThemeFrame.MacOS9 || !Resizable)) Button(FrameButtonKind.Minimize, "FrameMinimize", Minimize);
        if (Resizable) Button(FrameButtonKind.Zoom, "HaikuZoom", Zoom);
        if (small && look == ThemeFrame.MacOS9 && Resizable) Button(FrameButtonKind.Minimize, "FrameMinimize", Minimize);
        if (!mac) _buttons.Reverse(); // Windows': minimize, zoom, close
        if (!mac && _buttons.Count == 3) (_buttons[0], _buttons[1]) = (_buttons[1], _buttons[0]);
        foreach (var b in _buttons) Children.Add(b);
        void Minimize() => Owner.WindowState = WindowState.Minimized;
    }

    private void Button(FrameButtonKind kind, string name, Action click) => _buttons.Add(new FrameButton(this, kind, click, Loc.Get(name)));

    protected override bool Round => _shape.Rounded;

    protected override void Repaint()
    {
        InvalidateVisual();
        foreach (var b in _buttons) b.InvalidateVisual();
    }

    // ------------------------------------------------------------ sizes

    private static double Grow => Theme.FontSize / ThemeSpec.DefaultFontSize;
    private double Edge => Math.Round(_shape.Edge * Math.Max(1, Grow));
    private double Bar => Math.Round(_shape.Bar * Grow);

    /// <summary>The title bar's colour: the theme's, or greyer behind other windows.</summary>
    internal Color Tab => Active ? Theme.Color(ThemeColor.TitleTab) : Look switch
    {
        ThemeFrame.Windows95 => Theme.Tint(Theme.Color(ThemeColor.Menu), Theme.Darken3),
        ThemeFrame.WindowsXP => Theme.Mix(Theme.Color(ThemeColor.TitleTab), Colors.White, 0.4),
        _ => Theme.Mix(Theme.Color(ThemeColor.TitleTab), Theme.Color(ThemeColor.Menu), 0.6),
    };

    internal Color TitleText
    {
        get
        {
            if (Active) return Theme.Color(ThemeColor.TitleTabText);
            return Look is ThemeFrame.Windows95 or ThemeFrame.WindowsXP ? Theme.Tint(Theme.Color(ThemeColor.Menu), Theme.Lighten1)
                : Theme.Mix(Theme.Luminance(Tab) > 0.5 ? Colors.Black : Colors.White, Tab, 0.45);
        }
    }

    private double Top => Look is ThemeFrame.Windows3 or ThemeFrame.Windows95 ? Edge : 0; // the bar inside the edge, or over it

    protected override Size MeasureOverride(Size available)
    {
        var top = Top + Bar;
        Body.Measure(new Size(Math.Max(0, available.Width - 2 * Edge), Math.Max(0, available.Height - top - Edge)));
        foreach (var b in _buttons) b.Measure(available);
        return new Size(Math.Max(Body.DesiredSize.Width + 2 * Edge, 160), Body.DesiredSize.Height + top + Edge);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var top = Top + Bar;
        Body.Arrange(new Rect(Edge, top, Math.Max(0, final.Width - 2 * Edge), Math.Max(0, final.Height - top - Edge)));
        foreach (var (button, place) in Places(final.Width)) button.Arrange(place);
        return final;
    }

    private IEnumerable<(FrameButton Button, Rect Place)> Places(double width)
    {
        var (bw, bh) = (Math.Round(_shape.Button.Width * Grow), Math.Round(_shape.Button.Height * Grow));
        var y = Look is ThemeFrame.WindowsVista or ThemeFrame.Windows7 ? 1 : Look == ThemeFrame.Windows8 ? 0 : Top + Math.Round((Bar - bh) / 2);
        if (_shape.ButtonsLeft)
        {
            var classic = Look is ThemeFrame.System7 or ThemeFrame.MacOS9;
            var x = classic ? 8.0 : 10.0;
            var right = width - 8 - bw;
            foreach (var b in _buttons)
            {
                // The classic Mac: the close box at the left, the others at the right end.
                if (classic && b.Kind != FrameButtonKind.Close) continue;
                yield return (b, new Rect(x, y, bw, bh));
                x += bw + _shape.Gap;
            }
            if (!classic) yield break;
            foreach (var b in _buttons.Where(b => b.Kind != FrameButtonKind.Close).Reverse())
            {
                yield return (b, new Rect(right, y, bw, bh));
                right -= bw + _shape.Gap;
            }
            yield break;
        }
        var at = width - Edge - (Look == ThemeFrame.Windows3 ? 0 : 2);
        foreach (var b in Enumerable.Reverse(_buttons))
        {
            if (Look == ThemeFrame.Windows3 && b.Kind == FrameButtonKind.Close) // its control box
            {
                yield return (b, new Rect(Edge, y, bw, bh));
                continue;
            }
            var w = b.Kind == FrameButtonKind.Close ? Math.Round(bw * (Look is ThemeFrame.WindowsVista or ThemeFrame.Windows7 ? 1.6 : Look == ThemeFrame.Windows8 ? 1.35 : 1)) : bw;
            at -= w;
            yield return (b, new Rect(at, y, w, bh));
            at -= Look == ThemeFrame.Windows95 && b.Kind == FrameButtonKind.Close ? 2 : _shape.Gap;
        }
    }

    protected override int HitTest(double x, double y)
    {
        const int client = 1, caption = 2, left = 10, right = 11, top = 12, topLeft = 13, topRight = 14, bottom = 15, bottomLeft = 16, bottomRight = 17;
        if (Places(ActualWidth).Any(p => p.Place.Contains(x, y))) return client;
        if (Resizable && Owner.WindowState != WindowState.Maximized)
        {
            var grip = Math.Max(5, Edge); // thin edges are easier to take hold of than they look
            const double corner = 14;
            var (w, h) = (ActualWidth, ActualHeight);
            var (atLeft, atRight, atTop, atBottom) = (x < grip, x >= w - grip, y < 4, y >= h - grip);
            if ((atBottom && x < corner) || (atLeft && y >= h - corner)) return bottomLeft;
            if ((atBottom && x >= w - corner) || (atRight && y >= h - corner)) return bottomRight;
            if ((atTop && x < corner) || (atLeft && y < corner)) return topLeft;
            if ((atTop && x >= w - corner) || (atRight && y < corner)) return topRight;
            if (atLeft) return left;
            if (atRight) return right;
            if (atTop) return top;
            if (atBottom) return bottom;
        }
        return y < Top + Bar ? caption : client;
    }

    // ------------------------------------------------------------ drawing

    protected override void OnRender(DrawingContext dc)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        if (w <= 0 || h <= 0) return;
        dc.PushGuidelineSet(new GuidelineSet([0.5, w - 0.5], [0.5, h - 0.5]));
        var all = new Rect(0, 0, w, h);
        var bar = new Rect(Top, Top, Math.Max(0, w - 2 * Top), Bar);
        var panel = Theme.Color(ThemeColor.Menu);
        var tab = Tab;
        // Never over the inside: the window's own background shows there.
        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(new Rect(Edge, Top + Bar, Math.Max(0, w - 2 * Edge), Math.Max(0, h - Top - Bar - Edge)))));
        switch (Look)
        {
            case ThemeFrame.Windows3:
                dc.DrawRectangle(Fill(panel), Line(Colors.Black), Inset(all, 0.5));
                dc.DrawRectangle(null, Line(Colors.Black), Inset(all, Edge - 0.5));
                dc.DrawRectangle(Fill(tab), null, bar);
                dc.DrawRectangle(Fill(Colors.Black), null, new Rect(bar.X, bar.Bottom - 1, bar.Width, 1));
                break;
            case ThemeFrame.Windows95:
                dc.DrawRectangle(Fill(panel), null, all);
                Raised(dc, all, panel);
                dc.DrawRectangle(Fill(tab), null, new Rect(bar.X, bar.Y, bar.Width, bar.Height - 1));
                break;
            case ThemeFrame.WindowsXP:
                dc.DrawRectangle(Fill(tab), null, all);
                dc.DrawRectangle(Stops((Theme.Mix(tab, Colors.White, 0.45), 0), (tab, 0.12), (Theme.Tint(tab, 1.08), 0.3), (Theme.Mix(tab, Colors.White, 0.1), 0.75), (Theme.Mix(tab, Colors.White, 0.12), 0.9), (Theme.Tint(tab, 1.3), 1)), null, bar);
                dc.DrawRectangle(null, Line(Theme.Tint(tab, 1.35)), Inset(all, 0.5));
                break;
            case ThemeFrame.WindowsVista:
                // Deeper glass than 7's: a hard line of light across its middle, and a slanted sheen.
                dc.DrawRectangle(Fill(tab), null, all);
                dc.DrawRectangle(Stops((Theme.Mix(tab, Colors.White, 0.5), 0), (Theme.Mix(tab, Colors.White, 0.22), 0.46), (Theme.Tint(tab, 1.3), 0.48), (tab, 1)), null, bar);
                Sheen(dc, bar);
                dc.DrawRectangle(null, Line(Theme.Tint(tab, 2.4)), Inset(all, 0.5));
                dc.DrawRectangle(null, Line(Color.FromArgb(0x80, 255, 255, 255)), Inset(all, 1.5));
                dc.DrawRectangle(null, Line(Theme.Tint(tab, 1.7)), new Rect(Edge - 0.5, Bar - 0.5, Math.Max(0, w - 2 * Edge + 1), Math.Max(0, h - Bar - Edge + 1)));
                break;
            case ThemeFrame.Windows7:
                dc.DrawRectangle(Fill(tab), null, all);
                dc.DrawRectangle(Stops((Theme.Mix(tab, Colors.White, 0.65), 0), (Theme.Mix(tab, Colors.White, 0.3), 0.5), (tab, 0.51), (tab, 1)), null, bar);
                dc.DrawRectangle(null, Line(Theme.Tint(tab, 1.65)), Inset(all, 0.5));
                dc.DrawRectangle(null, Line(Color.FromArgb(0xB0, 255, 255, 255)), Inset(all, 1.5));
                dc.DrawRectangle(null, Line(Theme.Tint(tab, 1.4)), new Rect(Edge - 0.5, Bar - 0.5, Math.Max(0, w - 2 * Edge + 1), Math.Max(0, h - Bar - Edge + 1)));
                break;
            case ThemeFrame.Windows8:
                dc.DrawRectangle(Fill(tab), Line(Theme.Tint(tab, 1.2)), Inset(all, 0.5));
                break;
            case ThemeFrame.System7:
                dc.DrawRectangle(Fill(tab), Line(Colors.Black), Inset(all, 0.5));
                if (Active) Stripes(dc, 6, 4, Colors.Black, null);
                dc.DrawRectangle(Fill(Colors.Black), null, new Rect(0, Bar - 1, w, 1));
                break;
            case ThemeFrame.MacOS9:
                dc.DrawRectangle(Fill(tab), Line(Active ? Colors.Black : Theme.Tint(panel, Theme.Darken4)), Inset(all, 0.5));
                Edges(dc, Inset(all, 1), Theme.Tint(tab, Theme.LightenMax), Theme.Tint(tab, Theme.Darken2));
                if (Active) Stripes(dc, 6, 5, Theme.Tint(tab, Theme.Darken3), Colors.White);
                dc.DrawRectangle(null, Line(Theme.Tint(tab, Theme.Darken4)), new Rect(Edge - 0.5, Bar - 0.5, Math.Max(0, w - 2 * Edge + 1), Math.Max(0, h - Bar - Edge + 1)));
                break;
            case ThemeFrame.MacOSX:
                dc.DrawRectangle(Stops((Theme.Mix(tab, Colors.White, 0.85), 0), (Theme.Mix(tab, Colors.White, 0.2), 0.5), (tab, 0.52), (Theme.Mix(tab, Colors.White, 0.6), 1)), null, bar);
                for (var y = 1.0; y < Bar - 1; y += 4) dc.DrawRectangle(Fill(Color.FromArgb(0x12, 0, 0, 0)), null, new Rect(0, y, w, 2)); // its pinstripes
                dc.DrawRectangle(Fill(Theme.Tint(tab, 1.35)), null, new Rect(0, Bar - 1, w, 1));
                dc.DrawRectangle(null, Line(Theme.Tint(tab, 1.4)), Inset(all, 0.5));
                break;
            default:
                dc.DrawRectangle(Fill(tab), null, bar);
                dc.DrawRectangle(Fill(Theme.Color(ThemeColor.Separator)), null, new Rect(0, Bar - 1, w, 1));
                dc.DrawRectangle(null, Line(Theme.Color(ThemeColor.MenuBorder)), Inset(all, 0.5));
                break;
        }
        Title(dc, w);
        dc.Pop();
        dc.Pop();
    }

    private FormattedText TitleOf(double room)
    {
        var size = Theme.FontSize + (Look is ThemeFrame.WindowsXP or ThemeFrame.Windows8 ? 1.5 : Look is ThemeFrame.MacOSX or ThemeFrame.MacOS ? 1 : 0);
        return new FormattedText(Owner.Title ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Theme.Font, FontStyles.Normal, _shape.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, Fill(TitleText), Scale)
        { MaxLineCount = 1, MaxTextWidth = Math.Max(1, room), Trimming = TextTrimming.CharacterEllipsis };
    }

    /// <summary>Where the title goes: the room the buttons leave, centred in the window if it's that kind.</summary>
    private (FormattedText Text, double X) PlaceTitle(double width)
    {
        double from = Edge + 6, to = width - Edge - 6;
        foreach (var (_, place) in Places(width))
            if (place.X < width / 2) from = Math.Max(from, place.Right + 8);
            else to = Math.Min(to, place.X - 8);
        var title = TitleOf(to - from);
        var x = _shape.Centered ? Math.Clamp((width - title.Width) / 2, from, Math.Max(from, to - title.Width)) : from;
        return (title, Math.Round(x));
    }

    private void Title(DrawingContext dc, double width)
    {
        var (title, x) = PlaceTitle(width);
        var y = Top + Math.Round((Bar - title.Height) / 2) - (Look == ThemeFrame.Windows95 ? 1 : 0);
        if (Look is ThemeFrame.System7 or ThemeFrame.MacOS9 && Active) dc.DrawRectangle(Fill(Tab), null, new Rect(x - 7, 2, title.Width + 14, Bar - 4));
        if (Look == ThemeFrame.WindowsXP && Active)
        {
            title.SetForegroundBrush(Fill(Theme.Tint(Tab, 1.6)));
            dc.DrawText(title, new Point(x + 1, y + 1));
            title.SetForegroundBrush(Fill(TitleText));
        }
        if (Look == ThemeFrame.Windows7) // a glow behind it, so it reads on glass
        {
            var glow = new RadialGradientBrush(Color.FromArgb(0xC0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));
            glow.Freeze();
            dc.DrawEllipse(glow, null, new Point(x + title.Width / 2, y + title.Height / 2), title.Width / 2 + 16, title.Height / 2 + 5);
        }
        dc.DrawText(title, new Point(x, y));
    }

    /// <summary>The classic Mac's lines across the bar of the window in front (the title and the boxes sit on a break in them).</summary>
    private void Stripes(DrawingContext dc, int count, double start, Color dark, Color? light)
    {
        var first = Math.Round((Bar - (2 * count - 1)) / 2);
        for (var i = 0; i < count; i++)
        {
            if (light is { } lit) dc.DrawRectangle(Fill(lit), null, new Rect(start, first + 2 * i, Math.Max(0, ActualWidth - 2 * start), 1));
            dc.DrawRectangle(Fill(dark), null, new Rect(start, first + 2 * i + (light is null ? 0 : 1), Math.Max(0, ActualWidth - 2 * start), 1));
        }
        foreach (var (_, place) in Places(ActualWidth)) dc.DrawRectangle(Fill(Tab), null, new Rect(place.X - 2, 2, place.Width + 4, Bar - 4));
    }

    /// <summary>Slanted bands of light across the bar, as on Vista's glass.</summary>
    private static void Sheen(DrawingContext dc, Rect bar)
    {
        dc.PushClip(new RectangleGeometry(bar));
        var light = Fill(Color.FromArgb(0x16, 255, 255, 255));
        foreach (var (at, wide) in new[] { (0.12, 70.0), (0.3, 26.0), (0.62, 110.0) })
        {
            var x = bar.X + bar.Width * at;
            var band = new StreamGeometry();
            using (var c = band.Open())
            {
                c.BeginFigure(new Point(x + bar.Height, bar.Y), true, true);
                c.PolyLineTo([new Point(x + bar.Height + wide, bar.Y), new Point(x + wide, bar.Bottom), new Point(x, bar.Bottom)], false, false);
            }
            band.Freeze();
            dc.DrawGeometry(light, null, band);
        }
        dc.Pop();
    }

    internal static SolidColorBrush Fill(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    internal static Pen Line(Color c, double width = 1)
    {
        var p = new Pen(Fill(c), width);
        p.Freeze();
        return p;
    }

    internal static Brush Stops(params (Color Color, double At)[] stops)
    {
        var b = new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(s.Color, s.At))), 90);
        b.Freeze();
        return b;
    }

    internal static Rect Inset(Rect r, double by) => new(r.X + by, r.Y + by, Math.Max(0, r.Width - 2 * by), Math.Max(0, r.Height - 2 * by));

    /// <summary>One line inside a box: <paramref name="lit"/> along the top and left, <paramref name="shaded"/> along the bottom and right.</summary>
    internal static void Edges(DrawingContext dc, Rect r, Color lit, Color shaded)
    {
        if (r.Width < 1 || r.Height < 1) return;
        dc.DrawRectangle(Fill(lit), null, new Rect(r.X, r.Y, r.Width, 1));
        dc.DrawRectangle(Fill(lit), null, new Rect(r.X, r.Y, 1, r.Height));
        dc.DrawRectangle(Fill(shaded), null, new Rect(r.X, r.Bottom - 1, r.Width, 1));
        dc.DrawRectangle(Fill(shaded), null, new Rect(r.Right - 1, r.Y, 1, r.Height));
    }

    /// <summary>A raised (or pressed) edge two lines thick, as Windows 95's.</summary>
    internal static void Raised(DrawingContext dc, Rect r, Color panel, bool pressed = false)
    {
        var (lit, shaded, dark) = (Colors.White, Theme.Tint(panel, 1.333), Theme.Tint(panel, 1.95));
        Edges(dc, r, pressed ? dark : lit, pressed ? lit : dark);
        Edges(dc, Inset(r, 1), pressed ? shaded : panel, pressed ? panel : shaded);
    }
}

internal enum FrameButtonKind { Close, Zoom, Minimize }

/// <summary>A button on a <see cref="PeriodFrame"/>, drawn as that version drew it.</summary>
internal sealed class FrameButton : FrameworkElement
{
    private readonly PeriodFrame _frame;
    private readonly Action _click;
    private bool _pressed;

    public FrameButtonKind Kind { get; }

    public FrameButton(PeriodFrame frame, FrameButtonKind kind, Action click, string name)
    {
        _frame = frame;
        Kind = kind;
        _click = click;
        ToolTip = name;
        AutomationProperties.SetName(this, name);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ButtonPeer(this);

    /// <summary>A button to screen readers and UI Automation, which can press it.</summary>
    private sealed class ButtonPeer(FrameButton button) : FrameworkElementAutomationPeer(button), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => "FrameButton";
        protected override bool IsControlElementCore() => true;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
        public void Invoke() => button.Dispatcher.BeginInvoke(button._click);
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _pressed = true;
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();
        InvalidateVisual();
        e.Handled = true;
        if (new Rect(RenderSize).Contains(e.GetPosition(this))) _click();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _pressed = false;
        InvalidateVisual();
    }

    private static readonly Color Red = Color.FromRgb(0xD9, 0x43, 0x2F);

    protected override void OnRender(DrawingContext dc)
    {
        var box = new Rect(RenderSize);
        if (box.Width < 4 || box.Height < 4) return;
        dc.PushGuidelineSet(new GuidelineSet([0.5], [0.5]));
        var panel = Theme.Color(ThemeColor.Menu);
        var over = IsMouseOver;
        var active = _frame.Active;
        switch (_frame.Kind)
        {
            case ThemeFrame.Windows3:
                dc.DrawRectangle(PeriodFrame.Fill(panel), PeriodFrame.Line(Colors.Black), PeriodFrame.Inset(box, 0.5));
                if (Kind == FrameButtonKind.Close)
                {
                    // Its control box: a drawer's handle.
                    var bar = new Rect(box.Width * 0.22, box.Height / 2 - 1.5, box.Width * 0.56, 3);
                    dc.DrawRectangle(PeriodFrame.Fill(Theme.Tint(panel, 1.333)), null, new Rect(bar.X + 1, bar.Y + 1, bar.Width, bar.Height));
                    dc.DrawRectangle(Brushes.White, PeriodFrame.Line(Colors.Black), new Rect(bar.X + 0.5, bar.Y + 0.5, bar.Width - 1, bar.Height - 1));
                    break;
                }
                PeriodFrame.Edges(dc, PeriodFrame.Inset(box, 1), _pressed ? Theme.Tint(panel, 1.333) : Colors.White, _pressed ? panel : Theme.Tint(panel, 1.333));
                Triangle(dc, box, up: Kind == FrameButtonKind.Zoom);
                break;
            case ThemeFrame.Windows95:
                dc.DrawRectangle(PeriodFrame.Fill(panel), null, box);
                PeriodFrame.Raised(dc, box, panel, _pressed);
                Glyph(dc, box, Theme.Color(ThemeColor.Text), 7, 1.6, low: true);
                break;
            case ThemeFrame.WindowsXP:
            {
                var c = Kind == FrameButtonKind.Close ? Red : Theme.Color(ThemeColor.TitleTab);
                if (!active) c = Theme.Mix(c, Colors.White, 0.35);
                c = Theme.Mix(c, _pressed ? Colors.Black : Colors.White, _pressed ? 0.2 : over ? 0.3 : 0.12);
                dc.DrawRoundedRectangle(PeriodFrame.Stops((Theme.Mix(c, Colors.White, 0.45), 0), (c, 0.45), (Theme.Tint(c, 1.15), 1)), PeriodFrame.Line(Colors.White), PeriodFrame.Inset(box, 0.5), 3, 3);
                Glyph(dc, box, Colors.White, 9, 2, low: true);
                break;
            }
            case ThemeFrame.WindowsVista:
            {
                // Dark glass hanging from the top edge, that glows from below when pointed at.
                var glass = _frame.Tab;
                var red = Kind == FrameButtonKind.Close;
                var c = red && active ? Color.FromRgb(0xB8, 0x2A, 0x1A) : glass;
                if (_pressed) c = Theme.Tint(c, 1.35);
                dc.DrawRoundedRectangle(PeriodFrame.Stops((Theme.Mix(c, Colors.White, 0.6), 0), (Theme.Mix(c, Colors.White, 0.28), 0.46), (Theme.Tint(c, 1.35), 0.48), (c, 1)), PeriodFrame.Line(Theme.Tint(glass, 2.2)), PeriodFrame.Inset(box, 0.5), 2, 2);
                if (over && !_pressed)
                {
                    var lit = red ? Color.FromRgb(0xFF, 0x9A, 0x50) : Color.FromRgb(0x5C, 0xD6, 0xFF);
                    var glow = new RadialGradientBrush(Color.FromArgb(0xE0, lit.R, lit.G, lit.B), Color.FromArgb(0x30, lit.R, lit.G, lit.B)) { Center = new Point(0.5, 1), GradientOrigin = new Point(0.5, 1), RadiusX = 0.7, RadiusY = 0.9 };
                    glow.Freeze();
                    dc.DrawRectangle(glow, null, PeriodFrame.Inset(box, 1));
                }
                dc.DrawRoundedRectangle(null, PeriodFrame.Line(Color.FromArgb(0x70, 255, 255, 255)), PeriodFrame.Inset(box, 1.5), 1, 1);
                Glyph(dc, box, Colors.White, 8, 2, outline: Color.FromRgb(0x2A, 0x36, 0x40));
                break;
            }
            case ThemeFrame.Windows7:
            {
                var glass = Theme.Color(ThemeColor.TitleTab);
                var c = Kind == FrameButtonKind.Close && active ? Red : over ? Theme.Mix(glass, Color.FromRgb(0x2A, 0x8F, 0xE0), 0.6) : glass;
                if (_pressed) c = Theme.Tint(c, 1.25);
                else if (over) c = Theme.Mix(c, Colors.White, 0.15);
                dc.DrawRectangle(PeriodFrame.Stops((Theme.Mix(c, Colors.White, 0.55), 0), (Theme.Mix(c, Colors.White, 0.25), 0.48), (c, 0.5), (Theme.Mix(c, Colors.White, 0.2), 1)), PeriodFrame.Line(Theme.Tint(glass, 1.6)), PeriodFrame.Inset(box, 0.5));
                dc.DrawRectangle(null, PeriodFrame.Line(Color.FromArgb(0x80, 255, 255, 255)), PeriodFrame.Inset(box, 1.5));
                Glyph(dc, box, Colors.White, 8, 2, outline: Color.FromRgb(0x45, 0x50, 0x60));
                break;
            }
            case ThemeFrame.Windows8:
            {
                var close = Kind == FrameButtonKind.Close;
                Color? back = close ? Theme.Mix(active ? Color.FromRgb(0xC7, 0x50, 0x50) : Color.FromRgb(0xBC, 0xBC, 0xBC), _pressed ? Colors.Black : Colors.White, _pressed ? 0.25 : over ? 0.12 : 0)
                    : _pressed || over ? Theme.Tint(_frame.Tab, _pressed ? 1.3 : 1.12) : null;
                dc.DrawRectangle(back is { } b ? PeriodFrame.Fill(b) : Brushes.Transparent, null, box);
                Glyph(dc, box, close ? Colors.White : _frame.TitleText, 8, 1.4);
                break;
            }
            case ThemeFrame.System7:
                dc.DrawRectangle(PeriodFrame.Fill(_pressed ? Colors.Black : _frame.Tab), PeriodFrame.Line(active ? Colors.Black : Colors.Transparent), PeriodFrame.Inset(box, 0.5));
                if (active && Kind == FrameButtonKind.Zoom) dc.DrawRectangle(null, PeriodFrame.Line(Colors.Black), new Rect(0.5, 0.5, Math.Round(box.Width * 0.6), Math.Round(box.Height * 0.6)));
                break;
            case ThemeFrame.MacOS9:
            {
                var tab = _frame.Tab;
                var slope = new LinearGradientBrush(_pressed ? Theme.Tint(tab, Theme.Darken3) : Theme.Tint(tab, Theme.Darken1), _pressed ? tab : Colors.White, new Point(0, 0), new Point(1, 1));
                slope.Freeze();
                var ink = PeriodFrame.Line(active ? (Theme.Luminance(tab) > 0.5 ? Colors.Black : Colors.White) : Theme.Tint(tab, Theme.Darken2));
                dc.DrawRectangle(slope, ink, PeriodFrame.Inset(box, 0.5));
                var middle = Math.Floor(box.Height / 2) + 0.5;
                if (Kind == FrameButtonKind.Zoom) dc.DrawRectangle(null, ink, new Rect(0.5, 0.5, Math.Round(box.Width * 0.55), Math.Round(box.Height * 0.55)));
                else if (Kind == FrameButtonKind.Minimize)
                {
                    dc.DrawLine(ink, new Point(0.5, middle - 1), new Point(box.Width - 0.5, middle - 1));
                    dc.DrawLine(ink, new Point(0.5, middle + 1), new Point(box.Width - 0.5, middle + 1));
                }
                break;
            }
            default:
                Light(dc, box, gel: _frame.Kind == ThemeFrame.MacOSX, active || over, over);
                break;
        }
        dc.Pop();
    }

    /// <summary>The Mac's red, yellow and green lights: drops of gel, or flat.</summary>
    private void Light(DrawingContext dc, Rect box, bool gel, bool lit, bool over)
    {
        var c = !lit ? Theme.Mix(_frame.Tab, Theme.Luminance(_frame.Tab) > 0.5 ? Colors.Black : Colors.White, 0.18) : Kind switch
        {
            FrameButtonKind.Close => Color.FromRgb(0xFF, 0x5F, 0x57), FrameButtonKind.Minimize => Color.FromRgb(0xFE, 0xBC, 0x2E), _ => Color.FromRgb(0x28, 0xC8, 0x40),
        };
        if (_pressed) c = Theme.Tint(c, 1.2);
        var center = new Point(box.Width / 2, box.Height / 2);
        var r = Math.Min(box.Width, box.Height) / 2 - 0.5;
        dc.DrawEllipse(Brushes.Transparent, null, center, r + 2, r + 2);
        if (gel)
        {
            dc.DrawEllipse(PeriodFrame.Stops((Theme.Tint(c, 1.25), 0), (c, 0.5), (Theme.Mix(c, Colors.White, 0.65), 1)), PeriodFrame.Line(Theme.Tint(c, 1.5)), center, r, r);
            dc.DrawEllipse(PeriodFrame.Stops((Color.FromArgb(0xE0, 255, 255, 255), 0), (Color.FromArgb(0x20, 255, 255, 255), 1)), null, new Point(center.X, box.Height * 0.3), r * 0.6, r * 0.38);
        }
        else dc.DrawEllipse(PeriodFrame.Fill(c), PeriodFrame.Line(Theme.Tint(c, 1.12), 0.5), center, r, r);
        if (!over) return;
        var ink = PeriodFrame.Line(Theme.Tint(c, 1.65), 1.3);
        var s = r * 0.45;
        if (Kind == FrameButtonKind.Close)
        {
            dc.DrawLine(ink, new Point(center.X - s, center.Y - s), new Point(center.X + s, center.Y + s));
            dc.DrawLine(ink, new Point(center.X + s, center.Y - s), new Point(center.X - s, center.Y + s));
            return;
        }
        dc.DrawLine(ink, new Point(center.X - s - 0.5, center.Y), new Point(center.X + s + 0.5, center.Y));
        if (Kind == FrameButtonKind.Zoom) dc.DrawLine(ink, new Point(center.X, center.Y - s - 0.5), new Point(center.X, center.Y + s + 0.5));
    }

    private static void Triangle(DrawingContext dc, Rect box, bool up)
    {
        var (x, y, s) = (box.Width / 2, box.Height / 2, Math.Round(box.Width * 0.2));
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(x - s, up ? y + s / 2 : y - s / 2), true, true);
            c.LineTo(new Point(x + s, up ? y + s / 2 : y - s / 2), false, false);
            c.LineTo(new Point(x, up ? y - s / 2 : y + s / 2), false, false);
        }
        g.Freeze();
        dc.DrawGeometry(PeriodFrame.Fill(Theme.Color(ThemeColor.Text)), null, g);
    }

    /// <summary>Windows' signs: a cross, a window (two when it's maximized), a line.</summary>
    private void Glyph(DrawingContext dc, Rect box, Color color, double size, double thick, bool low = false, Color? outline = null)
    {
        size = Math.Round(size * Theme.FontSize / ThemeSpec.DefaultFontSize);
        var (x, y) = (Math.Round((box.Width - size) / 2), Math.Round((box.Height - size) / 2));
        if (_pressed && low) (x, y) = (x + 1, y + 1);
        if (outline is { } edge) Sign(PeriodFrame.Line(edge, thick + 2));
        Sign(PeriodFrame.Line(color, thick));

        void Sign(Pen pen)
        {
            switch (Kind)
            {
                case FrameButtonKind.Close:
                    dc.DrawLine(pen, new Point(x, y), new Point(x + size, y + size));
                    dc.DrawLine(pen, new Point(x + size, y), new Point(x, y + size));
                    break;
                case FrameButtonKind.Minimize:
                    var line = low ? y + size - 1 : y + size / 2;
                    dc.DrawLine(pen, new Point(x, line), new Point(x + (low ? size - 2 : size), line));
                    break;
                default:
                    var big = Window.GetWindow(this)?.WindowState == WindowState.Maximized;
                    var part = big ? size - 2 : size;
                    if (big) dc.DrawRectangle(null, pen, new Rect(x + 2, y, part, part));
                    dc.DrawRectangle(null, pen, new Rect(x, y + (big ? 2 : 0), part, part));
                    dc.DrawLine(pen, new Point(x, y + (big ? 2 : 0) + 1), new Point(x + part, y + (big ? 2 : 0) + 1));
                    break;
            }
        }
    }
}
