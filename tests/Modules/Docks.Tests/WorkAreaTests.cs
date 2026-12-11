using Docks.Models;
using Docks.Services;
using static Huma.Core.Native.NativeMethods;

namespace Docks.Tests;

/// <summary>v0.32: docks keeping their bands clear themselves when there's no Explorer.</summary>
public class WorkAreaTests
{
    private static RECT Rect(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Fact]
    public void Each_band_takes_its_edge_off_what_the_ones_before_left()
    {
        var screen = Rect(0, 0, 1920, 1080);
        var given = WorkAreas.Layout(screen, [((IntPtr)1, DockEdge.Bottom, 48), ((IntPtr)2, DockEdge.Left, 64), ((IntPtr)3, DockEdge.Top, 30)], out var area);
        Assert.Equal(Rect(64, 30, 1920, 1032), area);
        Assert.Equal(Rect(0, 1032, 1920, 1080), given[1]);
        Assert.Equal(Rect(0, 0, 64, 1032), given[2]);
        Assert.Equal(Rect(64, 0, 1920, 30), given[3]);
    }

    [Fact]
    public void A_band_takes_at_most_half_of_what_is_left_and_none_leaves_the_screen()
    {
        var screen = Rect(1920, 0, 3840, 1000);
        WorkAreas.Layout(screen, [((IntPtr)1, DockEdge.Top, 900), ((IntPtr)2, DockEdge.Right, -5)], out var area);
        Assert.Equal(Rect(1920, 500, 3840, 1000), area);
        WorkAreas.Layout(screen, [], out var whole);
        Assert.Equal(screen, whole);
    }
}
