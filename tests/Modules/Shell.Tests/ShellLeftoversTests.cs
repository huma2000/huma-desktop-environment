using Huma.Core.Native;
using RECT = Huma.Core.Native.WindowFrames.RECT;

namespace Shell.Tests;

/// <summary>v0.34: Win+arrows, the brightness overlay, Spotlight and HDE's desktops joined with the rest of HDE.</summary>
public class ShellLeftoversTests
{
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
    private static readonly RECT Work = R(0, 0, 1920, 1040);

    [Fact]
    public void Halves_split_the_work_area()
    {
        Assert.Equal(R(0, 0, 960, 1040), WindowSnap.Half(Work, true));
        Assert.Equal(R(960, 0, 1920, 1040), WindowSnap.Half(Work, false));
    }

    [Fact]
    public void Win_Left_snaps_then_goes_on_and_the_other_way_goes_back()
    {
        Assert.Equal(WindowSnap.Move.Half, WindowSnap.Decide(R(200, 100, 900, 700), Work, left: true));
        Assert.Equal(WindowSnap.Move.Half, WindowSnap.Decide(null, Work, left: true)); // maximized
        Assert.Equal(WindowSnap.Move.NextScreen, WindowSnap.Decide(R(1, 0, 960, 1039), Work, left: true));
        Assert.Equal(WindowSnap.Move.Back, WindowSnap.Decide(R(0, 0, 960, 1040), Work, left: false));
    }

    [Fact]
    public void The_next_screen_is_the_one_beside()
    {
        var right = R(1920, 0, 3840, 1040);
        var farRight = R(3840, 0, 5760, 1040);
        var above = R(0, -1080, 1920, -40);
        var screens = new[] { Work, right, farRight, above };
        Assert.Equal(right, WindowSnap.Beside(screens, Work, left: false));
        Assert.Null(WindowSnap.Beside(screens, Work, left: true));
        Assert.Equal(right, WindowSnap.Beside(screens, farRight, left: true));
    }

    [Theory]
    [InlineData("""{"properties":{"fancyzones_overrideSnapHotkeys":{"value":true}}}""", true)]
    [InlineData("""{"properties":{"fancyzones_overrideSnapHotkeys":{"value":false}}}""", false)]
    [InlineData("""{"properties":{}}""", false)]
    [InlineData("not json", false)]
    public void FancyZones_override_is_read_from_its_settings(string json, bool overrides) =>
        Assert.Equal(overrides, FancyZones.Overrides(json));

    [Theory]
    [InlineData(-1, 50, false, false)] // Windows' first report: the level as it is
    [InlineData(50, 50, false, false)]
    [InlineData(50, 60, false, true)]
    [InlineData(50, 60, true, false)]  // HDE's own slider is open
    public void The_brightness_overlay_shows_changes_only(int last, int level, bool sliderOpen, bool shows) =>
        Assert.Equal(shows, BrightnessOverlay.ShouldShow(last, level, sliderOpen));

    [Fact]
    public void Spotlight_shows_one_picture_a_day()
    {
        string[] pictures = ["a", "b", "c"];
        var day = new DateTime(2026, 12, 14);
        Assert.Equal(WallpaperSlideshow.Daily(pictures, day), WallpaperSlideshow.Daily(pictures, day.AddHours(20)));
        Assert.NotEqual(WallpaperSlideshow.Daily(pictures, day), WallpaperSlideshow.Daily(pictures, day.AddDays(1)));
        Assert.Null(WallpaperSlideshow.Daily([], day));
    }

    [Fact]
    public void HDE_desktops_have_lasting_distinct_ids()
    {
        Assert.Equal(HdeDesktops.IdOf(1), HdeDesktops.IdOf(1));
        Assert.Equal(9, Enumerable.Range(0, 9).Select(HdeDesktops.IdOf).Distinct().Count());
    }

    [Fact]
    public void Before_they_start_HDE_desktops_leave_windows_and_Windows_desktops_alone()
    {
        Assert.False(HdeDesktops.Running);
        Assert.Null(HdeDesktops.DesktopOf(new IntPtr(1)));
        Assert.False(HdeDesktops.MoveWindow(new IntPtr(1), 1));
        Assert.False(HdeDesktops.TogglePin(new IntPtr(1)));
        Assert.DoesNotContain(Huma.Core.VirtualDesktops.List(), d => d.Id == HdeDesktops.IdOf(0));
    }
}
