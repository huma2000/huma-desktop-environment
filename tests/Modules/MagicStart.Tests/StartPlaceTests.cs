using System.Windows;
using System.Windows.Controls;
using Huma.Core.Native;
using MagicStart.Models;
using MagicStart.Views;

namespace MagicStart.Tests;

/// <summary>Where Start opens: centred on its button (at first), to its left or to its right, on any edge.</summary>
public class StartPlaceTests
{
    private static readonly NativeMethods.RECT Work = new() { Left = 0, Top = 0, Right = 2000, Bottom = 1000 };

    private static ActionOrigin At(Dock edge) => new(edge switch
    {
        Dock.Bottom => new Rect(700, 950, 40, 40),
        Dock.Top => new Rect(700, 10, 40, 40),
        Dock.Left => new Rect(10, 300, 40, 40),
        _ => new Rect(1950, 300, 40, 40),
    }, edge);

    [Theory]
    [InlineData(StartPlace.Center, Dock.Bottom, 470, 442)]
    [InlineData(StartPlace.Left, Dock.Bottom, 240, 442)]
    [InlineData(StartPlace.Right, Dock.Bottom, 700, 442)]
    [InlineData(StartPlace.Center, Dock.Top, 470, 58)]
    [InlineData(StartPlace.Center, Dock.Left, 58, 70)]
    [InlineData(StartPlace.Left, Dock.Right, 1442, 8)]   // upwards, kept on the screen
    [InlineData(StartPlace.Right, Dock.Right, 1442, 300)]
    public void It_opens_beside_the_dock_where_the_setting_says(StartPlace place, Dock edge, double x, double y) =>
        Assert.Equal((x, y), StartWindow.Spot(place, At(edge), Work, 500, 500, 8));

    [Theory]
    [InlineData(StartPlace.Center, 750)]
    [InlineData(StartPlace.Left, 8)]
    [InlineData(StartPlace.Right, 1492)]
    public void Without_a_dock_its_at_the_bottom(StartPlace place, double x) =>
        Assert.Equal((x, 492d), StartWindow.Spot(place, null, Work, 500, 500, 8));

    [Fact]
    public void Beside_a_button_in_the_corner_it_stays_on_the_screen() =>
        Assert.Equal((8d, 442d), StartWindow.Spot(StartPlace.Center, new(new Rect(10, 950, 40, 40), Dock.Bottom), Work, 500, 500, 8));

    [Fact]
    public void Its_centred_on_its_button_at_first() => Assert.Equal(StartPlace.Center, new StartSettings().Place);
}
