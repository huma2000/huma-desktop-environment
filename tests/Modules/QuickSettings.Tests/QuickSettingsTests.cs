using QuickSettings.Services;

namespace QuickSettings.Tests;

/// <summary>v0.34: HDE's quick settings: brightness levels and the Wi-Fi list.</summary>
public class QuickSettingsTests
{
    [Theory]
    [InlineData(new byte[] { 0, 25, 50, 75, 100 }, 60, 50)]
    [InlineData(new byte[] { 0, 25, 50, 75, 100 }, 63, 75)]
    [InlineData(new byte[] { 10, 40, 100 }, 0, 10)]
    [InlineData(new byte[0], 42, 42)] // the driver lists none: the level itself
    [InlineData(new byte[0], 140, 100)]
    public void Brightness_goes_to_the_nearest_level_the_driver_has(byte[] levels, int percent, int level) =>
        Assert.Equal(level, Brightness.Nearest(levels, percent));

    [Fact]
    public void Networks_are_listed_once_each_connected_first_then_by_signal()
    {
        var tidy = WiFi.Tidy([
            new("Cafe", "", 40, false, false, false),
            new("Home", "Home", 70, true, false, true),
            new("Home", "", 90, true, false, false),  // a second access point: its signal counts
            new("Work", "Work", 30, true, true, true),
            new("", "", 80, true, false, false),      // a hidden network nobody saved: left out
            new("", "Office", 20, true, false, true), // a saved one whose name Windows withheld: kept
        ]);
        Assert.Equal(["Work", "Home", "Cafe", ""], tidy.Select(n => n.Name));
        Assert.Equal((90, true), (tidy[1].Signal, tidy[1].Saved));
        Assert.Equal("Office", tidy[3].Profile);
    }
}
