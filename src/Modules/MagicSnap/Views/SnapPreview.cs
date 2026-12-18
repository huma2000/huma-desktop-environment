using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using static Huma.Core.Native.WindowFrames;

namespace MagicSnap.Views;

/// <summary>Where a dragged window will go if dropped now: a see-through rectangle in the accent colour, click-through, never activated.</summary>
internal sealed class SnapPreview : Window
{
    private IntPtr _hwnd;
    private RECT _shown;

    public SnapPreview()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Title = "HUMA snap preview";
        var fill = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Margin = new Thickness(6) };
        fill.SetResourceReference(Border.BorderBrushProperty, "Huma.Accent");
        var inside = new Border { CornerRadius = new CornerRadius(7), Opacity = 0.25 };
        inside.SetResourceReference(Border.BackgroundProperty, "Huma.Accent");
        inside.Margin = new Thickness(7);
        Content = new Grid { Children = { inside, fill } };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(_hwnd, -20).ToInt64();
            SetWindowLongPtr(_hwnd, -20, new IntPtr(ex | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */));
        };
    }

    /// <summary>Shown over <paramref name="to"/> (screen pixels).</summary>
    public void ShowAt(RECT to)
    {
        if (!IsVisible) Show();
        if (_shown.Left == to.Left && _shown.Top == to.Top && _shown.Right == to.Right && _shown.Bottom == to.Bottom) return;
        _shown = to;
        // Twice: moved to a screen of another scale, WPF resizes the window for it on the first.
        for (var i = 0; i < 2; i++) SetWindowPos(_hwnd, new IntPtr(-1), to.Left, to.Top, to.Right - to.Left, to.Bottom - to.Top, 0x0010 | 0x0040 /* NOACTIVATE | SHOWWINDOW */);
    }

    public void HideNow()
    {
        _shown = default;
        if (IsVisible) Hide();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
