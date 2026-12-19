using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Spells.Models;
using static Huma.Core.Native.NativeMethods;

namespace Spells.Views;

/// <summary>
/// The spell being cast, on the screen it started on: the pointer's path in the chosen
/// <see cref="TrailStyle"/> and the theme's accent colour (drawn by <see cref="TrailPainter"/>), and
/// beside the pointer what it will do. Click-through and never activated, so the program under it
/// keeps the keys and the mouse.
/// </summary>
internal sealed class SpellTrail : Window
{
    private readonly Canvas _canvas = new();
    private readonly TrailPainter _painter = new();
    private readonly Border _label = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 5) };
    private readonly TextBlock _text = new() { FontSize = 14 };
    private IntPtr _hwnd;

    public SpellTrail()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Title = "HUMA spell";
        _label.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        _label.Child = _text;
        _canvas.Children.Add(_label);
        var root = new Grid();
        root.Children.Add(_painter);
        root.Children.Add(_canvas);
        Content = root;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        };
    }

    // The window covers only the spell drawn so far (and its label), grown in steps as it grows:
    // a see-through window takes memory for every pixel it covers, kept for good once taken, and a
    // whole screen's worth is tens of MB where a spell needs a few.
    private const int Step = 256;              // pixels added around the spell each time it grows
    private const int LabelRoomX = 440, LabelRoomY = 80; // pixels kept free right and below the pointer for the label
    private RECT _screen;                      // the screen it's on
    private RECT _bounds;                      // what the window covers now

    /// <summary>A new spell from <paramref name="magicstart"/> (screen pixels), drawn as <paramref name="look"/>.</summary>
    public void Begin(POINT start, TrailStyle look)
    {
        _painter.Look = look;
        _painter.Accent = TryFindResource("Huma.Accent") is SolidColorBrush accent ? accent.Color : _painter.Accent;
        _painter.Reset();
        _label.Visibility = Visibility.Collapsed;
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        _screen = GetMonitorInfo(MonitorFromPoint(start, MONITOR_DEFAULTTONEAREST), ref info)
            ? info.rcMonitor
            : new RECT { Left = start.X - Step, Top = start.Y - Step, Right = start.X + Step, Bottom = start.Y + Step };
        _bounds = default;
        if (!IsVisible) Show();
        Add(start);
    }

    /// <summary>The pointer at <paramref name="pt"/>; <paramref name="what"/>: what the spell does so far (null: nothing yet).</summary>
    public void Move(POINT pt, string? what)
    {
        var at = Add(pt, labelled: what is not null);
        if (what is null)
        {
            _label.Visibility = Visibility.Collapsed;
            return;
        }
        _text.Text = what;
        _label.Visibility = Visibility.Visible;
        Canvas.SetLeft(_label, at.X + 18);
        Canvas.SetTop(_label, at.Y + 18);
    }

    private Point Add(POINT pt, bool labelled = false)
    {
        Cover(pt, labelled);
        var at = _canvas.PointFromScreen(new Point(pt.X, pt.Y));
        _painter.Add(at);
        return at;
    }

    /// <summary>
    /// Grows the window, if needed, so it covers <paramref name="pt"/> and room around it; what was
    /// drawn so far moves with it when its corner moves, to stay where it was on the screen.
    /// </summary>
    private void Cover(POINT pt, bool labelled)
    {
        var margin = 16;
        var right = pt.X + (labelled ? LabelRoomX : margin);
        var bottom = pt.Y + (labelled ? LabelRoomY : margin);
        var fits = _bounds.Width > 0 && pt.X - margin >= _bounds.Left && pt.Y - margin >= _bounds.Top
                   && right <= _bounds.Right && bottom <= _bounds.Bottom;
        if (fits) return;

        var grown = _bounds.Width > 0 ? _bounds : new RECT { Left = pt.X, Top = pt.Y, Right = pt.X, Bottom = pt.Y };
        if (pt.X - margin < grown.Left) grown.Left = pt.X - Step;
        if (pt.Y - margin < grown.Top) grown.Top = pt.Y - Step;
        if (right > grown.Right) grown.Right = right + Step;
        if (bottom > grown.Bottom) grown.Bottom = bottom + Step;
        // Never beyond the screen it started on.
        grown.Left = Math.Max(grown.Left, _screen.Left);
        grown.Top = Math.Max(grown.Top, _screen.Top);
        grown.Right = Math.Min(grown.Right, _screen.Right);
        grown.Bottom = Math.Min(grown.Bottom, _screen.Bottom);
        if (grown == _bounds) return;

        var first = _bounds.Width == 0;
        var (dx, dy) = (_bounds.Left - grown.Left, _bounds.Top - grown.Top);
        _bounds = grown;
        // Twice: moved to a screen of another scale, WPF resizes the window for it on the first.
        for (var i = 0; i < 2; i++)
            SetWindowPos(_hwnd, new IntPtr(-1) /* HWND_TOPMOST */, grown.Left, grown.Top, grown.Width, grown.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        if (first || (dx == 0 && dy == 0)) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _painter.Offset(dx / scale, dy / scale);
    }

    public void End()
    {
        _painter.Reset();
        _bounds = default;
        Hide();
    }
}
