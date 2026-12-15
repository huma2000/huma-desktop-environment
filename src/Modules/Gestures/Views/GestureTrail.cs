using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using static Huma.Core.Native.NativeMethods;

namespace Gestures.Views;

/// <summary>
/// The sign being drawn, on the screen it started on: a line along the pointer's path in the
/// theme's accent colour, and beside the pointer what the sign will do. Click-through and never
/// activated, so the program under it keeps the keys and the mouse.
/// </summary>
internal sealed class GestureTrail : Window
{
    private readonly Canvas _canvas = new();
    private readonly Polyline _line = new() { StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.85 };
    private readonly Border _label = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 5) };
    private readonly TextBlock _text = new() { FontSize = 14 };
    private IntPtr _hwnd;

    public GestureTrail()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Title = "HUMA gesture";
        _line.SetResourceReference(Shape.StrokeProperty, "Huma.Accent");
        _label.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        _label.Child = _text;
        _canvas.Children.Add(_line);
        _canvas.Children.Add(_label);
        Content = _canvas;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        };
    }

    /// <summary>A new sign from <paramref name="start"/> (screen pixels): shown over that screen.</summary>
    public void Begin(POINT start)
    {
        _line.Points.Clear();
        _label.Visibility = Visibility.Collapsed;
        if (!IsVisible) Show();
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (GetMonitorInfo(MonitorFromPoint(start, MONITOR_DEFAULTTONEAREST), ref info))
        {
            var r = info.rcMonitor;
            // Twice: moved to a screen of another scale, WPF resizes the window for it on the first.
            for (var i = 0; i < 2; i++) SetWindowPos(_hwnd, new IntPtr(-1) /* HWND_TOPMOST */, r.Left, r.Top, r.Width, r.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        Add(start);
    }

    /// <summary>The pointer at <paramref name="pt"/>; <paramref name="what"/>: what the sign does so far (null: nothing yet).</summary>
    public void Move(POINT pt, string? what)
    {
        var at = Add(pt);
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

    private Point Add(POINT pt)
    {
        var at = _canvas.PointFromScreen(new Point(pt.X, pt.Y));
        if (_line.Points.Count < 5000) _line.Points.Add(at);
        return at;
    }

    public void End()
    {
        _line.Points.Clear();
        Hide();
    }
}
