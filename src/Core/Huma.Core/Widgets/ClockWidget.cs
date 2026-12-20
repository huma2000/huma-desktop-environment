using System.Windows;
using System.Windows.Controls;

namespace Huma.Core.Widgets;

/// <summary>The time and date, as on the taskbar; the month and other places' times when clicked, and a calendar's events if asked (<see cref="DateWidget"/>).</summary>
internal sealed class ClockWidget : DateWidget
{
    private readonly TextBlock _time, _date;

    public ClockWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _time = FaceText();
        _date = FaceText();
        if (look.Size >= 64)
        {
            // Big (on the desktop): the time stands out over the date.
            _time.FontSize = Math.Round(FaceFont * 1.4);
            _time.FontWeight = FontWeights.SemiBold;
            _date.FontSize = Math.Round(FaceFont * 0.75);
            _date.Opacity = 0.8;
        }
        var face = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        face.Children.Add(_time);
        if (settings.Date) face.Children.Add(_date);
        SetFace(face);
    }

    protected override bool ShowsTime => true;

    protected override void Face(DateTime now)
    {
        _time.Text = Time(now, Settings.Seconds);
        _date.Text = now.ToString(Look.Horizontal ? Formats.DateTimeFormat.ShortDatePattern : ShortDayMonth(), Formats);
        ToolTip = Tip(now);
    }

    /// <summary>"8/12" or "12/8": the short date without its year, for a narrow dock.</summary>
    private static string ShortDayMonth()
    {
        var pattern = Formats.DateTimeFormat.ShortDatePattern;
        foreach (var year in new[] { "yyyy", "yy", "y" })
            pattern = pattern.Replace(year, "");
        return pattern.Trim(' ', '/', '-', '.', ',');
    }

    protected override Action? Program => Through("ms-clock:") ?? (() => Open("ms-settings:dateandtime"));

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetDate", Settings.Date, on => { Settings.Date = on; Changed(); }));
        AddTimeOptions(menu);
        AddEventOptions(menu);
        menu.Items.Add(Entry(Loc.Get("WidgetDateSettings"), () => Open("ms-settings:dateandtime")));
    }
}

/// <summary>Picks other places' time zones for a clock.</summary>
internal sealed class TimeZonesDialog : Window
{
    private readonly List<(CheckBox Box, string Id)> _boxes = new();

    private TimeZonesDialog(IReadOnlyCollection<string> chosen)
    {
        Title = Loc.Get("WidgetOtherZones");
        Width = 460;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        SourceInitialized += (_, _) => Theme.TitleBar(this);

        var root = new DockPanel { Margin = new Thickness(14) };
        var hint = new TextBlock { Text = Loc.Get("WidgetTimeZonesHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = Loc.Get("HumaOK"), MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = Loc.Get("HumaCancel"), MinWidth = 80, IsCancel = true });
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var list = new StackPanel();
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            var box = new CheckBox { Content = zone.DisplayName, IsChecked = chosen.Contains(zone.Id), Margin = new Thickness(0, 2, 0, 2) };
            _boxes.Add((box, zone.Id));
            list.Children.Add(box);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    /// <summary>The zones chosen, in the list's order; null if cancelled.</summary>
    public static List<string>? Choose(IReadOnlyCollection<string> chosen)
    {
        WidgetFlyout.Holding = true;
        try
        {
            var dialog = new TimeZonesDialog(chosen);
            return dialog.ShowDialog() == true ? dialog._boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Id).ToList() : null;
        }
        finally
        {
            WidgetFlyout.Holding = false;
        }
    }
}
