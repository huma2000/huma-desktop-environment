using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shell.Views;

/// <summary>
/// The small overlay the volume and media keys show (Explorer's, when it's not there): a symbol,
/// the volume as a bar and a number, or what plays now. Above the bottom of the main screen's work
/// area, in the middle; it never takes the focus and goes after two seconds. One window, kept.
/// </summary>
public sealed class KeyOverlay : Window
{
    private static KeyOverlay? _shown;
    private readonly TextBlock _symbol, _text, _detail;
    private readonly ProgressBar _bar;
    private readonly DispatcherTimer _timer;

    public static void ShowVolume(float level, bool muted)
    {
        var percent = (int)MathF.Round(level * 100);
        var symbol = muted || percent == 0 ? "" : percent < 34 ? "" : percent < 67 ? "" : "";
        Get().Show(symbol, muted ? Loc.Get("ShellOsdMuted") : percent.ToString(Loc.Culture), null, muted ? null : percent,
            muted ? Loc.Get("ShellOsdMuted") : Loc.Format("ShellOsdVolume", percent));
    }

    public static void ShowMedia(string title, string artist, bool playing)
    {
        var name = title.Length > 0 ? title : Loc.Get(playing ? "ShellOsdPlaying" : "ShellOsdPaused");
        Get().Show(playing ? "" : "", name, artist.Length > 0 ? artist : null, null, name);
    }

    /// <summary>HDE's desktop shown (switching without Explorer): its number, and how many there are.</summary>
    public static void ShowDesktop(int index, int count) =>
        Get().Show("\uE7C4", Loc.Format("ShellOsdDesktop", index + 1), null, null, Loc.Format("ShellOsdDesktopOf", index + 1, count));

    /// <summary>The window in front pinned to every desktop, or back on this one only.</summary>
    public static void ShowPinned(bool pinned)
    {
        var text = Loc.Get(pinned ? "ShellOsdPinned" : "ShellOsdUnpinned");
        Get().Show(pinned ? "\uE718" : "\uE77A", text, null, null, text);
    }

    /// <summary>The keyboard language switched to (by the command, without the switcher's list).</summary>
    public static void ShowLanguage(string name) => Get().Show("\uE8D3", name, null, null, name);

    /// <summary>Caps Lock or Num Lock pressed: now on or off.</summary>
    public static void ShowLockKey(bool caps, bool on)
    {
        var text = Loc.Get(caps ? (on ? "ShellOsdCapsOn" : "ShellOsdCapsOff") : (on ? "ShellOsdNumOn" : "ShellOsdNumOff"));
        Get().Show(caps ? "\uE84B" : "\uE75F", text, null, null, text);
    }

    /// <summary>The screen's brightness changed (its keys, without Explorer).</summary>
    public static void ShowBrightness(int percent) =>
        Get().Show("\uE706", percent.ToString(Loc.Culture), null, percent, Loc.Format("ShellOsdBrightness", percent));

    private static KeyOverlay Get() => _shown ??= new KeyOverlay();

    private KeyOverlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        IsHitTestVisible = false;

        _symbol = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        _text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260, FontWeight = FontWeights.SemiBold };
        _detail = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260, Opacity = 0.75 };
        _bar = new ProgressBar { Width = 140, Height = 4, Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), BorderThickness = new Thickness(0) };
        _bar.SetResourceReference(ForegroundProperty, "Huma.Accent");
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _text, _detail } };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { _symbol, _bar, words } };
        var card = new Border
        {
            Padding = new Thickness(16, 10, 18, 10),
            Margin = new Thickness(8),
            BorderThickness = new Thickness(1),
            Child = row,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.3 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        card.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Content = card;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Hide();
        };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var ex = NativeMethods.GetWindowLongPtr(handle, -20).ToInt64();
            // Never activated, clicks go through, not in Alt+Tab.
            NativeMethods.SetWindowLongPtr(handle, -20, new IntPtr(ex | 0x08000000 | 0x20 | 0x80));
        };
        SizeChanged += (_, _) => Place();
    }

    private void Show(string symbol, string text, string? detail, int? percent, string spoken)
    {
        _symbol.Text = symbol;
        _text.Text = text;
        _detail.Text = detail ?? "";
        _detail.Visibility = detail is null ? Visibility.Collapsed : Visibility.Visible;
        _bar.Visibility = percent is null ? Visibility.Collapsed : Visibility.Visible;
        _bar.Value = percent ?? 0;
        System.Windows.Automation.AutomationProperties.SetName(this, spoken);
        if (!IsVisible) Show();
        Place();
        _timer.Stop();
        _timer.Start();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Bottom - ActualHeight - 48;
    }
}
