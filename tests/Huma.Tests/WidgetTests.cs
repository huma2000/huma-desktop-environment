using Huma.Core.Native;
using Huma.Core.Widgets;

namespace Huma.Tests;

/// <summary>v0.24: the system widgets' sums, the calendar's grid and where flyouts open.</summary>
public class WidgetTests
{
    [Fact]
    public void Processor_use_is_the_busy_share_of_the_time_between_two_readings()
    {
        // Kernel time includes idle time: 1000 ticks passed (600 kernel + 400 user), 250 of them idle.
        Assert.Equal(0.75, SystemReadings.CpuUse(new CpuTimes(1000, 2000, 3000), new CpuTimes(1250, 2600, 3400)), 3);
        Assert.Equal(0, SystemReadings.CpuUse(new CpuTimes(1, 2, 3), new CpuTimes(1, 2, 3))); // no time: nothing
    }

    [Fact]
    public void Network_rates_come_from_two_counter_readings_and_a_reset_gives_nothing()
    {
        Assert.Equal(500, SystemReadings.Rate(1000, 2000, 2));
        Assert.Equal(0, SystemReadings.Rate(5000, 100, 1)); // the counter started again
        Assert.Equal(0, SystemReadings.Rate(0, 100, 0));
    }

    [Fact]
    public void Sizes_and_speeds_read_as_Explorer_writes_them()
    {
        Loc.SetLanguage("en");
        Assert.Equal("512 B", SystemReadings.Size(512));
        Assert.Equal("1.5 KB", SystemReadings.Size(1536));
        Assert.Equal("16 GB", SystemReadings.Size(16L * 1024 * 1024 * 1024));
        Assert.Equal("2.0 MB/s", SystemReadings.Speed(2 * 1024 * 1024));
        Assert.Equal("1 Gbps", SystemReadings.LinkSpeed(1_000_000_000));
        Assert.Equal("866.7 Mbps", SystemReadings.LinkSpeed(866_700_000));
        Assert.Equal("", SystemReadings.LinkSpeed(-1));
    }

    [Fact]
    public void A_month_is_the_week_s_days_then_six_weeks_from_the_first_week_s_start()
    {
        var cells = ClockWidget.MonthCells(new DateTime(2026, 12, 1), DayOfWeek.Monday).ToList();
        Assert.Equal(7 + 42, cells.Count);
        Assert.All(cells.Take(7), c => Assert.NotNull(c.Header));
        // 1 December 2026 is a Tuesday: the grid starts on Monday 30 November.
        Assert.Equal(new DateTime(2026, 11, 30), cells[7].Date);
        Assert.Equal(new DateTime(2026, 12, 1), cells[8].Date);
        var sunday = ClockWidget.MonthCells(new DateTime(2026, 11, 1), DayOfWeek.Sunday).ElementAt(7);
        Assert.Equal(new DateTime(2026, 11, 1), sunday.Date); // a Sunday: the month starts the grid
    }

