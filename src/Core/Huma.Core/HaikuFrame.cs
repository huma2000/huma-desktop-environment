using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Huma.Core;

/// <summary>
/// HUMA's own windows (settings, dialogs) in the Haiku decor: Windows' title bar and frame give
/// way to Haiku's. A yellow tab only as wide as the title sits on the top left, a close box at its
/// left end and a zoom box at its right; a five-line bevelled frame runs round the window; the
/// window is cut to that shape, so what's beside the tab is the desktop. Drawn as Haiku's default
/// decorator draws, in the theme's tab and menu colours, sized from the theme's font.
/// </summary>
public sealed class HaikuFrame : Panel
{
    private readonly Window _window;
    private readonly UIElement _content;
    private readonly HaikuBox _close;
    private readonly HaikuBox? _zoom;
    private readonly DependencyPropertyDescriptor _titleProperty = DependencyPropertyDescriptor.FromProperty(Window.TitleProperty, typeof(Window));

    private HaikuFrame(Window window, UIElement content)
    {
        _window = window;
        _content = content;
        _close = new HaikuBox(zoom: false, () => TabColor, window.Close, Loc.Get("HaikuClose"));
        Children.Add(content);
        Children.Add(_close);
        if (window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
        {
            _zoom = new HaikuBox(zoom: true, () => TabColor, () => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, Loc.Get("HaikuZoom"));
            Children.Add(_zoom);
        }
        _window.Activated += Repaint;
        _window.Deactivated += Repaint;
        _titleProperty.AddValueChanged(_window, Relayout);
        SizeChanged += (_, _) => Cut();
    }

    // ------------------------------------------------------------ putting it on and off

    /// <summary>
    /// Gives <paramref name="window"/> the frame the theme's decor asks for: Haiku's, or Windows'
    /// own again. Windows that draw their own (no title bar, see-through, or a chrome of their own)
    /// are left alone.
    /// </summary>
    public static void Update(Window window)
    {
        var frame = window.Content as HaikuFrame;
        if (frame is null && (window.WindowStyle == WindowStyle.None || window.AllowsTransparency || WindowChrome.GetWindowChrome(window) is not null)) return;
        if (Theme.Decor == ThemeDecor.Haiku)
        {
            if (frame is not null)
            {
                frame.Relayout(null, EventArgs.Empty);
                return;
            }
            if (window.Content is not UIElement content) return;
            window.Content = null;
            frame = new HaikuFrame(window, content);
            window.Content = frame;
            frame.Chrome();
        }
        else frame?.Remove();
    }

    private void Remove()
    {
        _window.Activated -= Repaint;
        _window.Deactivated -= Repaint;
        _titleProperty.RemoveValueChanged(_window, Relayout);
        _source?.RemoveHook(WndProc);
        _window.Content = null;
        Children.Remove(_content);
        _window.Content = _content;
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return;
        SetWindowRgn(handle, IntPtr.Zero, true);
        Corners(handle, round: true);
        FrameChanged(handle);
    }

    private HwndSource? _source;

    /// <summary>
    /// Takes over the window's frame: Windows draws none (the whole window is ours to draw), and
    /// the tab moves it, the frame's edges resize it. Not WPF's WindowChrome: it sets the window's
    /// shape itself on every move, which would undo the cut beside the tab.
    /// </summary>
    private void Chrome()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        _source = HwndSource.FromHwnd(handle);
        if (_source is null) return;
        _source.AddHook(WndProc);
        Corners(handle, round: false);
        FrameChanged(handle);
        Cut();
    }

