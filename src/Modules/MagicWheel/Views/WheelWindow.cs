using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using MagicWheel.Services;

namespace MagicWheel.Views;

/// <summary>
/// The rings, drawn around the point the menu opened at. Never takes the focus and lets the mouse
/// through (the mouse hook reads it), so the window it opened over stays in front. Esc is the
/// menu's only while it's open.
/// </summary>
internal sealed class WheelWindow : Window
{
    private const int WM_HOTKEY = 0x0312, EscapeId = 0x5245;

    /// <summary>How far past the window the backdrop is taken (pixels), so the blur doesn't fade at the window's edge.</summary>
    private const int BackdropPad = 32;

    private readonly WheelController _menu;
    private readonly Face _face;
    private readonly Canvas _behind = new() { IsHitTestVisible = false };
    private readonly Image _backdrop = new() { Stretch = Stretch.Fill };
    private IntPtr _hwnd;
    private double _scale = 1;
    private NativeMethods.POINT _taken;
    private string _shape = "";

    public WheelWindow(WheelController menu)
    {
        _menu = menu;
        Title = "HUMA magic wheel";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Left = Top = -10000; // placed in pixels once it has a handle
        Width = Height = 1;
        _face = new Face(menu);
        _behind.Children.Add(_backdrop);
        Content = new Grid { Children = { _behind, _face } };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            // NOACTIVATE: never in front; TRANSPARENT: the mouse goes through; TOOLWINDOW: not in Alt+Tab.
            SetWindowLongPtr(_hwnd, -20, new IntPtr(GetWindowLongPtr(_hwnd, -20).ToInt64() | 0x08000000 | 0x20 | 0x80));
            HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
            RegisterHotKey(_hwnd, EscapeId, 0x4000 /* NOREPEAT */, 0x1B);
        };
        Closed += (_, _) =>
        {
            if (_hwnd != IntPtr.Zero) UnregisterHotKey(_hwnd, EscapeId);
        };
    }

    /// <summary>Centred on <paramref name="center"/> (pixels on the screen), as big as all its rings.</summary>
    public void ShowAt(NativeMethods.POINT center, double scale)
    {
        var radius = (int)Math.Ceiling((_menu.OuterRadius + 4) * scale);
        _scale = scale;
        if (!IsVisible)
        {
            if (_menu.Settings.Blur) TakeBackdrop(center, radius);
            Show();
        }
        SetWindowPos(_hwnd, new IntPtr(-1), center.X - radius, center.Y - radius, radius * 2, radius * 2, 0x0010 | 0x0040); // TOPMOST; NOACTIVATE SHOWWINDOW
        if (_backdrop.Source is not null)
        {
            // Where the picture was taken, from this window's corner (the same place unless moved since).
            Canvas.SetLeft(_backdrop, (_taken.X - BackdropPad - (center.X - radius)) / scale);
            Canvas.SetTop(_backdrop, (_taken.Y - BackdropPad - (center.Y - radius)) / scale);
        }
        _shape = "";
        Shape();
    }

    public void Refresh()
    {
        _face.InvalidateVisual();
        Shape();
    }

    /// <summary>
    /// The blur behind the rings, drawn by HUMA: what's on the screen where the menu opens is taken
    /// once, before it shows, blurred, and shown only inside the rings. (Windows' own blur behind a
    /// window fills the window's whole square, whatever its shape.) A picture, so what moves behind
    /// the menu while it's open stays as it was.
    /// </summary>
    private void TakeBackdrop(NativeMethods.POINT center, int radius)
    {
        var side = (radius + BackdropPad) * 2;
        var (x, y) = (center.X - radius - BackdropPad, center.Y - radius - BackdropPad);
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, side, side);
        try
        {
            var old = SelectObject(dc, bitmap);
            BitBlt(dc, 0, 0, side, side, screen, x, y, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT: see-through windows too
            SelectObject(dc, old);
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            _backdrop.Source = source;
            _backdrop.Width = _backdrop.Height = side / _scale;
            _backdrop.Effect = new BlurEffect { Radius = 18, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
            _taken = new NativeMethods.POINT { X = x + BackdropPad, Y = y + BackdropPad };
        }
        catch (Exception ex)
        {
            Log.Error("Taking what's behind the magic wheel failed", ex);
            _backdrop.Source = null;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>The backdrop cut to the rings shown; made again only when rings open or close.</summary>
    private void Shape()
    {
        if (_backdrop.Source is null) return;
        var key = string.Join(";", _menu.Rings.Select(r => FormattableString.Invariant($"{r.Arc.Start:0.##}/{r.Arc.Sweep:0.##}/{r.Arc.Count}")));
        if (key == _shape) return;
        _shape = key;
        var middle = (_menu.OuterRadius + 4) * _scale;
        var center = new Point(Math.Ceiling(middle) / _scale, Math.Ceiling(middle) / _scale);
        var r0 = _menu.CenterRadius;
        var w = _menu.RingWidth;
        var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
        shape.Children.Add(new EllipseGeometry(center, r0, r0));
        for (var ring = 0; ring < _menu.Rings.Count; ring++)
        {
            var arc = _menu.Rings[ring].Arc;
            shape.Children.Add(Face.Sector(center, r0 + ring * w, r0 + (ring + 1) * w, arc.Start, arc.Sweep * arc.Count));
        }
        shape.Freeze();
        _behind.Clip = shape;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == EscapeId)
        {
            handled = true;
            Dispatcher.InvokeAsync(_menu.Escape);
        }
        return IntPtr.Zero;
    }

    private sealed class Face(WheelController menu) : FrameworkElement
    {
        private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

        protected override void OnRender(DrawingContext dc)
        {
            var size = Math.Min(ActualWidth, ActualHeight);
            if (size <= 0 || menu.Rings.Count == 0) return;
            var s = menu.Settings;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var alpha = (byte)Math.Round(255 * s.Opacity / 100.0);
            var fill = Brush(ThemeColor.Menu, alpha);
            var hotFill = Brush(ThemeColor.Highlight, alpha);
            var openFill = Brush(Mix(Theme.Color(ThemeColor.Menu), Theme.Color(ThemeColor.Highlight)), alpha);
            var edge = new Pen(Brush(ThemeColor.MenuBorder, 255), 1);
            var text = Theme.Brush(ThemeColor.Text);
            var r0 = menu.CenterRadius;
            var w = menu.RingWidth;

            for (var ring = 0; ring < menu.Rings.Count; ring++)
            {
                var (arc, slices) = menu.Rings[ring];
                var inner = r0 + ring * w + (ring == 0 ? 0 : 2);
                var outer = r0 + (ring + 1) * w;
                for (var i = 0; i < arc.Count; i++)
                {
                    var hot = menu.Hot is { } h && h.Ring == ring && h.Index == i;
                    var open = menu.OpenPath.Count > ring && menu.OpenPath[ring] == i;
                    var start = arc.Start + arc.Sweep * i;
                    dc.DrawGeometry(hot ? hotFill : open ? openFill : fill, edge, Sector(center, inner, outer, start, arc.Sweep));
                    DrawSlice(dc, slices[i], center, (inner + outer) / 2, arc.CenterOf(i), Math.Min(w * 0.92, Chord((inner + outer) / 2, arc.Sweep)), text, dpi);
                    if (slices[i].HasChildren) dc.DrawGeometry(text, null, Marker(center, outer - 7, arc.CenterOf(i)));
                }
            }

            // The middle: back, the menu's own action, or close.
            var centerHot = menu.Hot is { Ring: -1 };
            dc.DrawEllipse(centerHot ? hotFill : Brush(ThemeColor.Surface, alpha), edge, center, r0 - 2, r0 - 2);
            var glyph = menu.CenterGoesBack ? "" : menu.CenterAction is { } a ? SliceMaker.GlyphOf(a) ?? "" : "";
            var mark = new FormattedText(glyph, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(IconFont), r0 * 0.55, text, dpi);
            dc.DrawText(mark, new Point(center.X - mark.Width / 2, center.Y - mark.Height / 2));
        }

        private void DrawSlice(DrawingContext dc, Slice slice, Point center, double radius, double angle, double width, Brush text, double dpi)
        {
            var s = menu.Settings;
            var p = At(center, radius, angle);
            var icon = s.IconSize;
            var label = s.Labels ? new FormattedText(slice.Title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Max(9, Theme.FontSize * 0.85), text, dpi)
            { MaxTextWidth = Math.Max(10, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center } : null;
            var total = icon + (label is null ? 0 : label.Height + 2);
            var top = p.Y - total / 2;
            if (!slice.IconRead)
            {
                slice.IconRead = true;
                if (slice.IconOf is { } action) slice.Icon = ShellIcon(action.Target, icon);
            }
            if (slice.Icon is { } image) dc.DrawImage(image, new Rect(p.X - icon / 2.0, top, icon, icon));
            else
            {
                var glyph = new FormattedText(slice.Glyph ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(IconFont), icon * 0.8, text, dpi);
                dc.DrawText(glyph, new Point(p.X - glyph.Width / 2, top + (icon - glyph.Height) / 2));
            }
            if (label is not null) dc.DrawText(label, new Point(p.X - label.MaxTextWidth / 2, top + icon + 2));
        }

        /// <summary>Icons looked up meanwhile (on another computer) drawn now.</summary>
        private void Reread()
        {
            foreach (var (_, slices) in menu.Rings)
                foreach (var slice in slices)
                    if (slice.Icon is null && slice.IconOf is not null) slice.IconRead = false;
            InvalidateVisual();
        }

        private ImageSource? ShellIcon(string target, int size)
        {
            if (string.IsNullOrWhiteSpace(target) || target.Contains("://")) return null;
            try
            {
                // One on another computer is drawn once it's known: the wheel swallows clicks while it's
                // open, so its thread must never wait for a computer that's gone.
                return ShellInfo.IconIndexSoon(target, () => Dispatcher.InvokeAsync(Reread)) is { } index
                    ? ShellInfo.Icon(index, size, VisualTreeHelper.GetDpi(this).DpiScaleX) : null;
            }
            catch (Exception)
            {
                return null; // gone: the glyph instead
            }
        }

        private static Brush Brush(ThemeColor color, byte alpha) => Brush(Theme.Color(color), alpha);

        private static Brush Brush(Color c, byte alpha)
        {
            var brush = new SolidColorBrush(Color.FromArgb((byte)(c.A * alpha / 255), c.R, c.G, c.B));
            brush.Freeze();
            return brush;
        }

        private static Color Mix(Color a, Color b) => Color.FromArgb(255, (byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));

        private static double Chord(double radius, double sweep) => 2 * radius * Math.Sin(Math.Min(sweep, 180) * Math.PI / 360);

        private static Point At(Point center, double radius, double angle)
        {
            var a = angle * Math.PI / 180;
            return new Point(center.X + radius * Math.Sin(a), center.Y - radius * Math.Cos(a));
        }

        /// <summary>A ring slice from <paramref name="magicstart"/>, <paramref name="sweep"/> degrees clockwise.</summary>
        internal static Geometry Sector(Point center, double inner, double outer, double start, double sweep)
        {
            if (sweep >= 359.9)
            {
                var whole = new GeometryGroup { FillRule = FillRule.EvenOdd };
                whole.Children.Add(new EllipseGeometry(center, outer, outer));
                whole.Children.Add(new EllipseGeometry(center, inner, inner));
                whole.Freeze();
                return whole;
            }
            var end = start + sweep;
            var large = sweep > 180;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(At(center, inner, start), true, true);
                ctx.LineTo(At(center, outer, start), true, false);
                ctx.ArcTo(At(center, outer, end), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true, false);
                ctx.LineTo(At(center, inner, end), true, false);
                ctx.ArcTo(At(center, inner, start), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        /// <summary>A small triangle pointing out: the slice opens a ring of its own.</summary>
        private static Geometry Marker(Point center, double radius, double angle)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(At(center, radius + 4, angle), true, true);
                ctx.LineTo(At(center, radius - 2, angle - 3), true, false);
                ctx.LineTo(At(center, radius - 2, angle + 3), true, false);
            }
            g.Freeze();
            return g;
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr gdiObject);
}
