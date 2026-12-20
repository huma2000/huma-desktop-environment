using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>
/// What the clock and the calendar have in common: the month and other places' times in the flyout,
/// and the coming events of a calendar the user publishes (Google, Outlook, iCloud: an .ics address or
/// file). Without one nothing is read from anywhere. They differ in their faces, and in what's there
/// to begin with: the clock has no events until asked to, the calendar no time.
/// </summary>
internal abstract class DateWidget(WidgetSettings settings, WidgetLook look) : Widget(settings, look)
{
    private const int Days = 14, MostListed = 25;

    /// <summary>The address last used by any of them: offered to the next, so it's pasted once.</summary>
    private static string? _lastFeed;

    private List<CalendarEvent>? _events;
    private DateTime _comingAt;
    private bool _working;
    private string? _listed;
    private ContentControl? _list;

    /// <summary>The time's shown (and the options that go with it).</summary>
    protected abstract bool ShowsTime { get; }

    protected string? Feed => string.IsNullOrWhiteSpace(Settings.CalendarUrl) ? null : Settings.CalendarUrl;

    /// <summary>What's coming, the soonest first.</summary>
    protected List<CalendarOccurrence> Coming { get; private set; } = [];

    /// <summary>Why there's nothing coming (being read, not read, nothing there); null: there is.</summary>
    protected string? WhyNone { get; private set; }

    protected abstract void Face(DateTime now);

    protected sealed override void Update()
    {
        var now = DateTime.Now;
        if (Feed is { } feed)
        {
            _lastFeed = feed;
            var (events, failed) = CalendarFeed.Look(feed, Update);
            // Worked out again when the calendar's read, or once a minute (what's on now moves on).
            if (events is not null && !_working && (!ReferenceEquals(events, _events) || now - _comingAt > TimeSpan.FromMinutes(1) || now.Date != _comingAt.Date))
                WorkOut(events, now);
            WhyNone = _events is null ? Loc.Get(failed ? "WidgetCalendarFailed" : "WidgetCalendarLoading") : Coming.Count == 0 ? Loc.Get("WidgetCalendarNone") : null;
        }
        Face(now);
        if (_list is not { IsLoaded: true }) return;
        var listed = Listed(now);
        if (listed == _listed) return;
        _listed = listed;
        _list.Content = Events(now);
    }

    /// <summary>What the list of events shows, to tell when it changes.</summary>
    protected string Listed(DateTime now) => $"{now:yyyyMMdd}|{WhyNone}|{string.Join("|", Coming.Take(MostListed).Select(o => $"{o.Start.Ticks}{o.Start <= now}{o.Title}"))}";

    /// <summary>What's coming, worked out aside: a calendar can hold a great deal, and the desktop doesn't wait for it.</summary>
    private async void WorkOut(List<CalendarEvent> events, DateTime now)
    {
        _working = true;
        try
        {
            Coming = await Task.Run(() => CalendarFeed.Between(events, now, now.Date.AddDays(Days)));
        }
        catch (Exception ex)
        {
            Coming = new();
            Log.Error("What's coming in the calendar couldn't be worked out", ex);
        }
        _events = events;
        _comingAt = now;
        _working = false;
        try { Update(); }
        catch (Exception ex) { Log.Error("A calendar widget failed updating", ex); }
    }

    /// <summary>"14:00", "Tomorrow 9:30", "Fri 10:00", "All day": when it starts, said shortly.</summary>
    private static string When(CalendarOccurrence o, DateTime now, bool withDay)
    {
        var time = o.AllDay ? Loc.Get("WidgetCalendarAllDay") : o.Start <= now ? Loc.Get("WidgetCalendarNow") : o.Start.ToString("t", Formats);
        if (!withDay || o.Start.Date <= now.Date) return time;
        var day = o.Start.Date == now.Date.AddDays(1) ? Loc.Get("WidgetCalendarTomorrow") : o.Start.ToString("ddd", Formats);
        return day + " " + time;
    }

    protected static string Describe(CalendarOccurrence o, DateTime now) => When(o, now, withDay: true) + "  " + o.Title;

    protected static string Time(DateTime at, bool seconds) =>
        at.ToString(seconds ? Formats.DateTimeFormat.LongTimePattern : Formats.DateTimeFormat.ShortTimePattern, Formats);

