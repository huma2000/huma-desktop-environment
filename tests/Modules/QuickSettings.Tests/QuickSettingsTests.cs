using System.Windows;
using System.Windows.Controls;
using Huma.Core;
using Huma.Core.Native;
using QuickSettings.Services;
using QuickSettings.Views;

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

    private static readonly NativeMethods.RECT Screen = new() { Left = 0, Top = 0, Right = 3440, Bottom = 1440 };

    [Theory]
    [InlineData(Dock.Bottom, 1500, 1378, 1520 - 190, 1378 - 600)] // above the button, centred on it
    [InlineData(Dock.Top, 1500, 0, 1520 - 190, 62)] // below it
    [InlineData(Dock.Left, 0, 700, 62, 720 - 300)] // to its right
    [InlineData(Dock.Right, 3378, 700, 3378 - 380, 720 - 300)] // to its left
    public void It_opens_beside_the_dock_button_away_from_the_edge(Dock edge, double left, double top, double x, double y)
    {
        var button = new Rect(left, top, edge is Dock.Left or Dock.Right ? 62 : 40, edge is Dock.Left or Dock.Right ? 40 : 62);
        Assert.Equal((x, y), QuickSettingsPanel.Beside(new ActionOrigin(button, edge), Screen, 380, 600));
    }

    [Fact]
    public void Near_a_corner_it_stays_on_the_screen()
    {
        var corner = new ActionOrigin(new Rect(3400, 1378, 40, 62), Dock.Bottom);
        Assert.Equal((3440 - 380.0, 1378 - 600.0), QuickSettingsPanel.Beside(corner, Screen, 380, 600));
        var tall = new ActionOrigin(new Rect(0, 100, 62, 40), Dock.Left);
        Assert.Equal((62.0, 0.0), QuickSettingsPanel.Beside(tall, Screen, 380, 600));
    }
}
