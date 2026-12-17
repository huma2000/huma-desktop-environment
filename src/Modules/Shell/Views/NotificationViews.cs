using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shell.Views;

/// <summary>A notification drawn as a card: the app, its texts and pictures, its boxes and buttons. Shared by the pop-ups and the notification center.</summary>
internal static class ToastCard
{
    public static Border Build(WindowsToast toast, Action closed, Action? acted = null)
    {
        var inputs = new Dictionary<string, Func<string>>();
        var stack = new StackPanel();

        // The app: its icon, name and the time; the close box.
        var appIcon = WindowApps.Icon(IntPtr.Zero, toast.AppId, null, 16, 1.0);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var close = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Padding = new Thickness(6, 3, 6, 3), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = true };
        close.SetResourceReference(Control.ForegroundProperty, "Huma.MenuForeground");
        System.Windows.Automation.AutomationProperties.SetName(close, Loc.Get("ShellNoteClose"));
        close.Click += (_, e) =>
        {
            e.Handled = true;
            closed();
        };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        if (appIcon is not null) head.Children.Add(new Image { Source = appIcon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) });
        head.Children.Add(new TextBlock { Text = $"{WindowApps.Name(toast.AppId, null)}  ·  {toast.Arrived.ToLocalTime().ToString("t", Loc.Culture)}", Opacity = 0.7, FontSize = Theme.Scaled(11), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(head);

        if (Picture(toast.Hero) is { } hero) stack.Children.Add(new Image { Source = hero, MaxHeight = 160, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 0, 8) });
        var row = new DockPanel();
        if (Picture(toast.AppLogo) is { } logo)
        {
            var image = new Image { Source = logo, Width = 40, Height = 40, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(image, Dock.Left);
            row.Children.Add(image);
        }
        var words = new StackPanel();
        if (toast.Title.Length > 0) words.Children.Add(new TextBlock { Text = toast.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 60 });
        foreach (var line in toast.Body) words.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, MaxHeight = 80, Margin = new Thickness(0, 2, 0, 0) });
        if (toast.Attribution is { } by) words.Children.Add(new TextBlock { Text = by, Opacity = 0.6, FontSize = Theme.Scaled(11), Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(words);
        stack.Children.Add(row);
        if (Picture(toast.Image) is { } inline) stack.Children.Add(new Image { Source = inline, MaxHeight = 200, Margin = new Thickness(0, 8, 0, 0) });

        foreach (var input in toast.Inputs)
        {
            if (input.Type == "selection" && input.Choices.Count > 0)
            {
                var pick = new ComboBox { Margin = new Thickness(0, 8, 0, 0) };
                foreach (var (_, content) in input.Choices) pick.Items.Add(content);
                pick.SelectedIndex = 0;
                inputs[input.Id] = () => pick.SelectedIndex >= 0 ? input.Choices[pick.SelectedIndex].Id : "";
                stack.Children.Add(pick);
            }
            else
            {
                var box = new TextBox { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(4, 3, 4, 3) };
                System.Windows.Automation.AutomationProperties.SetName(box, input.PlaceHolder.Length > 0 ? input.PlaceHolder : input.Id);
                if (input.PlaceHolder.Length > 0) box.ToolTip = input.PlaceHolder;
                inputs[input.Id] = () => box.Text;
                stack.Children.Add(box);
            }
        }
        Dictionary<string, string> Typed() => inputs.ToDictionary(i => i.Key, i => i.Value());

        if (toast.Actions.Count > 0)
        {
            var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var action in toast.Actions)
            {
                var button = new Button { Content = action.Content, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 4, 8, 4) };
                button.Click += (_, e) =>
                {
                    e.Handled = true;
                    WindowsNotifications.Activate(toast, action, Typed());
                    acted?.Invoke();
                };
                buttons.Children.Add(button);
            }
            stack.Children.Add(buttons);
        }

        var card = new Border { Padding = new Thickness(14, 10, 10, 14), BorderThickness = new Thickness(1), Child = stack, Cursor = Cursors.Hand };
        card.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        card.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        card.SetResourceReference(TextElement.ForegroundProperty, "Huma.MenuForeground");
        System.Windows.Automation.AutomationProperties.SetName(card, toast.Title.Length > 0 ? toast.Title : string.Join(" ", toast.Body));
        // The card itself: what clicking the notification does.
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && (Parent<ButtonBase>(source) is not null || Parent<TextBox>(source) is not null || Parent<ComboBox>(source) is not null)) return;
            e.Handled = true;
            WindowsNotifications.Activate(toast, null, Typed());
            acted?.Invoke();
        };
        return card;
    }

    private static T? Parent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var at = child; at is not null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is T found) return found;
        return null;
    }

    /// <summary>A picture from this PC, read now (the program may delete it), at most 400 pixels wide.</summary>
    private static ImageSource? Picture(string? path)
    {
        if (path is null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 400;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or UriFormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// New notifications popping up in the main screen's bottom right corner, the newest at the bottom,
/// three at most; each goes after a few seconds (reminders, alarms and calls stay), and stays while
/// the pointer is over it. They never take the focus until clicked (a box to type in needs it).
/// </summary>
public sealed class ToastPopup : Window
{
    private static readonly List<ToastPopup> Shown = new();
    private const int Most = 3;
    private readonly WindowsToast _toast;
    private readonly DispatcherTimer _timer;

    public static void Show(WindowsToast toast)
    {
        if (WindowsNotifications.DoNotDisturb || NotificationCenter.IsOpen) return;
        Close(toast.Id);
        while (Shown.Count >= Most) Shown[0].End();
        var popup = new ToastPopup(toast);
        Shown.Add(popup);
        popup.Show();
        Arrange();
    }

    public static void Close(long id)
    {
        foreach (var popup in Shown.Where(p => p._toast.Id == id).ToList()) popup.End();
    }

    public static void CloseAll()
    {
        foreach (var popup in Shown.ToList()) popup.End();
    }

    private ToastPopup(WindowsToast toast)
    {
        _toast = toast;
        WindowStyle = WindowStyle.None;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") }); // buttons, boxes and sliders in the theme's colors, not Windows' light ones
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        Content = new Border
        {
            Margin = new Thickness(8),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.35 },
            Child = ToastCard.Build(toast, () => WindowsNotifications.Dismiss(toast), End),
        };
        var stays = toast.Scenario is "reminder" or "alarm" or "incomingCall" or "urgent";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _timer.Tick += (_, _) => End(); // gone from the corner, still in the notification center
        if (!stays) _timer.Start();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => { if (!stays && !IsKeyboardFocusWithin) _timer.Start(); };
        SizeChanged += (_, _) => Arrange();
    }

    private void End()
    {
        _timer.Stop();
        if (!Shown.Remove(this)) return;
        Close();
        Arrange();
    }

    /// <summary>Stacked upward from the bottom right corner of the main screen's work area.</summary>
    private static void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 4;
        for (var i = Shown.Count - 1; i >= 0; i--)
        {
            var popup = Shown[i];
            popup.Left = area.Right - popup.Width - 4;
            popup.Top = bottom - popup.ActualHeight;
            bottom = popup.Top;
        }
    }
}

