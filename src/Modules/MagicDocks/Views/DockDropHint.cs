using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace MagicDocks.Views;

/// <summary>Where a dragged dock will go on the edge if let go now: a see-through rectangle in the accent colour, which the mouse goes through.</summary>
internal sealed class DockDropHint : Window
{
    private IntPtr _handle;
    private NativeMethods.RECT _shown;

    public DockDropHint()
    {
        Title = "HUMA dock place";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = Height = 1;
        var corners = new CornerRadius(Theme.Corners.Surface);
        Content = new Grid
        {
            Children =
            {
                new Border { Background = Theme.Brush(ThemeColor.Accent), CornerRadius = corners, Opacity = 0.3 },
                new Border { BorderBrush = Theme.Brush(ThemeColor.Accent), CornerRadius = corners, BorderThickness = new Thickness(2) },
            },
        };
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowLongPtr(_handle, -20).ToInt64();
            NativeMethods.SetWindowLongPtr(_handle, -20, new IntPtr(ex | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */));
        };
    }

    /// <summary>Shown over <paramref name="to"/> (physical pixels); null: hidden.</summary>
    public void ShowAt(NativeMethods.RECT? to)
    {
        if (to is not { } r)
        {
            _shown = default;
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible) Show();
        if (_shown == r) return;
        _shown = r;
        // Twice: moved to a screen of another scale, WPF resizes the window for it on the first.
        for (var i = 0; i < 2; i++) NativeMethods.SetWindowPos(_handle, new IntPtr(-1), r.Left, r.Top, r.Width, r.Height, 0x10 /* SWP_NOACTIVATE */);
    }
}
