using Gardens.Services;

namespace Gardens.Tests;

/// <summary>Where a garden can be resized from, and the pointer shown there.</summary>
public class GardenEdgesTests
{
    private static int At(int x, int y, bool sidesOnly = false) => GardenEdges.At(x, y, 400, 300, band: 8, corner: 20, sidesOnly);

    [Fact]
    public void Every_side_and_corner_resizes_and_the_middle_doesnt()
    {
        Assert.Equal(GardenEdges.Left, At(0, 150));
        Assert.Equal(GardenEdges.Left, At(7, 150));
        Assert.Equal(GardenEdges.None, At(8, 150));
        Assert.Equal(GardenEdges.Right, At(399, 150));
        Assert.Equal(GardenEdges.Right, At(392, 150));
        Assert.Equal(GardenEdges.None, At(391, 150));
        Assert.Equal(GardenEdges.Top, At(200, 7));
        Assert.Equal(GardenEdges.None, At(200, 8));
        Assert.Equal(GardenEdges.Bottom, At(200, 299));
        Assert.Equal(GardenEdges.TopLeft, At(0, 0));
        Assert.Equal(GardenEdges.TopRight, At(399, 0));
        Assert.Equal(GardenEdges.BottomLeft, At(0, 299));
        Assert.Equal(GardenEdges.BottomRight, At(399, 299));
        Assert.Equal(GardenEdges.None, At(-1, 150));
        Assert.Equal(GardenEdges.None, At(400, 150));
    }

    [Fact]
    public void Corners_reach_along_both_of_their_edges_but_not_inside()
    {
        Assert.Equal(GardenEdges.TopLeft, At(19, 2));
        Assert.Equal(GardenEdges.TopLeft, At(2, 19));
        Assert.Equal(GardenEdges.Top, At(20, 2));
        Assert.Equal(GardenEdges.BottomRight, At(399 - 19, 298));
        Assert.Equal(GardenEdges.None, At(15, 15)); // past the edges' depth: the garden's own
    }

    [Fact]
    public void A_rolled_up_garden_only_gets_wider_or_narrower()
    {
        Assert.Equal(GardenEdges.Left, At(0, 0, sidesOnly: true));
        Assert.Equal(GardenEdges.Right, At(399, 299, sidesOnly: true));
        Assert.Equal(GardenEdges.None, At(200, 0, sidesOnly: true));
        Assert.Equal(GardenEdges.None, At(200, 299, sidesOnly: true));
    }

    [Fact]
    public void Each_edge_shows_its_own_pointer_and_moves_its_own_sides()
    {
        Assert.Equal(GardenEdges.Cursor(GardenEdges.Left), GardenEdges.Cursor(GardenEdges.Right));
        Assert.Equal(GardenEdges.Cursor(GardenEdges.TopLeft), GardenEdges.Cursor(GardenEdges.BottomRight));
        Assert.Equal(GardenEdges.Cursor(GardenEdges.TopRight), GardenEdges.Cursor(GardenEdges.BottomLeft));
        Assert.Null(GardenEdges.Cursor(GardenEdges.None));
        Assert.Null(GardenEdges.Cursor(1)); // the inside
        Assert.Equal((Snapping.Edge.Left, Snapping.Edge.Top), Snapping.SizingEdges(GardenEdges.TopLeft - 9));
        Assert.Equal((Snapping.Edge.Right, Snapping.Edge.Bottom), Snapping.SizingEdges(GardenEdges.BottomRight - 9));
        Assert.Equal((Snapping.Edge.None, Snapping.Edge.Bottom), Snapping.SizingEdges(GardenEdges.Bottom - 9));
    }
}
