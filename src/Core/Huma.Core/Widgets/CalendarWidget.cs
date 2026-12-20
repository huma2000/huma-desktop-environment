using System.Windows;
using System.Windows.Controls;

namespace Huma.Core.Widgets;

/// <summary>
/// Today's date, and what's coming in a calendar the user publishes (<see cref="DateWidget"/>); with
/// the time too if asked, so it's a clock as well.
/// </summary>
internal sealed class CalendarWidget : DateWidget
{
    private const int OnTheFace = 3;

    private readonly TextBlock _month, _day;
    private readonly TextBlock? _time;
    private readonly StackPanel? _next;
    private string? _shown;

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
        if (settings.Time) _time = FaceText(bold: big);
        if (big)
        {
            _next = new StackPanel();
            var beside = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = look.Size * 2.6 };
            if (_time is not null)
            {
                _time.HorizontalAlignment = HorizontalAlignment.Left;
                beside.Children.Add(_time);
            }
            beside.Children.Add(_next);
            SetFace(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 4), Children = { date, beside } });
        }
        else if (_time is not null)
        {
            _time.VerticalAlignment = VerticalAlignment.Center;
            _time.Margin = look.Horizontal ? new Thickness(7, 0, 0, 0) : new Thickness(0);
            SetFace(new StackPanel { Orientation = look.Horizontal ? Orientation.Horizontal : Orientation.Vertical, Margin = new Thickness(4, 0, 4, 0), Children = { date, _time } });
        }
        else SetFace(date);
    }

    protected override bool ShowsTime => Settings.Time;
    protected override bool OffersEvents => true;

    protected override void Face(DateTime now)
    {
        if (_time is not null) _time.Text = Time(now, Settings.Seconds);
        ToolTip = Tip(now);
        var look = Listed(now);
        if (look == _shown) return;
        _shown = look;

        _month.Text = now.ToString("MMM", Formats).TrimEnd('.').ToUpper(Formats);
        _day.Text = now.Day.ToString(Formats);
        if (_next is null) return;
        _next.Children.Clear();
        if (Feed is null) _next.Children.Add(Small(now.ToString("dddd", Formats), 0.8));
        else if (WhyNone is { } why) _next.Children.Add(Small(why, 0.7));
        else
            foreach (var o in Coming.Take(OnTheFace)) _next.Children.Add(Small(Describe(o, now), 1));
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

    protected override Action? Program => Through("outlookcal:");

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetTime", Settings.Time, on => { Settings.Time = on; Changed(); }));
        if (Settings.Time) AddTimeOptions(menu);
        AddEventOptions(menu);
    }
}
