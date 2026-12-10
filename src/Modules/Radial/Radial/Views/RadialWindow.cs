using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Radial.Services;

namespace Radial.Views;

/// <summary>
/// The rings, drawn around the point the menu opened at. Never takes the focus and lets the mouse
/// through (the mouse hook reads it), so the window it opened over stays in front. Esc is the
/// menu's only while it's open.
/// </summary>
internal sealed class RadialWindow : Window
{
    private const int WM_HOTKEY = 0x0312, EscapeId = 0x5245;
    private readonly RadialController _menu;
    private readonly Face _face;
    private IntPtr _hwnd;

    public RadialWindow(RadialController menu)
    {
        _menu = menu;
        Title = "HUMA radial menu";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Left = Top = -10000; // placed in pixels once it has a handle
        Width = Height = 1;
        Content = _face = new Face(menu);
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
        if (!IsVisible) Show();
        SetWindowPos(_hwnd, new IntPtr(-1), center.X - radius, center.Y - radius, radius * 2, radius * 2, 0x0010 | 0x0040); // TOPMOST; NOACTIVATE SHOWWINDOW
    }

    public void Refresh() => _face.InvalidateVisual();

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == EscapeId)
        {
            handled = true;
            Dispatcher.InvokeAsync(_menu.Escape);
        }
        return IntPtr.Zero;
    }

    private sealed class Face(RadialController menu) : FrameworkElement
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

        private ImageSource? ShellIcon(string target, int size)
        {
            if (string.IsNullOrWhiteSpace(target) || target.Contains("://")) return null;
            try
            {
                return ShellInfo.Icon(ShellInfo.Describe(target).IconIndex, size, VisualTreeHelper.GetDpi(this).DpiScaleX);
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

        /// <summary>A ring slice from <paramref name="start"/>, <paramref name="sweep"/> degrees clockwise.</summary>
        private static Geometry Sector(Point center, double inner, double outer, double start, double sweep)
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
}
