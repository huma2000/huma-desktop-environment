using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>
/// Today's date, and what's coming in a calendar the user publishes (Google, Outlook, iCloud: an .ics
/// address or file). Without one it's the date alone, and nothing is read from anywhere.
/// </summary>
internal sealed class CalendarWidget : Widget
{
    private const int Days = 14, MostListed = 25, OnTheFace = 3;

    private readonly TextBlock _month, _day;
    private readonly StackPanel? _next;
    private List<CalendarEvent>? _events;
    private List<CalendarOccurrence> _coming = new();
    private DateTime _comingAt;
    private bool _working;
    private string? _shown;
    private ContentControl? _body;

    public CalendarWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        var big = look.Size >= 64;
        _month = FaceText(bold: true);
        _month.FontSize = Math.Max(8, Math.Round(FaceFont * (big ? 0.45 : 0.5)));
        _month.Opacity = 0.8;
        _day = FaceText(bold: true);
        _day.FontSize = Math.Round(FaceFont * (big ? 1.1 : 0.95));
        _day.Margin = new Thickness(0, -2, 0, 0);
        var date = new StackPanel { Children = { _month, _day }, VerticalAlignment = VerticalAlignment.Center };
        if (big)
        {
            _next = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = look.Size * 2.6 };
            SetFace(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 4), Children = { date, _next } });
        }
        else SetFace(date);
    }

    private string? Feed => string.IsNullOrWhiteSpace(Settings.CalendarUrl) ? null : Settings.CalendarUrl;

    protected override void Update()
    {
        var now = DateTime.Now;
        var failed = false;
        if (Feed is { } feed)
        {
            (var events, failed) = CalendarFeed.Look(feed, Update);
            // Worked out again when the calendar's read, or once a minute (what's on now moves on).
            if (events is not null && !_working && (!ReferenceEquals(events, _events) || now - _comingAt > TimeSpan.FromMinutes(1) || now.Date != _comingAt.Date))
                WorkOut(events, now);
        }
        var look = $"{now:yyyyMMdd}|{failed}|{_events is null}|{string.Join("|", _coming.Take(MostListed).Select(o => o.Start.Ticks + o.Title))}";
        if (look == _shown) return;
        _shown = look;

        _month.Text = now.ToString("MMM", Formats).TrimEnd('.').ToUpper(Formats);
        _day.Text = now.Day.ToString(Formats);
        var today = Formats.TextInfo.ToTitleCase(now.ToString("D", Formats));
        ToolTip = _coming.Count > 0 ? today + "\n" + Describe(_coming[0], now) : today;
        if (_next is not null)
        {
            _next.Children.Clear();
            if (Feed is null) _next.Children.Add(Small(now.ToString("dddd", Formats), 0.8));
            else if (_events is null) _next.Children.Add(Small(Loc.Get(failed ? "WidgetCalendarFailed" : "WidgetCalendarLoading"), 0.7));
            else if (_coming.Count == 0) _next.Children.Add(Small(Loc.Get("WidgetCalendarNone"), 0.7));
            foreach (var o in _coming.Take(OnTheFace))
            {
                var line = Small(When(o, now, withDay: true) + "  " + o.Title, 1);
                _next.Children.Add(line);
            }
        }
        if (_body is { IsLoaded: true }) _body.Content = Body();
    }

    /// <summary>What's coming, worked out aside: a calendar can hold a great deal, and the desktop doesn't wait for it.</summary>
    private async void WorkOut(List<CalendarEvent> events, DateTime now)
    {
        _working = true;
        try
        {
            _coming = await Task.Run(() => CalendarFeed.Between(events, now, now.Date.AddDays(Days)));
        }
        catch (Exception ex)
        {
            _coming = new();
            Log.Error("What's coming in the calendar couldn't be worked out", ex);
        }
        _events = events;
        _comingAt = now;
        _working = false;
        try { Update(); }
        catch (Exception ex) { Log.Error("A calendar widget failed updating", ex); }
    }

    private TextBlock Small(string text, double opacity)
    {
        var line = FaceText();
        line.Text = text;
        line.FontSize = Math.Max(9, Math.Round(FaceFont * 0.5));
        line.Opacity = opacity;
        line.HorizontalAlignment = HorizontalAlignment.Left;
        line.TextAlignment = TextAlignment.Left;
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        line.Margin = new Thickness(0, 1, 0, 1);
        return line;
    }

    /// <summary>"14:00", "Tomorrow 9:30", "Fri 10:00", "All day": when it starts, said shortly.</summary>
    private static string When(CalendarOccurrence o, DateTime now, bool withDay)
    {
        var time = o.AllDay ? Loc.Get("WidgetCalendarAllDay") : o.Start <= now ? Loc.Get("WidgetCalendarNow") : o.Start.ToString("t", Formats);
        if (!withDay || o.Start.Date <= now.Date) return time;
        var day = o.Start.Date == now.Date.AddDays(1) ? Loc.Get("WidgetCalendarTomorrow") : o.Start.ToString("ddd", Formats);
        return day + " " + time;
    }

    private static string Describe(CalendarOccurrence o, DateTime now) => When(o, now, withDay: true) + "  " + o.Title;

    public override void AddOptions(ItemsControl menu)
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
        var text = Settings.CalendarUrl ?? "";
        while (true)
        {
            if (InputDialog.Prompt(KindName(WidgetKind.Calendar), message, text) is not { } given) return;
            text = given.Trim().Trim('"');
            if (text.Length == 0) return;
            if (CalendarFeed.Readable(text))
            {
                if (!CalendarFeed.Plain(text) || ConfirmDialog.Ask(KindName(WidgetKind.Calendar), Loc.Get("WidgetCalendarPlain"))) break;
                message = Loc.Get("WidgetCalendarAsk");
                continue;
            }
            message = Loc.Get("WidgetCalendarBad") + "\n\n" + Loc.Get("WidgetCalendarAsk");
        }
        Settings.CalendarUrl = text;
        Changed();
    }

    protected override FrameworkElement Details()
    {
        _body = new ContentControl { Content = Body(), Width = 320 };
        return _body;
    }

    private FrameworkElement Body()
    {
        var now = DateTime.Now;
        var panel = new StackPanel();
        panel.Children.Add(Line(Formats.TextInfo.ToTitleCase(now.ToString("D", Formats)), 0.7));
        if (Feed is null)
        {
            var none = Line(Loc.Get("WidgetCalendarNoFeed"), 0.8);
            none.TextWrapping = TextWrapping.Wrap;
            none.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(none);
            panel.Children.Add(Link(Loc.Get("WidgetCalendarSubscribe"), Subscribe));
            return panel;
        }
        var (_, failed) = CalendarFeed.Look(Feed, Update);
        if (_events is null || _coming.Count == 0)
        {
            var wait = Line(Loc.Get(_events is null ? (failed ? "WidgetCalendarFailed" : "WidgetCalendarLoading") : "WidgetCalendarNone"), 0.8);
            wait.TextWrapping = TextWrapping.Wrap;
            wait.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(wait);
            return panel;
        }
        var list = new StackPanel();
        DateTime? day = null;
        foreach (var o in _coming.Take(MostListed))
        {
            var date = o.Start.Date < now.Date ? now.Date : o.Start.Date;
            if (date != day)
            {
                day = date;
                var name = date == now.Date ? Loc.Get("WidgetCalendarToday")
                    : date == now.Date.AddDays(1) ? Loc.Get("WidgetCalendarTomorrow")
                    : Formats.TextInfo.ToTitleCase(date.ToString("dddd d MMMM", Formats));
                var heading = Heading(name);
                if (list.Children.Count == 0) heading.Margin = new Thickness(0, 6, 0, 4);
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
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return panel;
    }
}
