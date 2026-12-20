using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Huma.Core.Widgets;

/// <summary>
/// The timer's and the stopwatch's arithmetic, on the widget's settings (so a running one survives
/// HUMA restarting): what's left, what's passed, and starting, pausing and resetting them.
/// </summary>
internal static class TimerState
{
    public const int DefaultSeconds = 5 * 60;

    public static TimeSpan Length(WidgetSettings s) => TimeSpan.FromSeconds(s.TimerSeconds is > 0 ? s.TimerSeconds.Value : DefaultSeconds);

    /// <summary>What's left of the countdown (zero once it's up; its whole length when not started).</summary>
    public static TimeSpan Left(WidgetSettings s, DateTime nowUtc)
    {
        if (s.TimerEnds is { } ends) return ends > nowUtc ? ends - nowUtc : TimeSpan.Zero;
        return s.TimerLeft is { } left ? TimeSpan.FromSeconds(left) : Length(s);
    }

    public static bool Running(WidgetSettings s) => s.TimerEnds is not null;

    public static bool Up(WidgetSettings s, DateTime nowUtc) => s.TimerEnds is { } ends && ends <= nowUtc;

    public static void Start(WidgetSettings s, DateTime nowUtc)
    {
        var left = s.TimerLeft is { } paused && paused > 0 ? TimeSpan.FromSeconds(paused) : Length(s);
        s.TimerEnds = nowUtc + left;
        s.TimerLeft = null;
    }

    /// <summary>Starts a countdown of <paramref name="seconds"/> (and makes it the length from now on).</summary>
    public static void StartNew(WidgetSettings s, int seconds, DateTime nowUtc)
    {
        s.TimerSeconds = seconds;
        s.TimerLeft = null;
        Start(s, nowUtc);
    }

    public static void Pause(WidgetSettings s, DateTime nowUtc)
    {
        if (s.TimerEnds is null) return;
        var left = Left(s, nowUtc);
        s.TimerEnds = null;
        s.TimerLeft = left > TimeSpan.Zero ? left.TotalSeconds : null;
    }

    public static void Reset(WidgetSettings s)
    {
        s.TimerEnds = null;
        s.TimerLeft = null;
    }

    /// <summary>The stopwatch's time.</summary>
    public static TimeSpan Elapsed(WidgetSettings s, DateTime nowUtc) =>
        TimeSpan.FromSeconds(s.StopwatchBefore ?? 0) + (s.StopwatchSince is { } since && nowUtc > since ? nowUtc - since : TimeSpan.Zero);

    public static bool Timing(WidgetSettings s) => s.StopwatchSince is not null;

    public static void StartStopwatch(WidgetSettings s, DateTime nowUtc) => s.StopwatchSince ??= nowUtc;

    public static void PauseStopwatch(WidgetSettings s, DateTime nowUtc)
    {
        if (s.StopwatchSince is null) return;
        s.StopwatchBefore = Elapsed(s, nowUtc).TotalSeconds;
        s.StopwatchSince = null;
    }

    public static void ResetStopwatch(WidgetSettings s)
    {
        s.StopwatchSince = null;
        s.StopwatchBefore = null;
    }

    /// <summary>"4:59", "1:02:03": minutes and seconds, hours when there are some.</summary>
    public static string Format(TimeSpan time)
    {
        var seconds = (long)Math.Ceiling(Math.Max(0, time.TotalSeconds) - 0.0001);
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>The stopwatch with tenths: "1:05.3".</summary>
    public static string FormatPrecise(TimeSpan time)
    {
        var t = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        var whole = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        return whole + System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + t.Milliseconds / 100;
    }
}

/// <summary>
/// A countdown timer and a stopwatch. The face shows whichever runs (the timer first); when the
/// timer is up it rings and the face lights up until it's clicked. Both keep running while HUMA is
/// closed: they're kept as the times they started.
/// </summary>
internal sealed class TimerWidget : Widget
{
    private static readonly int[] Presets = { 1, 3, 5, 10, 15, 25, 30, 45, 60 };

    private readonly TextBlock _glyph, _time;
    private readonly DispatcherTimer _ring = new();
    private bool _rang, _lit;

