using Jardines.Models;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Tests;

/// <summary>Jardines' own snapping, while the user moves or resizes a garden (Windows Snap is never involved).</summary>
public class SnappingTests
{
    private static readonly DisplaySetup Display = DisplaySetup.Current();
    private static RECT Work => Display.Primary.Work;
    private static readonly AppConfig Config = new() { SnapToEdges = true, SnapToGardens = true, SnapToGrid = false };
    private static readonly (Snapping.Edge, Snapping.Edge) NoEdges = (Snapping.Edge.None, Snapping.Edge.None);

    private static RECT Box(int left, int top, int width = 300, int height = 200) =>
        new() { Left = left, Top = top, Right = left + width, Bottom = top + height };

    private static RECT Move(RECT r, params RECT[] others) => Snapping.Snap(r, moving: true, NoEdges, 1.0, others, Display, Config);

    [Fact]
    public void A_garden_moved_near_the_top_of_the_screen_snaps_to_it_even_when_its_bottom_is_near_nothing()
    {
        var snapped = Move(Box(Work.Left + 400, Work.Top + 8));
        Assert.Equal(Work.Top, snapped.Top);
        Assert.Equal(200, snapped.Height); // moving never resizes
    }

    [Fact]
    public void A_garden_moved_near_the_left_edge_snaps_to_it()
    {
        var snapped = Move(Box(Work.Left + 6, Work.Top + 300));
        Assert.Equal(Work.Left, snapped.Left);
        Assert.Equal(Work.Top + 300, snapped.Top); // nothing near vertically: stays
    }

    [Fact]
    public void A_garden_far_from_everything_stays_where_it_is()
    {
        var r = Box(Work.Left + 400, Work.Top + 300);
        Assert.Equal(r, Move(r));
    }

    [Fact]
    public void A_garden_moved_next_to_another_snaps_beside_it_with_a_gap()
    {
        var other = Box(Work.Left + 400, Work.Top + 300);
        var snapped = Move(Box(other.Right + 12, Work.Top + 305), other);
        Assert.Equal(other.Right + 8, snapped.Left); // 8 px gap at 100% scaling
    }

    [Fact]
    public void When_both_edges_could_snap_the_closer_one_wins()
    {
        // Top 9 px under the work area's top, bottom 3 px over another garden's top (minus the gap).
        var other = Box(Work.Left + 400, Work.Top + 220);
        var snapped = Move(Box(Work.Left + 400, Work.Top + 9, 300, 200), other);
        Assert.Equal(other.Top - 8 - 200, snapped.Top);
    }

    [Fact]
    public void Resizing_snaps_only_the_dragged_edge()
    {
        var r = Box(Work.Left + 400, Work.Top + 300);
        r.Right = Work.Right - 7;
        var snapped = Snapping.Snap(r, moving: false, (Snapping.Edge.Right, Snapping.Edge.None), 1.0, Array.Empty<RECT>(), Display, Config);
        Assert.Equal(Work.Right, snapped.Right);
        Assert.Equal(r.Left, snapped.Left);
        Assert.Equal(r.Top, snapped.Top);
    }

    [Fact]
    public void Nothing_snaps_with_snapping_turned_off()
    {
        var off = new AppConfig { SnapToEdges = false, SnapToGardens = false, SnapToGrid = false };
        var r = Box(Work.Left + 5, Work.Top + 5);
        Assert.Equal(r, Snapping.Snap(r, true, NoEdges, 1.0, Array.Empty<RECT>(), Display, off));
    }
}
