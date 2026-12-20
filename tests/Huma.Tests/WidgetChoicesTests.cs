using System.Text.Json;
using Huma.Core.Native;
using Huma.Core.Widgets;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Tests;

/// <summary>v0.36.6: which drives the disk widget shows, the desktops' preview, and the Wi-Fi list.</summary>
public class WidgetChoicesTests
{
    private static readonly string[] There = [@"C:\", @"D:\", @"E:\"];

    private static List<string> Shown(WidgetSettings s, params string[] there) => DiskWidget.Shown(s, there.Length == 0 ? There : there, @"C:\");

    [Fact]
    public void A_disk_widget_from_before_shows_the_drive_it_had_or_Windows_one()
    {
        Assert.Equal([@"C:\"], Shown(new WidgetSettings()));
        Assert.Equal([@"D:\"], Shown(new WidgetSettings { Drive = @"D:\" }));
    }

    [Fact]
    public void Several_drives_can_be_shown_and_one_always_stays()
    {
        var s = new WidgetSettings { Drive = @"C:\" };
        DiskWidget.Turn(s, @"E:\", true, There, @"C:\");
        Assert.Equal([@"C:\", @"E:\"], Shown(s));
        DiskWidget.Turn(s, @"C:\", false, There, @"C:\");
        Assert.Equal([@"E:\"], Shown(s));
        DiskWidget.Turn(s, @"E:\", false, There, @"C:\");
        Assert.Equal([@"E:\"], Shown(s));
    }

    [Fact]
    public void An_unplugged_drive_hides_and_comes_back_even_if_others_were_chosen_meanwhile()
    {
        var s = new WidgetSettings { Drives = [@"C:\", @"E:\"] };
        Assert.Equal([@"C:\"], Shown(s, @"C:\", @"D:\"));
        DiskWidget.Turn(s, @"D:\", true, [@"C:\", @"D:\"], @"C:\");
        Assert.Equal([@"C:\", @"D:\", @"E:\"], Shown(s));
        Assert.Equal([@"E:\"], Shown(new WidgetSettings { Drives = [@"E:\"] }, @"C:\")); // the only one: it says it isn't there
    }

    [Fact]
    public void New_drives_show_by_themselves_when_asked_but_not_those_turned_off()
    {
        var s = new WidgetSettings { Drive = @"C:\" };
        DiskWidget.TurnNew(s, true, [@"C:\", @"D:\"], @"C:\");
        Assert.Equal([@"C:\"], Shown(s, @"C:\", @"D:\")); // what was shown stays as it was
        Assert.Equal([@"C:\", @"E:\"], Shown(s)); // plugged in: shown
        DiskWidget.Turn(s, @"D:\", true, There, @"C:\");
        DiskWidget.Turn(s, @"E:\", false, There, @"C:\");
        Assert.Equal([@"C:\", @"D:\"], Shown(s));
        DiskWidget.TurnNew(s, false, There, @"C:\");
        Assert.Equal([@"C:\", @"D:\"], Shown(s));
        Assert.Equal([@"C:\", @"D:\"], Shown(s, @"C:\", @"D:\", @"F:\"));
    }

    [Fact]
    public void A_copy_has_its_own_choices_and_they_are_saved()
    {
        var s = new WidgetSettings { Kind = WidgetKind.Disk, Drives = [@"C:\"], NewDrives = true, DrivesLeftOut = [@"D:\"], NoPreview = true };
        var copy = s.Copy();
        copy.Drives!.Add(@"E:\");
        copy.DrivesLeftOut!.Clear();
        Assert.Equal([@"C:\"], s.Drives);
        Assert.Equal([@"D:\"], s.DrivesLeftOut);
        var back = JsonSerializer.Deserialize<WidgetSettings>(JsonSerializer.Serialize(s))!;
        Assert.True(back.NewDrives && back.NoPreview);
        Assert.Equal(s.Drives, back.Drives);
        Assert.Equal(s.DrivesLeftOut, back.DrivesLeftOut);
    }

    [Fact]
    public void The_drives_read_have_a_size_and_none_is_on_the_network()
    {
        SystemReadings.Drives();
        var until = DateTime.UtcNow.AddSeconds(5);
        while (SystemReadings.Drives().Count == 0 && DateTime.UtcNow < until) Thread.Sleep(50);
        var drives = SystemReadings.Drives();
        Assert.Contains(drives, d => d.Name == SystemReadings.SystemDrive && d.Total > 0);
        Assert.DoesNotContain(drives, d => new DriveInfo(d.Name).DriveType == DriveType.Network);
    }

    private static RECT Box(int x, int y, int w, int h) => new() { Left = x, Top = y, Right = x + w, Bottom = y + h };

    [Fact]
    public void A_window_is_in_the_preview_where_it_is_on_the_screen()
    {
        // A 2000 by 1000 screen in a 200 by 100 picture that starts at 10, 20.
        var at = DesktopsPreview.Fit(Box(500, 100, 1000, 500), Box(0, 0, 2000, 1000), Box(10, 20, 200, 100), 1000, 500)!.Value;
        Assert.Equal(Box(60, 30, 100, 50), at.Destination);
        Assert.Equal(Box(0, 0, 1000, 500), at.Source);
        // Half off the left of the screen: only the half that's on it.
        var half = DesktopsPreview.Fit(Box(-500, 0, 1000, 1000), Box(0, 0, 2000, 1000), Box(0, 0, 200, 100), 1000, 1000)!.Value;
        Assert.Equal(Box(0, 0, 50, 100), half.Destination);
        Assert.Equal(Box(500, 0, 500, 1000), half.Source);
        Assert.Null(DesktopsPreview.Fit(Box(3000, 0, 100, 100), Box(0, 0, 2000, 1000), Box(0, 0, 200, 100), 100, 100)); // on another screen
    }

    [Theory]
    [InlineData(1, 1920, 1080, 1800, 800)]
    [InlineData(4, 1920, 1080, 1280, 600)]
    [InlineData(20, 1920, 1080, 1280, 600)]
    [InlineData(6, 1080, 1920, 1000, 1500)]
    public void Every_desktop_fits_in_the_preview(int count, double screenWide, double screenHigh, double wide, double high)
    {
        var (perRow, w, h) = DesktopsPreview.Tiles(count, screenWide, screenHigh, wide, high);
        Assert.InRange(perRow, 1, count);
        Assert.True(perRow * (w + 20) <= wide && Math.Ceiling(count / (double)perRow) * (h + 48) <= high, $"{perRow} of {w}x{h}");
        Assert.Equal(screenWide / screenHigh, w / h, 1);
    }

    [Fact]
    public void The_Wi_Fi_glyph_has_more_waves_with_more_signal() =>
        Assert.Equal(4, new[] { 10, 30, 60, 90 }.Select(WiFi.Glyph).Distinct().Count());
}