/// <summary>
/// HDE's notification center: every notification Windows keeps, newest first, in a panel along the
/// right edge of the main screen; Clear all, and Do not disturb. Opened with Win+N (HDE as the
/// shell) or from a dock; it closes when something else is clicked.
/// </summary>
public sealed class NotificationCenter : Window
{
    private static NotificationCenter? _open;
    private readonly StackPanel _list = new();
    private readonly TextBlock _empty;
    private readonly CheckBox _quiet;

    public static bool IsOpen => _open is not null;

    public static void Toggle()
    {
        if (_open is { } open)
        {
            open.Close();
            return;
        }
        ToastPopup.CloseAll();
        _open = new NotificationCenter();
        _open.Show();
        _open.Activate();
    }

    public static void CloseNow() => _open?.Close();

    private NotificationCenter()
    {
        WindowStyle = WindowStyle.None;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") }); // buttons, boxes and sliders in the theme's colors, not Windows' light ones
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Title = Loc.Get("HumaNoteCenter");
        var area = SystemParameters.WorkArea;
        Width = 400;
        Height = area.Height - 16;
        Left = area.Right - Width - 8;
        Top = area.Top + 8;

        var heading = new TextBlock { Text = Loc.Get("HumaNoteCenter"), FontSize = Theme.Scaled(16), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { Content = Loc.Get("ShellNoteClearAll"), Padding = new Thickness(8, 3, 8, 3) };
        clear.Click += (_, _) => WindowsNotifications.ClearAll();
        var top = new DockPanel { Margin = new Thickness(4, 0, 4, 10) };
        DockPanel.SetDock(clear, Dock.Right);
        top.Children.Add(clear);
        top.Children.Add(heading);
        _quiet = new CheckBox { Content = Loc.Get("ShellNoteDnd"), IsChecked = WindowsNotifications.DoNotDisturb, Margin = new Thickness(4, 0, 4, 10) };
        _quiet.Click += (_, _) => WindowsNotifications.DoNotDisturb = _quiet.IsChecked == true;
        _empty = new TextBlock { Text = Loc.Get("ShellNoteNone"), Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0) };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_quiet, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(_quiet);
        layout.Children.Add(scroll);
        var panel = new Border { Padding = new Thickness(12), BorderThickness = new Thickness(1), Child = layout };
        panel.SetResourceReference(Border.BackgroundProperty, "Huma.DialogBackground");
        panel.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        panel.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        panel.SetResourceReference(TextElement.ForegroundProperty, "Huma.MenuForeground");
        Content = panel;

        Fill();
        WindowsNotifications.Changed += Fill;
        Deactivated += (_, _) => Close();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) =>
        {
            WindowsNotifications.Changed -= Fill;
            if (_open == this) _open = null;
        };
    }

    private void Fill()
    {
        _quiet.IsChecked = WindowsNotifications.DoNotDisturb;
        _list.Children.Clear();
        var all = WindowsNotifications.Current;
        _list.Children.Add(_empty);
        _empty.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var toast in all)
        {
            var card = ToastCard.Build(toast, () => WindowsNotifications.Dismiss(toast), Close);
            card.Margin = new Thickness(0, 0, 0, 8);
            _list.Children.Add(card);
        }
    }
}