    [Fact]
    public void Flyouts_open_away_from_the_nearest_edge_and_stay_on_the_screen()
    {
        var work = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
        // On a dock at the bottom: above the widget, centred on it.
        var bottom = new NativeMethods.RECT { Left = 900, Top = 990, Right = 960, Bottom = 1030 };
        Assert.Equal((830, 682), WidgetFlyout.FlyoutPlace(bottom, work, 200, 300, 8));
        // On a dock at the left: to its right.
        var left = new NativeMethods.RECT { Left = 4, Top = 500, Right = 44, Bottom = 540 };
        Assert.Equal((52, 370), WidgetFlyout.FlyoutPlace(left, work, 200, 300, 8, horizontal: false));
        // At the end of a dock at the bottom: still above it, kept inside the work area.
        var corner = new NativeMethods.RECT { Left = 1880, Top = 990, Right = 1918, Bottom = 1030 };
        Assert.Equal((1712, 682), WidgetFlyout.FlyoutPlace(corner, work, 200, 300, 8));
        // The work area stops well above the dock (a hidden taskbar's space kept clear as well): still right above it.
        var narrow = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 950 };
        Assert.Equal((1712, 682), WidgetFlyout.FlyoutPlace(corner, narrow, 200, 300, 8));
        // On a dock at the top: below it.
        var top = new NativeMethods.RECT { Left = 900, Top = 4, Right = 960, Bottom = 44 };
        Assert.Equal((830, 52), WidgetFlyout.FlyoutPlace(top, work, 200, 300, 8));
    }

    [Fact]
    public void Battery_and_speaker_glyphs_follow_the_taskbar_s()
    {
        Assert.Equal("\uE850", BatteryWidget.Glyph(new BatteryReading(true, 5, false, false, null, false)));
        Assert.Equal("\uE83F", BatteryWidget.Glyph(new BatteryReading(true, 100, true, false, null, false)));
        Assert.Equal("\uE85F", BatteryWidget.Glyph(new BatteryReading(true, 55, true, true, null, false)));
        Assert.Equal("\uE868", BatteryWidget.Glyph(new BatteryReading(true, 50, false, false, null, true)));
        Assert.Equal("\uE74F", VolumeWidget.Glyph(0.8f, true));
        Assert.Equal("\uE992", VolumeWidget.Glyph(0, false));
        Assert.Equal("\uE995", VolumeWidget.Glyph(0.9f, false));
    }

    [Theory]
    [InlineData(@"D:\Sounds\mine.wav", @"D:\Sounds\mine.wav")]
    [InlineData("", "Windows Background.wav")] // the user's sounds have none
    [InlineData(null, "Windows Background.wav")]
    [InlineData(@"D:\Sounds\gone.wav", "Windows Background.wav")]
    [InlineData(@"\\server\share\mine.wav", "Windows Background.wav")] // nothing is asked of another computer
    [InlineData("mine.wav", "Windows Background.wav")]
    public void The_new_volume_is_heard_with_the_user_s_beep_or_windows_one(string? chosen, string plays) =>
        Assert.EndsWith(plays, VolumeSound.Choose(chosen, f => !f.Contains("gone")));

    [Fact]
    public void Without_any_file_the_volume_changes_in_silence() => Assert.Null(VolumeSound.Choose(@"D:\mine.wav", _ => false));

    [Fact]
    public void The_processor_graph_puts_the_newest_sample_at_the_right()
    {
        var points = MeterWidget.Graph(new[] { 0.0, 1.0 }, 590, 52);
        Assert.Equal(2, points.Count);
        Assert.Equal(580, points[0].X, 3);
        Assert.Equal(590, points[1].X, 3);
        Assert.Equal(51, points[0].Y, 3); // idle: at the foot
        Assert.Equal(1, points[1].Y, 3);  // busy: at the top
    }

    [Fact]
    public void Widget_settings_copy_every_option()
    {
        var settings = new WidgetSettings { Kind = WidgetKind.Clock, Seconds = true, Date = false, TimeZones = new() { "Tokyo Standard Time" }, Drive = "D:\\", Speeds = true };
        var copy = settings.Copy();
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(settings), System.Text.Json.JsonSerializer.Serialize(copy));
        Assert.NotSame(settings.TimeZones, copy.TimeZones);
    }

    [Fact]
    public void The_timer_counts_down_pauses_and_resumes_from_where_it_was()
    {
        var s = new WidgetSettings { Kind = WidgetKind.Timer };
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(TimeSpan.FromMinutes(5), TimerState.Left(s, t0)); // the default length
        TimerState.StartNew(s, 600, t0);
        Assert.True(TimerState.Running(s));
        Assert.Equal("9:30", TimerState.Format(TimerState.Left(s, t0.AddSeconds(30))));
        TimerState.Pause(s, t0.AddSeconds(30));
        Assert.False(TimerState.Running(s));
        Assert.Equal(570, s.TimerLeft);
        TimerState.Start(s, t0.AddHours(1)); // a pause doesn't use up the time
        Assert.Equal(TimeSpan.FromSeconds(570), TimerState.Left(s, t0.AddHours(1)));
        Assert.False(TimerState.Up(s, t0.AddHours(1).AddSeconds(569)));
        Assert.True(TimerState.Up(s, t0.AddHours(1).AddSeconds(570)));
        Assert.Equal(TimeSpan.Zero, TimerState.Left(s, t0.AddHours(2)));
        TimerState.Reset(s);
        Assert.Equal(TimeSpan.FromMinutes(10), TimerState.Left(s, t0)); // the last length stays
    }

    [Fact]
    public void The_stopwatch_adds_up_its_runs()
    {
        var s = new WidgetSettings { Kind = WidgetKind.Timer };
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        TimerState.StartStopwatch(s, t0);
        TimerState.StartStopwatch(s, t0.AddSeconds(5)); // already running: unchanged
        TimerState.PauseStopwatch(s, t0.AddSeconds(10));
        Assert.False(TimerState.Timing(s));
        TimerState.StartStopwatch(s, t0.AddMinutes(1));
        Assert.Equal(TimeSpan.FromSeconds(15), TimerState.Elapsed(s, t0.AddMinutes(1).AddSeconds(5)));
        TimerState.ResetStopwatch(s);
        Assert.Equal(TimeSpan.Zero, TimerState.Elapsed(s, t0));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(59.2, "1:00")]
    [InlineData(299.999, "5:00")]
    [InlineData(3723, "1:02:03")]
    public void Times_read_as_minutes_and_seconds(double seconds, string text) =>
        Assert.Equal(text, TimerState.Format(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void A_folder_lists_its_newest_visible_items_first()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-files-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            foreach (var (name, minutes) in new[] { ("old.txt", 0), ("new.txt", 30), ("mid.lnk", 10), ("hidden.txt", 60) })
            {
                var path = Path.Combine(folder, name);
                File.WriteAllText(path, "");
                File.SetLastWriteTimeUtc(path, t.AddMinutes(minutes));
            }
            File.SetAttributes(Path.Combine(folder, "hidden.txt"), FileAttributes.Hidden);
            var items = FilesWidget.Newest(folder, 2);
            Assert.Equal(new[] { "new.txt", "mid" }, items.Select(FilesWidget.Shown));
            Assert.Empty(FilesWidget.Newest(Path.Combine(folder, "missing"), 5));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Only_the_rounded_position_and_the_units_go_to_the_weather_service()
    {
        var url = WeatherService.ForecastUrl(51.508530, -0.125740, false);
        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=51.51&longitude=-0.13&", url);
        Assert.DoesNotContain("fahrenheit", url);
        Assert.EndsWith("&temperature_unit=fahrenheit&wind_speed_unit=mph", WeatherService.ForecastUrl(40.7, -74, true));
        Assert.Equal("https://geocoding-api.open-meteo.com/v1/search?name=S%C3%A3o%20Paulo&count=8&language=es&format=json", WeatherService.PlacesUrl(" São Paulo ", "es"));
    }

    [Fact]
    public void Places_and_forecasts_read_from_the_service()
    {
        var places = WeatherService.ParsePlaces("""
            {"results":[{"name":"London","latitude":51.5,"longitude":-0.12,"country":"United Kingdom","admin1":"England"},
                        {"name":"London","latitude":42.98,"longitude":-81.23,"country":"Canada"},{"latitude":1,"longitude":2}]}
            """);
        Assert.Equal(new[] { "England, United Kingdom", "Canada" }, places.Select(p => p.Detail));
        Assert.Empty(WeatherService.ParsePlaces("""{"generationtime_ms":0.2}"""));

        var report = WeatherService.ParseForecast("""
            {"current":{"time":"2026-12-09T20:30","temperature_2m":-0.4,"apparent_temperature":-3.6,"relative_humidity_2m":83,"weather_code":3,"is_day":0,"wind_speed_10m":12.6},
             "daily":{"time":["2026-12-09","2026-12-10","2026-12-11"],"weather_code":[51,null,71],"temperature_2m_max":[12.3,12.4,8.8],"temperature_2m_min":[9.8,8.8,3.4]}}
            """);
        Assert.Equal("0°", WeatherService.Degrees(report.Temperature)); // never "-0°"
        Assert.Equal("-4°", WeatherService.Degrees(report.FeelsLike));
        Assert.False(report.Day);
        Assert.Equal(new[] { new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 11) }, report.Days.Select(d => d.Date)); // no figures: left out
    }

    [Theory]
    [InlineData(0, true, "WeatherClear")]
    [InlineData(2, false, "WeatherPartlyCloudy")]
    [InlineData(48, true, "WeatherFog")]
    [InlineData(55, true, "WeatherDrizzle")]
    [InlineData(66, true, "WeatherFreezingRain")]
    [InlineData(63, true, "WeatherRain")]
    [InlineData(86, true, "WeatherSnow")]
    [InlineData(81, true, "WeatherShowers")]
    [InlineData(99, true, "WeatherStorm")]
    [InlineData(42, true, "WeatherCloudy")]
    public void Weather_codes_read_as_words(int code, bool day, string key) => Assert.Equal(key, WeatherService.Condition(code, day).Key);

    [Fact]
    public void What_plays_runs_on_between_what_the_app_says_and_stops_at_its_end()
    {
        var at = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var playing = new NowPlayingInfo("app", "t", "a", "", NowPlayingInfo.Playing, true, true, true, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60), at, null);
        Assert.Equal(TimeSpan.FromSeconds(15), playing.PositionNow(at.AddSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(60), playing.PositionNow(at.AddMinutes(5)));
        var paused = playing with { Status = NowPlayingInfo.Paused };
        Assert.Equal(TimeSpan.FromSeconds(10), paused.PositionNow(at.AddSeconds(5)));
    }

    [Fact]
    public void Repeat_goes_from_everything_to_this_one_to_nothing()
    {
        Assert.Equal(MediaRepeat.All, NowPlayingInfo.After(MediaRepeat.None));
        Assert.Equal(MediaRepeat.One, NowPlayingInfo.After(MediaRepeat.All));
        Assert.Equal(MediaRepeat.None, NowPlayingInfo.After(MediaRepeat.One));
        Assert.Equal((0, 1, 2), ((int)MediaRepeat.None, (int)MediaRepeat.One, (int)MediaRepeat.All)); // Windows' own numbers: None, Track, List
    }

    [Fact]
    public void The_now_playing_buttons_choice_is_kept_and_copied()
    {
        Assert.True(new WidgetSettings { Kind = WidgetKind.NowPlaying, NoButtons = true }.Copy().NoButtons);
        Assert.DoesNotContain("NoButtons", System.Text.Json.JsonSerializer.Serialize(new WidgetSettings()));
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Microsoft.ZuneMusic")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.exe", "vlc")]
    public void An_apps_id_reads_as_a_name_until_the_Apps_folder_says_better(string id, string name) =>
        Assert.Equal(name, NowPlayingWidget.Fallback(id));
}
