using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Views;

/// <summary>
/// Shows which desktop page is on screen for a moment after switching ("● ○ ○  Work"), at the
/// bottom of the monitor the mouse is on. Click-through and never takes focus.
/// </summary>
public sealed class PageIndicator : Window
{
    private static PageIndicator? _instance;

    private readonly TextBlock _dots = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock _name = new() { FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1400) };

    private PageIndicator()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = Top = -32000;

        var panel = new StackPanel();
        panel.Children.Add(_dots);
        panel.Children.Add(_name);
        _dots.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHeading");
        _name.SetResourceReference(TextBlock.FontSizeProperty, "Huma.SettingsFontSize");
        var border = new Border { Padding = new Thickness(20, 10, 20, 10), BorderThickness = new Thickness(1), Child = panel };
        border.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        border.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerPopup");
        border.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        _dots.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        _name.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        Content = border;

        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => { if (!_hide.IsEnabled) Hide(); };
            BeginAnimation(OpacityProperty, fade);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    public static void Show(GardenManager manager)
    {
        _instance ??= new PageIndicator();
        _instance.ShowPage(manager);
    }

    private void ShowPage(GardenManager manager)
    {
        var count = manager.Config.Pages.Count;
        var current = manager.Config.CurrentPage;
        _dots.Text = string.Join("  ", Enumerable.Range(0, count).Select(i => i == current ? "●" : "○"));
        _name.Text = manager.PageName(current);

        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        UpdateLayout();

        // Centered at the bottom of the work area of the monitor the mouse is on (physical pixels).
        var monitor = manager.Display.AtCursor();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (GetWindowRect(hwnd, out var r))
        {
            var x = monitor.Work.Left + (monitor.Work.Width - r.Width) / 2;
            var y = monitor.Work.Bottom - r.Height - (int)(48 * monitor.Scale);
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }
        _hide.Stop();
        _hide.Start();
    }
}
