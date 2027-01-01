using System.Text.Json;
using MagicDocks.Models;
using MagicDocks.Services;
using static Huma.Core.Native.NativeMethods;

namespace MagicDocks.Tests;

/// <summary>Docks dragged to an edge or left floating, filling an edge as a taskbar, and always above gardens.</summary>
public class PlacingDocksTests
{
    private static readonly RECT Work = new() { Left = 0, Top = 0, Right = 2000, Bottom = 1000 };

    private static POINT At(int x, int y) => new() { X = x, Y = y };

    private static RECT Box(int x, int y, int width, int height) => new() { Left = x, Top = y, Right = x + width, Bottom = y + height };

    /// <summary>A 400 by 50 dock held 10 pixels in from its start.</summary>
    private static DockSpot Drop(DockSettings dock, int x, int y)
    {
        var across = DockLayout.IsHorizontal(dock.Edge);
        return DockDrag.Drop(dock, At(x, y), across ? Box(x - 10, y - 25, 400, 50) : Box(x - 25, y - 10, 50, 400), 10, 400, Work, 1);
    }

    [Fact]
    public void Let_go_near_an_edge_a_dock_stays_on_it_where_it_was_left()
    {
        var dock = new DockSettings();
        var spot = Drop(dock, 310, 990);
        Assert.Equal((DockEdge.Bottom, false, (double?)Math.Round(300 / 1600.0, 4)), (spot.Edge, spot.Floating, spot.Along));
        spot.ApplyTo(dock);
        Assert.Equal(Box(300, 950, 400, 50), DockLayout.Place(Work, dock, 400, 50));

        Assert.Equal(DockEdge.Top, Drop(dock, 310, 5).Edge);
        Assert.Equal(DockEdge.Left, Drop(dock, 3, 500).Edge);
        Assert.Equal(DockEdge.Right, Drop(dock, 1995, 500).Edge);
        Assert.Equal(DockEdge.Bottom, Drop(dock, 310, 1400).Edge); // past it, on the taskbar's place, too
    }

    [Fact]
    public void In_a_corner_it_stays_on_the_edge_it_lies_along()
    {
        Assert.Equal(DockEdge.Bottom, Drop(new DockSettings { Edge = DockEdge.Top }, 2, 980).Edge);
        Assert.Equal(DockEdge.Left, Drop(new DockSettings { Edge = DockEdge.Right }, 20, 998).Edge);
    }

    [Fact]
    public void Near_the_middle_or_an_end_of_the_edge_it_goes_exactly_there()
    {
        var dock = new DockSettings { Along = 0.3, Align = DockAlign.End };
        Assert.Equal((DockAlign.Center, null), (Drop(dock, 815, 990).Align, Drop(dock, 815, 990).Along));
        Assert.Equal((DockAlign.Start, null), (Drop(dock, 18, 990).Align, Drop(dock, 18, 990).Along));
        Assert.Equal((DockAlign.End, null), (Drop(dock, 1605, 990).Align, Drop(dock, 1605, 990).Along));
    }

    [Fact]
    public void Let_go_elsewhere_it_floats_there_and_stays_inside_the_screen()
    {
        var dock = new DockSettings { Mode = DockMode.Reserve };
        Drop(dock, 510, 325).ApplyTo(dock);
        Assert.True(dock.Floating);
        Assert.Equal(DockEdge.Top, dock.Edge); // in the upper half: what it opens goes down
        var r = DockLayout.Place(Work, dock, 400, 50);
        Assert.InRange(r.Left, 499, 501);
        Assert.InRange(r.Top, 299, 301);
        Assert.Equal((400, 50), (r.Width, r.Height));

        Assert.Equal(DockMode.Float, dock.Stays); // no edge to keep clear
        dock.Mode = DockMode.Below;
        Assert.Equal(DockMode.Below, dock.Stays);

        Drop(dock, 1950, 600).ApplyTo(dock); // half of it outside
        Assert.Equal(2000, DockLayout.Place(Work, dock, 400, 50).Right);
        Assert.Equal(DockEdge.Bottom, dock.Edge);

        dock.Edge = DockEdge.Left; // upright
        var upright = DockLayout.Place(Work, dock, 400, 50);
        Assert.Equal((50, 400), (upright.Width, upright.Height));
    }

    [Fact]
    public void The_way_it_stayed_comes_back_with_an_edge()
    {
        var dock = new DockSettings { Mode = DockMode.AutoHide, Floating = true };
        Assert.Equal(DockMode.Float, dock.Stays);
        Drop(dock, 310, 990).ApplyTo(dock);
        Assert.Equal(DockMode.AutoHide, dock.Stays);
    }

    [Fact]
    public void Filling_the_edge_goes_from_end_to_end_but_not_while_floating()
    {
        var dock = new DockSettings { FullEdge = true, LengthPercent = 25, Align = DockAlign.End };
        Assert.True(dock.Fills);
        Assert.Equal(Box(0, 950, 2000, 50), DockLayout.Place(Work, dock, 400, 50));
        dock.Edge = DockEdge.Left;
        Assert.Equal(Box(0, 0, 50, 1000), DockLayout.Place(Work, dock, 400, 50));

        // Dragged off, it floats as long as its items, under the pointer.
        dock.Edge = DockEdge.Bottom;
        var spot = DockDrag.Drop(dock, At(1200, 500), Box(0, 475, 2000, 50), 1200, 400, Work, 1);
        spot.ApplyTo(dock);
        Assert.False(dock.Fills);
        Assert.Equal(Box(800, 475, 400, 50), DockLayout.Place(Work, dock, 400, 50));
        Drop(dock, 310, 990).ApplyTo(dock);
        Assert.True(dock.Fills); // back on an edge, it fills it again
    }

