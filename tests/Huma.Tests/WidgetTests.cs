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
}
