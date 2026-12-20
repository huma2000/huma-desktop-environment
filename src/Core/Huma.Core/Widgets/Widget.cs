using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>How the place a widget sits in draws it: text colour, the hover colour, its size (a dock's icon size) and direction.</summary>
public sealed record WidgetLook(Brush Text, Brush Hover, double Size, bool Horizontal);

/// <summary>
/// A widget: a small face that updates itself on <see cref="WidgetTicker"/>'s tick while shown, and
/// details in a flyout (<see cref="Open"/>). Hosts (a dock, a garden, the desktop) place it, open it
/// when it's clicked, add its <see cref="AddOptions">options</see> to their menu, and keep its settings
/// when <see cref="SettingsChanged"/> says they changed.
/// </summary>
public abstract class Widget : Border
{
    protected internal const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    protected Widget(WidgetSettings settings, WidgetLook look)
    {
        Settings = settings;
        Look = look;
        Background = Brushes.Transparent;
        SetResourceReference(CornerRadiusProperty, "Huma.CornerSmall");
        Padding = new Thickness(4, 2, 4, 2);
        WidgetTicker.Follow(this, Update); // not shown yet: the first update comes when it shows
    }

    public WidgetSettings Settings { get; }
    protected WidgetLook Look { get; }

    /// <summary>The options changed (from the widget's menu): the host keeps them and may build it again.</summary>
    public event Action? SettingsChanged;

    protected void Changed() => SettingsChanged?.Invoke();

    /// <summary>
    /// Its state changed (a note's text, a timer started) but not how it's built: the host keeps the
    /// settings without building it again (which would close its flyout).
    /// </summary>
    public event Action? StateChanged;

    protected void Keep() => StateChanged?.Invoke();

    /// <summary>Its flyout takes the keyboard (something is typed in it).</summary>
    protected virtual bool FlyoutTakesKeyboard => false;

    /// <summary>On each tick while shown: the face again.</summary>
    protected abstract void Update();

    /// <summary>What the flyout shows; null: the widget has none.</summary>
    protected virtual FrameworkElement? Details() => null;

    /// <summary>What a double click opens: the program or Windows' page the widget is about; null: nothing more than a click does.</summary>
    protected virtual Action? Program => null;

    private Action? _program;

    // The first click opened the flyout; the second, the program in its place. On letting go, so what
    // opens under the pointer (Task View) doesn't get the end of the click; and handled, so the host
    // doesn't take it for a click or the start of a drag.
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        _program = e.ClickCount == 2 && !OnPart(e.OriginalSource) ? Program : null;
        if (_program is not null) e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_program is not { } program) return;
        _program = null;
        e.Handled = true;
        WidgetFlyout.CloseNow();
        Run(program);
    }

    /// <summary>Whether it's a part of the face with a click of its own (next song, a file): those have a pointer of their own.</summary>
    private bool OnPart(object source)
    {
        for (var at = source as DependencyObject; at is not null && at != this; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is FrameworkElement { Cursor: not null }) return true;
        return false;
    }

    /// <summary>The widget's own entries, added at the top of the host's menu for it.</summary>
    public virtual void AddOptions(ItemsControl menu) { }

    /// <summary>Opens its flyout (or closes it, if open).</summary>
    public void Open() => WidgetFlyout.Toggle(this, () => Details() ?? new TextBlock { Text = KindName(Settings.Kind) }, Look.Horizontal, FlyoutTakesKeyboard);

    public static Widget Create(WidgetSettings settings, WidgetLook look) => settings.Kind switch
    {
        WidgetKind.Clock => new ClockWidget(settings, look),
        WidgetKind.Volume => new VolumeWidget(settings, look),
        WidgetKind.Network => new NetworkWidget(settings, look),
        WidgetKind.Battery => new BatteryWidget(settings, look),
        WidgetKind.Note => new NoteWidget(settings, look),
        WidgetKind.Timer => new TimerWidget(settings, look),
        WidgetKind.Files => new FilesWidget(settings, look),
        WidgetKind.Weather => new WeatherWidget(settings, look),
        WidgetKind.NowPlaying => new NowPlayingWidget(settings, look),
        WidgetKind.Calendar => new CalendarWidget(settings, look),
        WidgetKind.Desktops => new DesktopsWidget(settings, look),
        WidgetKind.Disk => new DiskWidget(settings, look),
        WidgetKind.Phone => new PhoneWidget(settings, look),
        _ => new MeterWidget(settings, look),
    };

    /// <summary>"Clock", "Volume"…: for menus and settings.</summary>
    public static string KindName(WidgetKind kind) => Loc.Get("Widget" + kind);

    /// <summary>The widgets offered, in the order menus list them.</summary>
    public static readonly WidgetKind[] Kinds =
        {
            WidgetKind.Clock, WidgetKind.Volume, WidgetKind.Network, WidgetKind.Battery, WidgetKind.Cpu, WidgetKind.Memory, WidgetKind.Disk,
            WidgetKind.NowPlaying, WidgetKind.Note, WidgetKind.Timer, WidgetKind.Files, WidgetKind.Weather, WidgetKind.Calendar, WidgetKind.Desktops, WidgetKind.Phone,
        };

    // ------------------------------------------------------------ pieces for faces and flyouts

    /// <summary>Face text a size that fits two lines in the host's thickness.</summary>
    protected double FaceFont => Math.Max(9, Math.Round(Look.Size * 0.3));

    protected TextBlock FaceText(bool bold = false) => new()
    {
        FontSize = FaceFont, Foreground = Look.Text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
    };

    protected TextBlock FaceGlyph(string glyph, double share = 0.5) => new()
    {
        Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = Math.Round(Look.Size * share), Foreground = Look.Text,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>The face, as tall as the host's icons (and no wider than them on a dock at a side).</summary>
    protected void SetFace(FrameworkElement face)
    {
        face.VerticalAlignment = VerticalAlignment.Center;
        var holder = new Grid { MinHeight = Look.Size, MinWidth = Look.Horizontal ? 0 : Look.Size };
        if (Look.Horizontal) holder.Children.Add(face);
        else holder.Children.Add(new Viewbox { Child = face, StretchDirection = StretchDirection.DownOnly, MaxWidth = Look.Size });
        Child = holder;
    }

    /// <summary>HUMA's accent colour (as its settings' selected tab), in the current theme.</summary>
    internal static Brush Accent => Application.Current?.TryFindResource("Huma.Accent") as Brush ?? DefaultAccent;

    private static readonly Brush DefaultAccent = MakeDefaultAccent();

    private static Brush MakeDefaultAccent()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0x4A, 0x90, 0xE2));
        brush.Freeze();
        return brush;
    }

    /// <summary>A thin bar filled to <paramref name="share"/> (0 to 1).</summary>
    protected static (Border Track, Border Fill) Bar(double width, double height, Brush fill, Brush track)
    {
        var inner = new Border { Background = fill, CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var outer = new Border { Background = track, CornerRadius = new CornerRadius(height / 2), Width = width, Height = height, Child = inner };
        return (outer, inner);
    }

    /// <summary>
    /// Fills <paramref name="share"/> of the bar, in whole pixels: a change too small to see doesn't
    /// redraw the window around it.
    /// </summary>
    protected static void Fill((Border Track, Border Fill) bar, double share)
    {
        var scale = PresentationSource.FromVisual(bar.Track) is { CompositionTarget: { } target } ? target.TransformToDevice.M11 : 1;
        bar.Fill.Width = Math.Round(bar.Track.Width * Math.Clamp(share, 0, 1) * scale) / scale;
    }

    /// <summary>The empty part of a bar or graph: the theme's hint colour, faint.</summary>
    protected static Brush FlyoutTrack => Track(0x40);

    internal static Brush Track(byte alpha)
    {
        var hint = Theme.Color(ThemeColor.Hint);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, hint.R, hint.G, hint.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>The flyout's main reading (the time, the processor's use), in HUMA's heading type, larger.</summary>
    protected static TextBlock Big() => new() { FontSize = Math.Round(Theme.FontSize * 1.67), FontWeight = FontWeights.SemiBold };

    /// <summary>A line of text; a faint one (<paramref name="opacity"/> under 1) in HUMA's hint colour.</summary>
    protected static TextBlock Line(string text = "", double opacity = 1)
    {
        var line = new TextBlock { Text = text, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        if (opacity < 1) line.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
        return line;
    }

    /// <summary>A section's title, as in HUMA's settings.</summary>
    protected static TextBlock Heading(string text) => new() { Text = text, FontSize = Theme.FontSize + 1, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    /// <summary>A small rounded thing (a button, a row, a day) in the theme's small corners.</summary>
    internal static T Rounded<T>(T border) where T : Border
    {
        border.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerSmall");
        return border;
    }

    /// <summary>A link at the flyout's foot ("Network settings").</summary>
    protected static TextBlock Link(string text, Action click)
    {
        var link = new TextBlock { Text = text, Margin = new Thickness(0, 12, 0, 0), Cursor = Cursors.Hand };
        link.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Accent");
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            WidgetFlyout.CloseNow();
            Run(click);
        };
        return link;
    }

    /// <summary>Opens a settings page or program; a failure is logged, not thrown.</summary>
    protected static void Run(Action open)
    {
        try
        {
            open();
        }
        catch (Exception ex)
        {
            Log.Error("A widget couldn't open what was asked", ex);
        }
    }

    /// <summary>What <see cref="Open(string)"/> opens things with (replaced when tested).</summary>
    internal static Action<string> Opener { get; set; } = Launch.Open;

    protected static void Open(string uriOrProgram) => Run(() => Opener(uriOrProgram));

    /// <summary>Opens <paramref name="address"/> if a program takes its kind ("ms-clock:"); null: none does.</summary>
    protected static Action? Through(string address)
    {
        using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(address[..address.IndexOf(':')]);
        return key?.GetValue("URL Protocol") is null ? null : () => Open(address);
    }

    protected static MenuItem Check(string key, bool on, Action<bool> set)
    {
        var item = new MenuItem { Header = Loc.Get(key), IsCheckable = true, IsChecked = on };
        item.Click += (_, _) => set(item.IsChecked);
        return item;
    }

    protected static MenuItem Entry(string text, Action click)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => click();
        return item;
    }

    /// <summary>The user's formats (their regional settings), whatever HUMA's language is.</summary>
    protected static CultureInfo Formats => CultureInfo.CurrentCulture;
}
