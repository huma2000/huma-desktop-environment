using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using MagicTabs.Services;

namespace MagicTabs.Views;

/// <summary>
/// Where a dragged window would go: the title bar (or tabs) it's over, lit in the accent colour.
/// The mouse goes through it, and it never takes the focus.
/// </summary>
internal sealed class DropHint : Window
{
    private bool _closing;
    private Win.Rect _shownAt;

    public DropHint()
    {
        Title = "HUMA group hint";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        var accent = Theme.Color(ThemeColor.Accent);
        Content = new Rectangle
        {
            RadiusX = 6, RadiusY = 6, StrokeThickness = 2,
            Stroke = new SolidColorBrush(accent),
            Fill = new SolidColorBrush(Color.FromArgb(0x60, accent.R, accent.G, accent.B)),
        };
        SourceInitialized += (_, _) => Win.MakeTool(Handle, clickThrough: true);
        Closed += (_, _) => _closing = true;
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    public void ShowAt(Win.Rect band)
    {
        if (_closing || (IsVisible && band.SameAs(_shownAt))) return;
        _shownAt = band;
        if (!IsVisible) Show();
        Win.SetWindowPos(Handle, new IntPtr(-1) /* HWND_TOPMOST */, band.Left, band.Top, band.Width, band.Height, Win.SWP_NOACTIVATE | Win.SWP_SHOWWINDOW);
    }

    public void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); }
        catch (InvalidOperationException) { }
    }
}