    [Fact]
    public void A_dock_may_go_where_the_band_it_keeps_clear_is()
    {
        var work = Work with { Bottom = 950 };
        Assert.Equal(Work, DockDrag.WithBand(work, Box(0, 950, 2000, 50), DockEdge.Bottom));
        Assert.Equal(work, DockDrag.WithBand(work, null, DockEdge.Bottom));
        Assert.Equal(work, DockDrag.WithBand(work, Box(2000, 950, 2000, 50), DockEdge.Bottom)); // another screen's
    }

    [Fact]
    public void Where_a_dock_is_is_kept_and_docks_from_before_stay_as_they_were()
    {
        var dock = new DockSettings { Floating = true, X = 0.25, Y = 0.75, Along = 0.1, Movable = true, FullEdge = true };
        var json = JsonSerializer.Serialize(dock);
        var read = JsonSerializer.Deserialize<DockSettings>(json)!;
        Assert.Equal((true, 0.25, 0.75, (double?)0.1, true, true), (read.Floating, read.X, read.Y, read.Along, read.Movable, read.FullEdge));
        Assert.DoesNotContain("Stays", json);
        Assert.DoesNotContain("Fills", json);
        var old = JsonSerializer.Deserialize<DockSettings>("""{"Name":"a","Edge":0}""")!;
        Assert.Equal((false, false, false, (double?)null), (old.Floating, old.Movable, old.FullEdge, old.Along));
        Assert.Equal("", JsonSerializer.Deserialize<DocksConfig>("""{"BringForwardKeys":""}""")!.BringForwardKeys); // none stays none
        Assert.NotNull(GlobalHotkey.Parse(new DocksConfig().BringForwardKeys));
    }

    [Fact]
    public void A_dock_below_windows_goes_just_above_the_highest_garden()
    {
        IntPtr app = 1, garden = 2, otherGarden = 3, dock = 4, otherDock = 5, hiddenGarden = 6, taskbar = 7, desktop = 8;
        bool Low(IntPtr h) => h == garden || h == otherGarden || h == hiddenGarden;
        bool Dock(IntPtr h) => h == dock || h == otherDock;
        DesktopLayer.Entry W(IntPtr h) => new(h, h != hiddenGarden, h == taskbar);
        (IntPtr, bool) Place(params IntPtr[] order) => DesktopLayer.Place(order.Select(W).ToList(), dock, Low, Dock);

        Assert.Equal((app, false), Place(taskbar, app, garden, otherGarden, dock, desktop)); // under them: above both
        Assert.Equal((app, true), Place(taskbar, app, dock, garden, desktop));
        Assert.Equal((app, true), Place(taskbar, app, dock, otherDock, garden, desktop)); // docks side by side leave each other alone
        Assert.Equal((app, false), Place(taskbar, dock, app, garden, desktop)); // above a window: back down
        Assert.Equal((IntPtr.Zero, false), Place(taskbar, garden, dock, desktop)); // no windows: the top of those not always on top
        Assert.Equal((new IntPtr(1), false), Place(taskbar, app, hiddenGarden, dock, desktop)); // none shown: the bottom
    }

    [Fact]
    public void A_full_screen_program_only_counts_on_its_own_screen()
    {
        MonitorInfo left = new("L", Box(0, 0, 1920, 1080), Box(0, 0, 1920, 1040), 1, true), right = new("R", Box(1920, 0, 2560, 1440), Box(1920, 0, 2560, 1440), 1, false);
        HashSet<string> Filled(params FullScreenPrograms.Shown[] windows) => FullScreenPrograms.Filled(windows, new[] { left, right });
        var game = new FullScreenPrograms.Shown(left.Bounds, false);
        var editor = new FullScreenPrograms.Shown(Box(2000, 100, 800, 600), false);

        Assert.Equal(new[] { "L" }, Filled(editor, game)); // working on the other screen: the game is still full screen on its own
        Assert.Empty(Filled(editor));
        Assert.Empty(Filled(new FullScreenPrograms.Shown(Box(100, 100, 500, 400), false), game)); // a window over it
        Assert.Empty(Filled(new FullScreenPrograms.Shown(Box(1912, -8, 2576, 1456), true))); // maximized, with no edge kept clear
        Assert.Equal(2, Filled(game, new FullScreenPrograms.Shown(right.Bounds, false)).Count);
    }

    [Fact]
    public void What_a_dock_does_with_full_screen_programs_is_its_own_choice()
    {
        Assert.False(new DockSettings { Mode = DockMode.Reserve }.StaysOverFullScreen); // not chosen: as a taskbar
        Assert.True(new DockSettings { Mode = DockMode.Float }.StaysOverFullScreen);
        var chosen = JsonSerializer.Deserialize<DockSettings>(JsonSerializer.Serialize(new DockSettings { Mode = DockMode.Reserve, OverFullScreen = true }))!;
        Assert.True(chosen.StaysOverFullScreen);
        Assert.False(new DockSettings { OverFullScreen = false }.StaysOverFullScreen);
    }

    [Theory]
    [InlineData(@"\\.\DISPLAY2", 2)]
    [InlineData(@"\\.\DISPLAY12", 12)]
    [InlineData(@"\\.\DISPLAY", null)]
    [InlineData("", null)]
    public void Screens_go_by_the_number_Windows_gives_them(string device, int? number) =>
        Assert.Equal(number, MagicDocks.Views.DockPlaces.WindowsNumber(device));
}
