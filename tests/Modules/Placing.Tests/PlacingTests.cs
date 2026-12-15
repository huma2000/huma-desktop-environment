using Placing.Models;
using Placing.Services;
using static Huma.Core.Native.WindowFrames;

namespace Placing.Tests;

public class PlacementsTests
{
    private static readonly RECT Work = new() { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Fact]
    public void Halves_quarters_and_thirds()
    {
        Assert.Equal(R(0, 0, 960, 1040), Placements.Frame(Placement.LeftHalf, Work));
        Assert.Equal(R(960, 520, 1920, 1040), Placements.Frame(Placement.BottomRight, Work));
        Assert.Equal(R(640, 0, 1280, 1040), Placements.Frame(Placement.CenterThird, Work));
        Assert.Equal(R(0, 0, 1280, 1040), Placements.Frame(Placement.LeftTwoThirds, Work));
        Assert.Equal(R(0, 0, 1920, 520), Placements.Frame(Placement.TopHalf, Work));
        Assert.Null(Placements.Frame(Placement.Maximize, Work));
    }

    [Fact]
    public void On_a_second_screen_with_a_dock()
    {
        var work = R(1920, 48, 3840, 1080);
        Assert.Equal(R(2880, 48, 3840, 1080), Placements.Frame(Placement.RightHalf, work));
    }

    [Fact]
    public void The_middle_keeps_the_size_and_fits()
    {
        Assert.Equal(R(560, 220, 1360, 820), Placements.Frame(Placement.Center, Work, (800, 600)));
        Assert.Equal(R(0, 0, 1920, 1040), Placements.Frame(Placement.Center, Work, (5000, 3000)));
    }

    [Fact]
    public void The_same_key_again_goes_round()
    {
        Assert.Equal(Placement.LeftHalf, Placements.Next(Placement.LeftHalf, null));
        Assert.Equal(Placement.LeftTwoThirds, Placements.Next(Placement.LeftHalf, Placement.LeftHalf));
        Assert.Equal(Placement.LeftThird, Placements.Next(Placement.LeftHalf, Placement.LeftTwoThirds));
        Assert.Equal(Placement.LeftHalf, Placements.Next(Placement.LeftHalf, Placement.LeftThird));
        Assert.Equal(Placement.RightTwoThirds, Placements.Next(Placement.RightHalf, Placement.RightHalf));
        Assert.Equal(Placement.TopLeft, Placements.Next(Placement.TopLeft, Placement.TopLeft));
    }

    [Fact]
    public void Which_place_a_window_is_in()
    {
        Assert.Equal(Placement.LeftHalf, Placements.Which(R(1, 0, 961, 1039), Work));
        Assert.Equal(Placement.RightThird, Placements.Which(R(1280, 0, 1920, 1040), Work));
        Assert.Null(Placements.Which(R(100, 100, 900, 700), Work));
    }

    private static readonly RECT Screen = R(0, 0, 1920, 1080);
    private static readonly (bool, bool, bool, bool) Open = (true, true, true, true);

    [Theory]
    [InlineData(0, 500, Placement.LeftHalf)]
    [InlineData(1919, 500, Placement.RightHalf)]
    [InlineData(900, 0, Placement.Maximize)]
    [InlineData(0, 10, Placement.TopLeft)]
    [InlineData(10, 0, Placement.TopLeft)]
    [InlineData(1919, 1075, Placement.BottomRight)]
    [InlineData(1900, 0, Placement.TopRight)]
    public void Dragged_to_an_edge(int x, int y, Placement zone) => Assert.Equal(zone, Placements.DragZone(x, y, Screen, Open));

    [Fact]
    public void Not_at_an_edge_or_where_another_screen_follows()
    {
        Assert.Null(Placements.DragZone(500, 500, Screen, Open));
        Assert.Null(Placements.DragZone(900, 1079, Screen, Open)); // the bottom edge does nothing
        Assert.Null(Placements.DragZone(1919, 500, Screen, (true, true, false, true))); // a screen to the right
    }

    [Fact]
    public void Each_placement_has_its_first_keys_and_settings_keep_changes()
    {
        var settings = new PlacingSettings().Normalize();
        Assert.Equal("Ctrl+Win+Alt+Left", settings.KeysOf(Placement.LeftHalf));
        Assert.All(Enum.GetValues<Placement>(), p => Assert.NotNull(GlobalHotkey.Parse(settings.KeysOf(p))));
        Assert.Equal(Enum.GetValues<Placement>().Length, Enum.GetValues<Placement>().Select(settings.KeysOf).Distinct().Count());
        settings.Keys["LeftHalf"] = "";
        settings.Keys["Nonsense"] = "Ctrl+Q";
        settings.Normalize();
        Assert.Equal("", settings.KeysOf(Placement.LeftHalf));
        Assert.False(settings.Keys.ContainsKey("Nonsense"));
    }

    [Fact]
    public void Settings_come_back_as_saved()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-placing-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PlacingStore(folder);
            var settings = store.Load();
            settings.DragSnap = WhenUse.Always;
            settings.Keys["Center"] = "Ctrl+Win+Alt+N";
            store.Save(settings);
            var again = store.Load();
            Assert.Equal(WhenUse.Always, again.DragSnap);
            Assert.Equal("Ctrl+Win+Alt+N", again.KeysOf(Placement.Center));
            Assert.Equal(WhenUse.Automatic, again.HoverLayouts);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