    public TimerWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _glyph = FaceGlyph("", look.Size >= 64 ? 0.3 : 0.45);
        _time = FaceText(bold: true);
        if (look.Size >= 64) _time.FontSize = Math.Round(FaceFont * 1.3);
        var face = new StackPanel { Orientation = look.Horizontal && look.Size < 64 ? Orientation.Horizontal : Orientation.Vertical, Margin = new Thickness(4, 0, 4, 0) };
        _time.Margin = look.Horizontal && look.Size < 64 ? new Thickness(4, 0, 0, 0) : new Thickness(0);
        _time.VerticalAlignment = VerticalAlignment.Center;
        face.Children.Add(_glyph);
        face.Children.Add(_time);
        SetFace(face);
        _ring.Tick += (_, _) => Update();
        Unloaded += (_, _) => _ring.Stop();
        Loaded += (_, _) => WaitForTheEnd();
        _rang = TimerState.Up(settings, DateTime.UtcNow); // it was up before it was shown: lit, not rung again
        PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (!TimerState.Up(Settings, DateTime.UtcNow)) return;
            TimerState.Reset(Settings); // seen: put out
            Keep();
            Update();
        };
    }

    /// <summary>A timer of its own for the end, so the ring is on time (the widgets' tick can be held back).</summary>
    private void WaitForTheEnd()
    {
        _ring.Stop();
        if (Settings.TimerEnds is not { } ends) return;
        var wait = ends - DateTime.UtcNow;
        if (wait <= TimeSpan.Zero) return;
        _ring.Interval = wait + TimeSpan.FromMilliseconds(50);
        _ring.Start();
    }

    protected override void Update()
    {
        var now = DateTime.UtcNow;
        var up = TimerState.Up(Settings, now);
        if (up && !_rang)
        {
            _rang = true;
            Ring();
        }
        if (!up) _rang = false;
        _ring.Stop();
        WaitForTheEnd();

        string? shown = null;
        if (TimerState.Running(Settings) || Settings.TimerLeft is not null) shown = TimerState.Format(TimerState.Left(Settings, now));
        else if (TimerState.Timing(Settings) || Settings.StopwatchBefore is not null) shown = TimerState.Format(TimerState.Elapsed(Settings, now));
        _time.Text = shown ?? "";
        _time.Visibility = shown is null ? Visibility.Collapsed : Visibility.Visible;
        _glyph.Text = TimerState.Running(Settings) || Settings.TimerLeft is not null ? "" : "";
        if (up) SetResourceReference(BackgroundProperty, "Huma.Accent");
        else if (_lit) Background = Brushes.Transparent; // put out (the host paints it again under the pointer)
        _lit = up;
        _time.Foreground = _glyph.Foreground = up ? (TryFindResource("Huma.AccentText") as Brush ?? Look.Text) : Look.Text;
        ToolTip = up ? Loc.Get("WidgetTimerUp")
            : TimerState.Running(Settings) ? Loc.Format("WidgetTimerLeft", TimerState.Format(TimerState.Left(Settings, now)))
            : Loc.Get("WidgetTimer");
    }

    private static void Ring()
    {
        // Three chimes, a moment apart.
        var count = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) =>
        {
            System.Media.SystemSounds.Asterisk.Play();
            if (++count >= 3) timer.Stop();
        };
        System.Media.SystemSounds.Asterisk.Play();
        count++;
        timer.Start();
    }

    protected override Action? Program => Through("ms-clock:");

    public override void AddOptions(ItemsControl menu)
    {
        var start = new MenuItem { Header = Loc.Get("WidgetTimerStart") };
        foreach (var minutes in Presets)
        {
            var m = minutes;
            start.Items.Add(Entry(Loc.Format("WidgetMinutes", m), () => Act(() => TimerState.StartNew(Settings, m * 60, DateTime.UtcNow))));
        }
        menu.Items.Add(start);
        if (TimerState.Running(Settings) || Settings.TimerLeft is not null)
            menu.Items.Add(Entry(Loc.Get("WidgetTimerReset"), () => Act(() => TimerState.Reset(Settings))));
    }

    private void Act(Action change)
    {
        change();
        Keep();
        Update();
    }

    // ------------------------------------------------------------ the flyout

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = 300 };
        Action refresh = () => { }; // the flyout shown again: set once it's built

        panel.Children.Add(Line(Loc.Get("WidgetTimer"), 0.7));
        var left = Big();
        panel.Children.Add(left);
        var presets = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var minutes in Presets)
        {
            var m = minutes;
            presets.Children.Add(Small(Loc.Format("WidgetMinutesShort", m), () => TimerState.StartNew(Settings, m * 60, DateTime.UtcNow)));
        }
        panel.Children.Add(presets);
        var timerButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var startPause = Small("", () =>
        {
            if (TimerState.Running(Settings)) TimerState.Pause(Settings, DateTime.UtcNow);
            else TimerState.Start(Settings, DateTime.UtcNow);
        });
        timerButtons.Children.Add(startPause);
        timerButtons.Children.Add(Small(Loc.Get("WidgetTimerReset"), () => TimerState.Reset(Settings)));
        panel.Children.Add(timerButtons);

        panel.Children.Add(Heading(Loc.Get("WidgetStopwatch")));
        var elapsed = Big();
        panel.Children.Add(elapsed);
        var watchButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var startStop = Small("", () =>
        {
            if (TimerState.Timing(Settings)) TimerState.PauseStopwatch(Settings, DateTime.UtcNow);
            else TimerState.StartStopwatch(Settings, DateTime.UtcNow);
        });
        watchButtons.Children.Add(startStop);
        watchButtons.Children.Add(Small(Loc.Get("WidgetTimerReset"), () => TimerState.ResetStopwatch(Settings)));
        panel.Children.Add(watchButtons);

        void Show()
        {
            var now = DateTime.UtcNow;
            left.Text = TimerState.Up(Settings, now) ? Loc.Get("WidgetTimerUp") : TimerState.Format(TimerState.Left(Settings, now));
            ((TextBlock)startPause.Content).Text = Loc.Get(TimerState.Running(Settings) ? "WidgetPause" : "WidgetTimerStartShort");
            elapsed.Text = TimerState.FormatPrecise(TimerState.Elapsed(Settings, now));
            ((TextBlock)startStop.Content).Text = Loc.Get(TimerState.Timing(Settings) ? "WidgetPause" : "WidgetTimerStartShort");
        }
        refresh = Show;
        // Tenths for the stopwatch: its own quick tick while the flyout is open.
        var quick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        quick.Tick += (_, _) => Show();
        panel.Loaded += (_, _) => { Show(); quick.Start(); };
        panel.Unloaded += (_, _) => quick.Stop();
        return panel;

        Button Small(string text, Action click)
        {
            var button = new Button { Content = new TextBlock { Text = text }, Margin = new Thickness(0, 0, 6, 6), MinWidth = 52 };
            button.Click += (_, _) =>
            {
                click();
                Keep();
                Update();
                refresh();
            };
            return button;
        }
    }
}