    private static void FrameChanged(IntPtr handle) =>
        SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020 /* NOSIZE NOMOVE NOZORDER NOACTIVATE FRAMECHANGED */);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084, WM_NCACTIVATE = 0x0086, WM_SIZE = 0x0005;
        switch (msg)
        {
            case WM_NCCALCSIZE when wParam != IntPtr.Zero:
                // No frame of Windows'. Maximized, Windows hangs the frame off the screen's edges: keep the window on it.
                if (_window.WindowState == WindowState.Maximized)
                {
                    var p = Marshal.PtrToStructure<NcCalcSizeParams>(lParam);
                    var x = GetSystemMetrics(32 /* SM_CXFRAME */) + GetSystemMetrics(92 /* SM_CXPADDEDBORDER */);
                    var y = GetSystemMetrics(33 /* SM_CYFRAME */) + GetSystemMetrics(92);
                    p.Left += x; p.Top += y; p.Right -= x; p.Bottom -= y;
                    Marshal.StructureToPtr(p, lParam, false);
                }
                handled = true;
                return IntPtr.Zero;
            case WM_NCACTIVATE:
                // Keeps Windows from painting its own frame on activation changes.
                handled = true;
                return DefWindowProc(hwnd, msg, wParam, new IntPtr(-1));
            case WM_NCHITTEST:
                handled = true;
                return new IntPtr(HitTest(hwnd, lParam));
            case WM_SIZE:
                Dispatcher.BeginInvoke(Cut, System.Windows.Threading.DispatcherPriority.Render);
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>What's under the pointer: the tab moves the window, the frame's edges and its corner resize it.</summary>
    private int HitTest(IntPtr hwnd, IntPtr lParam)
    {
        const int HTCLIENT = 1, HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;
        GetWindowRect(hwnd, out var rect);
        var s = Scale;
        var x = ((short)(lParam.ToInt64() & 0xFFFF) - rect.Left) / s;
        var y = ((short)((lParam.ToInt64() >> 16) & 0xFFFF) - rect.Top) / s;
        var m = Metrics();
        var w = ActualWidth;
        var h = ActualHeight;
        var boxes = new Rect(m.ButtonOffset, m.ButtonOffset, m.Button, m.Button);
        if (boxes.Contains(x, y) || (_zoom is not null && new Rect(m.TabWidth - m.ButtonOffset - m.Button, m.ButtonOffset, m.Button, m.Button).Contains(x, y))) return HTCLIENT;
        if (_zoom is not null && _window.WindowState != WindowState.Maximized)
        {
            const double corner = 22;
            var grip = m.Border;
            var left = x < grip;
            var right = x >= w - grip;
            var bottom = y >= h - grip;
            if (bottom && (right || x >= w - corner)) return HTBOTTOMRIGHT;
            if (right && y >= h - corner) return HTBOTTOMRIGHT;
            if (bottom && (left || x < corner)) return HTBOTTOMLEFT;
            if (bottom) return HTBOTTOM;
            if (left && y >= m.TabHeight) return HTLEFT;
            if (right && y >= m.TabHeight) return HTRIGHT;
            if (y >= m.TabHeight && y < m.TabHeight + grip && x >= m.TabWidth) return HTTOP;
        }
        return y < m.TabHeight + m.Border ? HTCAPTION : HTCLIENT;
    }

    private void Repaint(object? sender, EventArgs e)
    {
        InvalidateVisual();
        _close.InvalidateVisual();
        _zoom?.InvalidateVisual();
    }

    private void Relayout(object? sender, EventArgs e)
    {
        InvalidateMeasure();
        Repaint(sender, e);
        Dispatcher.BeginInvoke(Cut, System.Windows.Threading.DispatcherPriority.Render);
    }

    // ------------------------------------------------------------ sizes (Haiku's, from the font)

    private readonly record struct Sizes(double Line, double Border, double TabHeight, double ButtonOffset, double Button, double TextGap, FormattedText Title, double TabWidth);

    private Sizes Metrics(double? width = null)
    {
        var scale = Scale;
        var font = Theme.FontSize;
        // Haiku: a five-line border, each line a pixel at the usual size; grown with the font.
        var line = Math.Max(1, Math.Round(scale * font / ThemeSpec.DefaultFontSize)) / scale;
        var border = 5 * line;
        var title = new FormattedText(_window.Title ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), font, Theme.Brush(ThemeColor.TitleTabText), scale)
        { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        var tab = Math.Ceiling(title.Height + border * 1.4);
        var offset = Math.Floor(font / 2.3);
        var inset = Math.Floor(font / 6);
        var button = tab - 2 * offset + inset;
        var gap = border * 1.6;
        var buttons = offset + button + gap + gap + (_zoom is null ? 0 : button + offset);
        var tabWidth = buttons + title.WidthIncludingTrailingWhitespace + (_zoom is null ? offset : 0);
        var max = width ?? (ActualWidth > 0 ? ActualWidth : double.PositiveInfinity);
        if (tabWidth > max)
        {
            title.MaxTextWidth = Math.Max(1, max - buttons);
            tabWidth = max;
        }
        return new Sizes(line, border, tab, offset, button, gap, title, Math.Round(tabWidth));
    }

    private double Scale => PresentationSource.FromVisual(_window)?.CompositionTarget?.TransformToDevice.M11 ?? VisualTreeHelper.GetDpi(_window).DpiScaleX;

    // ------------------------------------------------------------ layout

    protected override Size MeasureOverride(Size available)
    {
        var m = Metrics(available.Width);
        var inner = new Size(Math.Max(0, available.Width - 2 * m.Border), Math.Max(0, available.Height - m.TabHeight - 2 * m.Border));
        _content.Measure(inner);
        _close.Measure(new Size(m.Button, m.Button));
        _zoom?.Measure(new Size(m.Button, m.Button));
        var wanted = _content.DesiredSize;
        return new Size(Math.Max(wanted.Width + 2 * m.Border, m.TabWidth), wanted.Height + m.TabHeight + 2 * m.Border);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var m = Metrics(final.Width);
        _content.Arrange(new Rect(m.Border, m.TabHeight + m.Border, Math.Max(0, final.Width - 2 * m.Border), Math.Max(0, final.Height - m.TabHeight - 2 * m.Border)));
        _close.Arrange(new Rect(m.ButtonOffset, m.ButtonOffset, m.Button, m.Button));
        _zoom?.Arrange(new Rect(m.TabWidth - m.ButtonOffset - m.Button, m.ButtonOffset, m.Button, m.Button));
        return final;
    }

    // ------------------------------------------------------------ drawing

    internal bool Active => _window.IsActive;

    /// <summary>The tab's colour: the theme's when the window is active, a light grey when not (as Haiku's).</summary>
    internal Color TabColor => TabColorFor(Active);

    protected override void OnRender(DrawingContext dc)
    {
        var m = Metrics();
        var w = ActualWidth;
        var h = ActualHeight;
        var frame = Theme.Color(ThemeColor.Menu);
        var l = m.Line;
        dc.PushGuidelineSet(new GuidelineSet());

        DrawTab(dc, m.TabWidth, m.TabHeight, l, TabColor);

        // The title, after the close box.
        var x = m.ButtonOffset + m.Button + m.TextGap;
        dc.DrawText(m.Title, new Point(x, Math.Round((m.TabHeight - m.Title.Height) / 2 + l / 2)));

        // The frame: five lines, lit on the top and left, in shadow on the bottom and right.
        var top = m.TabHeight;
        var body = new Rect(0, top, w, h - top);
        dc.DrawRectangle(new SolidColorBrush(frame), null, new Rect(body.X, body.Y, body.Width, m.Border));
        dc.DrawRectangle(new SolidColorBrush(frame), null, new Rect(body.X, body.Bottom - m.Border, body.Width, m.Border));
        dc.DrawRectangle(new SolidColorBrush(frame), null, new Rect(body.X, body.Y, m.Border, body.Height));
        dc.DrawRectangle(new SolidColorBrush(frame), null, new Rect(body.Right - m.Border, body.Y, m.Border, body.Height));
        var lit = new[] { Theme.Darken2, Theme.Lighten2, 1.0, 1.0735, Theme.Darken2 };
        var shaded = new[] { Theme.Darken3, 1.0735, 1.0, Theme.Lighten2, Theme.Lighten2 };
        for (var i = 0; i < 5; i++)
        {
            var o = i * l;
            var r = new Rect(body.X + o, body.Y + o, Math.Max(0, body.Width - 2 * o), Math.Max(0, body.Height - 2 * o));
            Line(dc, Theme.Tint(frame, shaded[i]), r.X, r.Bottom - l, r.Width, l);
            Line(dc, Theme.Tint(frame, shaded[i]), r.Right - l, r.Y, l, r.Height);
            Line(dc, Theme.Tint(frame, lit[i]), r.X, r.Y, r.Width - l, l);
            Line(dc, Theme.Tint(frame, lit[i]), r.X, r.Y, l, r.Height - l);
        }
        // Where the window can be resized from: two short lines across the bottom right corner.
        if (_zoom is not null && _window.WindowState != WindowState.Maximized)
        {
            const double reach = 22;
            Line(dc, Theme.Tint(frame, Theme.Darken2), body.Right - m.Border, body.Bottom - reach, m.Border, l);
            Line(dc, Theme.Tint(frame, Theme.Darken2), body.Right - reach, body.Bottom - m.Border, l, m.Border);
        }
        dc.Pop();
    }

    /// <summary>
    /// Haiku's tab (its background and edges, not its title or boxes): a gradient from nearly white
    /// down to the tab colour, framed dark, lit inside. Also what other programs' windows wear.
    /// </summary>
    internal static void DrawTab(DrawingContext dc, double width, double height, double l, Color tab)
    {
        var frame = Theme.Color(ThemeColor.Menu);
        dc.DrawRectangle(Theme.Gradient(Theme.Tint(tab, 0.1925), tab), null, new Rect(0, 0, width, height));
        Line(dc, Theme.Tint(frame, Theme.Darken2), 0, 0, width, l);                  // top
        Line(dc, Theme.Tint(frame, Theme.Darken2), 0, 0, l, height);                 // left
        Line(dc, Theme.Tint(frame, Theme.Darken3), width - l, 0, l, height);         // right
        Line(dc, Theme.Tint(tab, Theme.Lighten2), l, l, width - 2 * l, l);
        Line(dc, Theme.Tint(tab, Theme.Lighten2), l, l, l, height - l);
        Line(dc, Theme.Tint(tab, 1.0735), width - 2 * l, l, l, height - l);
    }

    /// <summary>The tab's colour for a window in front, or (light grey) one that isn't.</summary>
    internal static Color TabColorFor(bool active) => active ? Theme.Color(ThemeColor.TitleTab) : Theme.Tint(Theme.Color(ThemeColor.Menu), Theme.Lighten1);

    private static void Line(DrawingContext dc, Color c, double x, double y, double w, double h)
    {
        if (w <= 0 || h <= 0) return;
        var b = new SolidColorBrush(c);
        b.Freeze();
        dc.DrawRectangle(b, null, new Rect(x, y, w, h));
    }

    // ------------------------------------------------------------ the window's shape

    /// <summary>Cuts the window to the tab and the frame below it: beside the tab is the desktop.</summary>
    private void Cut()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero || ActualWidth <= 0) return;
        var m = Metrics();
        var s = Scale;
        int Px(double v) => (int)Math.Round(v * s);
        var region = CreateRectRgn(0, 0, Px(m.TabWidth), Px(m.TabHeight) + 1);
        var body = CreateRectRgn(0, Px(m.TabHeight), Px(ActualWidth), Px(ActualHeight));
        CombineRgn(region, region, body, 2 /* RGN_OR */);
        DeleteObject(body);
        if (SetWindowRgn(handle, region, true) == 0) DeleteObject(region); // the window owns it once set
    }

    private static void Corners(IntPtr handle, bool round)
    {
        if (handle == IntPtr.Zero) return;
        var preference = round ? 0 /* DWMWCP_DEFAULT */ : 1 /* DWMWCP_DONOTROUND */;
        DwmSetWindowAttribute(handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref preference, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NcCalcSizeParams { public int Left, Top, Right, Bottom; } // the first of its rectangles is all that's changed

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr dest, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr region, bool redraw);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>
/// A close or zoom box on a Haiku tab (a window's, or a garden's): squares in a gradient from
/// white to the tab's colour, framed dark; pressed, the gradient turns round.
/// </summary>
public sealed class HaikuBox : FrameworkElement
{
    private readonly Func<Color> _tab;
    private readonly bool _zoom;
    private readonly Action _click;
    private bool _pressed;

    public HaikuBox(bool zoom, Func<Color> tab, Action click, string name)
    {
        _zoom = zoom;
        _tab = tab;
        _click = click;
        ToolTip = name;
        AutomationProperties.SetName(this, name);
    }

    internal void Click() => _click();

    protected override AutomationPeer OnCreateAutomationPeer() => new BoxPeer(this);

    /// <summary>A button to screen readers and UI Automation, which can press it.</summary>
    private sealed class BoxPeer(HaikuBox box) : FrameworkElementAutomationPeer(box), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => "HaikuFrameBox";
        protected override bool IsControlElementCore() => true;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
        public void Invoke() => box.Dispatcher.BeginInvoke(box.Click);
    }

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
        var p = e.GetPosition(this);
        if (p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight) _click();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _pressed = false;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = ActualWidth;
        if (size <= 0) return;
        var tab = _tab();
        if (_zoom)
        {
            // Two overlapping boxes: the big one down and right, the small one on top of it.
            var inset1 = Math.Floor(size / 4);
            var inset2 = Math.Floor(size / 2.1);
            Box(dc, new Rect(inset1, inset1, size - inset1, size - inset1), tab);
            Box(dc, new Rect(0, 0, size - inset2, size - inset2), tab);
        }
        else Box(dc, new Rect(0, 0, size, size), tab);
    }

    private void Box(DrawingContext dc, Rect r, Color tab)
    {
        var (from, to) = _pressed ? (tab, Colors.White) : (Colors.White, tab);
        var fill = new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1));
        fill.Freeze();
        var pen = new Pen(new SolidColorBrush(Theme.Tint(tab, Theme.Darken2)), 1);
        pen.Freeze();
        dc.DrawRectangle(fill, pen, new Rect(r.X + 0.5, r.Y + 0.5, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1)));
    }
}
