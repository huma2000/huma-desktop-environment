using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MagicDocks.Views;

/// <summary>
/// A program's balloon (<c>Shell_NotifyIcon</c> with <c>NIF_INFO</c>) when there's no Explorer to
/// show it (HDE as the shell, v0.32): a small note in the main screen's bottom right corner, with
/// the program's icon, its title and text. Clicked, the program is told (as Explorer tells it);
/// it goes by itself after a few seconds, or with its close box. One at a time: a new one takes
/// the place of the one shown. It never takes the focus.
/// </summary>
internal sealed class BalloonToast : Window
{
    private static BalloonToast? _shown;
    private readonly NotificationIcon _icon;
    private readonly DispatcherTimer _timer;
    private bool _told;

    public static void Show(NotificationIcon icon, string title, string text)
    {
        _shown?.End(TrayService.Click.BalloonClosed);
        _shown = new BalloonToast(icon, title, text);
        _shown.Show();
        TrayService.Send(icon, TrayService.Click.BalloonShown, 0, 0);
    }

    private BalloonToast(NotificationIcon icon, string title, string text)
    {
        _icon = icon;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 380;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        BorderThickness = new Thickness(1);
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));

        var image = new Image { Source = icon.Image, Width = 32, Height = 32, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        var words = new StackPanel { MaxWidth = 280 };
        if (title.Length > 0) words.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        words.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        var close = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 2), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(close, Loc.Get("DockBalloonClose"));
        close.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        close.Click += (_, e) =>
        {
            e.Handled = true;
            End(TrayService.Click.BalloonClosed);
        };
        var row = new DockPanel { Margin = new Thickness(14, 12, 10, 14) };
        DockPanel.SetDock(image, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(close, System.Windows.Controls.Dock.Right);
        row.Children.Add(image);
        row.Children.Add(close);
        row.Children.Add(words);
        Content = row;
        System.Windows.Automation.AutomationProperties.SetName(this, title.Length > 0 ? title : text);

        MouseLeftButtonUp += (_, _) => End(TrayService.Click.BalloonClicked);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(6 + text.Length / 40, 6, 15)) };
        _timer.Tick += (_, _) => End(TrayService.Click.BalloonTimedOut);
        // Held under the pointer, it stays.
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowLongPtr(handle, -20).ToInt64();
            NativeMethods.SetWindowLongPtr(handle, -20, new IntPtr(ex | 0x08000000 /* WS_EX_NOACTIVATE */ | 0x80 /* WS_EX_TOOLWINDOW */));
        };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 12;
            Top = area.Bottom - ActualHeight - 12;
            _timer.Start();
        };
    }

    private void End(TrayService.Click how)
    {
        if (_told) return;
        _told = true;
        _timer.Stop();
        TrayService.Send(_icon, how, 0, 0);
        if (_shown == this) _shown = null;
        Close();
    }
}