    protected string Tip(DateTime now)
    {
        var lines = new List<string> { now.ToString(Formats.DateTimeFormat.LongDatePattern, Formats) };
        foreach (var (name, at) in Zones(now)) lines.Add($"{name}: {Time(at, false)}{Day(now, at)}");
        if (Coming.Count > 0) lines.Add(Describe(Coming[0], now));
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

    /// <summary>The entries of a widget that shows the time.</summary>
    protected void AddTimeOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetSeconds", Settings.Seconds, on => { Settings.Seconds = on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetTimeZones"), () =>
        {
            if (TimeZonesDialog.Choose(Settings.TimeZones ?? new List<string>()) is not { } chosen) return;
            Settings.TimeZones = chosen.Count == 0 ? null : chosen;
            Changed();
        }));
    }

    protected void AddEventOptions(ItemsControl menu)
    {
        menu.Items.Add(Entry(Loc.Get("WidgetCalendarSubscribe"), Subscribe));
        if (Feed is not null)
            menu.Items.Add(Entry(Loc.Get("WidgetCalendarForget"), () =>
            {
                Settings.CalendarUrl = null;
                Changed();
            }));
    }

    private void Subscribe()
    {
        var message = Loc.Get("WidgetCalendarAsk");
        var text = Settings.CalendarUrl ?? _lastFeed ?? "";
        while (true)
        {
            if (InputDialog.Prompt(KindName(Settings.Kind), message, text) is not { } given) return;
            text = given.Trim().Trim('"');
            if (text.Length == 0) return;
            if (CalendarFeed.Readable(text))
            {
                if (!CalendarFeed.Plain(text) || ConfirmDialog.Ask(KindName(Settings.Kind), Loc.Get("WidgetCalendarPlain"))) break;
                message = Loc.Get("WidgetCalendarAsk");
                continue;
            }
            message = Loc.Get("WidgetCalendarBad") + "\n\n" + Loc.Get("WidgetCalendarAsk");
        }
        Settings.CalendarUrl = text;
        Changed();
    }

    // ------------------------------------------------------------ the flyout

    /// <summary>Said in the flyout when there's no calendar; the clock says nothing.</summary>
    protected virtual bool OffersEvents => false;

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = Feed is not null || OffersEvents ? 320 : double.NaN, MinWidth = 260 };
        var time = ShowsTime ? Big() : null;
        var date = Line();
        if (time is not null) panel.Children.Add(time);
        panel.Children.Add(date);
        var month = new MonthView();
        panel.Children.Add(month);
        var zones = new StackPanel();
        panel.Children.Add(zones);
        if (Feed is not null)
        {
            _listed = Listed(DateTime.Now);
            panel.Children.Add(_list = new ContentControl { Content = Events(DateTime.Now), Focusable = false });
        }
        else if (OffersEvents)
        {
            var none = Line(Loc.Get("WidgetCalendarNoFeed"), 0.8);
            none.TextWrapping = TextWrapping.Wrap;
            none.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(none);
            panel.Children.Add(Link(Loc.Get("WidgetCalendarSubscribe"), Subscribe));
        }
        if (ShowsTime) panel.Children.Add(Link(Loc.Get("WidgetDateSettings"), () => Launch.Open("ms-settings:dateandtime")));
        WidgetTicker.Follow(panel, () =>
        {
            var now = DateTime.Now;
            if (time is not null) time.Text = Time(now, true);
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
                row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220, HorizontalAlignment = HorizontalAlignment.Left });
                zones.Children.Add(row);
            }
        });
        return panel;
    }

    private FrameworkElement Events(DateTime now)
    {
        if (WhyNone is { } why)
        {
            var wait = Line(why, 0.8);
            wait.TextWrapping = TextWrapping.Wrap;
            wait.Margin = new Thickness(0, 12, 0, 0);
            return wait;
        }
        var list = new StackPanel();
        DateTime? day = null;
        foreach (var o in Coming.Take(MostListed))
        {
            var date = o.Start.Date < now.Date ? now.Date : o.Start.Date;
            if (date != day)
            {
                day = date;
                var name = date == now.Date ? Loc.Get("WidgetCalendarToday")
                    : date == now.Date.AddDays(1) ? Loc.Get("WidgetCalendarTomorrow")
                    : Formats.TextInfo.ToTitleCase(date.ToString("dddd d MMMM", Formats));
                var heading = Heading(name);
                list.Children.Add(heading);
            }
            var time = new TextBlock
            {
                Text = o.AllDay ? Loc.Get("WidgetCalendarAllDay") : o.Start.ToString("t", Formats) + (o.End > o.Start ? "–" + o.End.ToString("t", Formats) : ""),
                Width = 96, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 2),
            };
            var what = new StackPanel { Children = { new TextBlock { Text = o.Title, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) } } };
            if (o.Location is { } where) what.Children.Add(new TextBlock { Text = where, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = Theme.FontSize - 1 });
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            // On now: marked (the room for the mark kept on every row, so the times line up).
            row.Children.Add(Rounded(new Border { Width = 3, Margin = new Thickness(0, 2, 6, 2), Background = o.Start <= now && o.End > now ? Accent : Brushes.Transparent }));
            row.Children.Add(time);
            row.Children.Add(what);
            list.Children.Add(row);
        }
        return new ScrollViewer { Content = list, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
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
