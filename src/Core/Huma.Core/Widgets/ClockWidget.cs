using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>The time and date, as on the taskbar; the month and other places' times when clicked.</summary>
internal sealed class ClockWidget : Widget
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

    protected override void Update()
    {
        var now = DateTime.Now;
        _time.Text = Time(now, Settings.Seconds);
        _date.Text = now.ToString(Look.Horizontal ? Formats.DateTimeFormat.ShortDatePattern : ShortDayMonth(), Formats);
        ToolTip = Tip(now);
    }

    private static string Time(DateTime at, bool seconds) =>
        at.ToString(seconds ? Formats.DateTimeFormat.LongTimePattern : Formats.DateTimeFormat.ShortTimePattern, Formats);

    /// <summary>"8/12" or "12/8": the short date without its year, for a narrow dock.</summary>
    private static string ShortDayMonth()
    {
        var pattern = Formats.DateTimeFormat.ShortDatePattern;
        foreach (var year in new[] { "yyyy", "yy", "y" })
            pattern = pattern.Replace(year, "");
        return pattern.Trim(' ', '/', '-', '.', ',');
    }

    private string Tip(DateTime now)
    {
        var lines = new List<string> { now.ToString(Formats.DateTimeFormat.LongDatePattern, Formats) };
        foreach (var (name, at) in Zones(now)) lines.Add($"{name}: {Time(at, false)}{Day(now, at)}");
        return string.Join("\n", lines);
    }

    /// <summary>The other time zones chosen, and the time there.</summary>
    private IEnumerable<(string Name, DateTime At)> Zones(DateTime now)
    {
        foreach (var id in Settings.TimeZones ?? new List<string>())
        {
            TimeZoneInfo zone;
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception)
            {
                continue; // not on this computer
            }
            yield return (ZoneName(zone), TimeZoneInfo.ConvertTime(now, zone));
        }
    }

    /// <summary>"Tokyo Standard Time" → its display name without the offset: "Osaka, Sapporo, Tokyo".</summary>
    internal static string ZoneName(TimeZoneInfo zone)
    {
        var name = zone.DisplayName;
        var close = name.IndexOf(") ", StringComparison.Ordinal);
        return name.StartsWith("(UTC", StringComparison.Ordinal) && close > 0 ? name[(close + 2)..] : name;
    }

    /// <summary>" (tomorrow)" when another place is already a day ahead.</summary>
    private static string Day(DateTime here, DateTime there) => (there.Date - here.Date).Days switch
    {
        > 0 => " (" + Loc.Get("WidgetTomorrow") + ")",
        < 0 => " (" + Loc.Get("WidgetYesterday") + ")",
        _ => "",
    };

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetSeconds", Settings.Seconds, on => { Settings.Seconds = on; Changed(); }));
        menu.Items.Add(Check("WidgetDate", Settings.Date, on => { Settings.Date = on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetTimeZones"), () =>
        {
            if (TimeZonesDialog.Choose(Settings.TimeZones ?? new List<string>()) is not { } chosen) return;
            Settings.TimeZones = chosen.Count == 0 ? null : chosen;
            Changed();
        }));
        menu.Items.Add(Entry(Loc.Get("WidgetDateSettings"), () => Open("ms-settings:dateandtime")));
    }

    // ------------------------------------------------------------ the flyout

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { MinWidth = 260 };
        var time = Big();
        var date = Line();
        panel.Children.Add(time);
        panel.Children.Add(date);
        var month = new MonthView();
        panel.Children.Add(month);
        var zones = new StackPanel();
        panel.Children.Add(zones);
        panel.Children.Add(Link(Loc.Get("WidgetDateSettings"), () => Launch.Open("ms-settings:dateandtime")));
        WidgetTicker.Follow(panel, () =>
        {
            var now = DateTime.Now;
            time.Text = Time(now, true);
            date.Text = now.ToString(Formats.DateTimeFormat.LongDatePattern, Formats);
            month.Today(now.Date);
            zones.Children.Clear();
            var any = false;
            foreach (var (name, at) in Zones(now))
            {
                if (!any) zones.Children.Add(Heading(Loc.Get("WidgetOtherZones")));
                any = true;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                var when = new TextBlock { Text = Time(at, false) + Day(now, at), Margin = new Thickness(12, 0, 0, 0), FontWeight = FontWeights.SemiBold };
                DockPanel.SetDock(when, Dock.Right);
                row.Children.Add(when);
                row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 });
                zones.Children.Add(row);
            }
        });
        return panel;
    }

    /// <summary>A month: its name with arrows to the months around it, the week's days, today ringed.</summary>
    private sealed class MonthView : StackPanel
    {
        private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly UniformGrid _days = new() { Columns = 7 };
        private DateTime _shown, _today;

        public MonthView()
        {
            Margin = new Thickness(0, 12, 0, 0);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var next = Arrow("\uE70D", +1);
            var back = Arrow("\uE70E", -1);
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(back, Dock.Right);
            header.Children.Add(next);
            header.Children.Add(back);
            header.Children.Add(_title);
            _title.Cursor = Cursors.Hand;
            _title.ToolTip = Loc.Get("WidgetToday");
            _title.MouseLeftButtonUp += (_, _) => Show(_today); // back to this month
            Children.Add(header);
            Children.Add(_days);
        }

        private FrameworkElement Arrow(string glyph, int months)
        {
            var arrow = new Border
            {
                Width = 28, Height = 24, Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Rounded(arrow);
            arrow.MouseEnter += (_, _) => arrow.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
            arrow.MouseLeave += (_, _) => arrow.Background = Brushes.Transparent;
            arrow.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Show(_shown.AddMonths(months));
            };
            return arrow;
        }

        /// <summary>Today changed (or it's the first time): this month shown, unless the user went to another.</summary>
        public void Today(DateTime today)
        {
            if (today == _today) return;
            var follow = _shown == default || (_shown.Year == _today.Year && _shown.Month == _today.Month);
            _today = today;
            Show(follow ? today : _shown);
        }

        private void Show(DateTime month)
        {
            _shown = new DateTime(month.Year, month.Month, 1);
            _title.Text = _shown.ToString(Formats.DateTimeFormat.YearMonthPattern, Formats);
            _days.Children.Clear();
            var first = Formats.DateTimeFormat.FirstDayOfWeek;
            foreach (var cell in MonthCells(_shown, first))
            {
                if (cell.Header is { } dayName)
                {
                    var header = new TextBlock { Text = dayName, FontSize = Theme.Scaled(11), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
                    header.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
                    _days.Children.Add(header);
                    continue;
                }
                var date = cell.Date!.Value;
                var isToday = date == _today;
                var text = new TextBlock
                {
                    Text = date.Day.ToString(Formats), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Opacity = date.Month == _shown.Month ? 1 : 0.4,
                };
                // Cells as HUMA's menu items: rounded a little; today in the accent colour.
                var day = Rounded(new Border { Width = 32, Height = 28, Margin = new Thickness(1), Child = text, Background = Brushes.Transparent });
                if (isToday)
                {
                    day.SetResourceReference(Border.BackgroundProperty, "Huma.Accent");
                    text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.AccentText");
                    text.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    day.MouseEnter += (_, _) => day.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
                    day.MouseLeave += (_, _) => day.Background = Brushes.Transparent;
                }
                _days.Children.Add(day);
            }
        }
    }

    /// <summary>A month's grid: the week's day names, then six weeks of days from the one starting the first week.</summary>
    internal static IEnumerable<(string? Header, DateTime? Date)> MonthCells(DateTime month, DayOfWeek firstDay)
    {
        var names = Formats.DateTimeFormat.ShortestDayNames;
        for (var i = 0; i < 7; i++) yield return (names[((int)firstDay + i) % 7], null);
        var start = new DateTime(month.Year, month.Month, 1);
        start = start.AddDays(-(((int)start.DayOfWeek - (int)firstDay + 7) % 7));
        for (var i = 0; i < 42; i++) yield return (null, start.AddDays(i));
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
