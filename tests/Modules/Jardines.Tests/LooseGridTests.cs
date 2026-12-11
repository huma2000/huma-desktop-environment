using Jardines.Models;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Tests;

/// <summary>Where HDE's own desktop puts the loose items (v0.31), and the settings for it.</summary>
[Collection("DesktopLook")] // switches GardenModel.DesktopDrawnByHde: not alongside ConfigModelTests
public class LooseGridTests
{
    private static readonly POINT Cell = new(100, 100);
    // A 1000×500 main screen (10×5 cells) and a 500×500 one to its right (5×5 cells).
    private static readonly LooseScreen Main = new("\\\\.\\DISPLAY1", new RECT { Left = 0, Top = 0, Right = 1000, Bottom = 500 }, true);
    private static readonly LooseScreen Side = new("\\\\.\\DISPLAY2", new RECT { Left = 1000, Top = 0, Right = 1500, Bottom = 500 }, false);
    private static readonly IReadOnlyList<LooseScreen> Screens = new[] { Main, Side };
    private static readonly Dictionary<string, POINT> NoAnchors = new();

    private static LooseSpot Spot(LooseScreen s, int col, int row) => new() { Monitor = s.Device, Col = col, Row = row };

    private static (string, int, int) Where(Dictionary<string, LooseSpot> r, string name) => (r[name].Monitor, r[name].Col, r[name].Row);

    [Fact]
    public void New_items_fill_the_main_screen_column_by_column_from_the_top_left()
    {
        var r = LooseGrid.Arrange(new[] { "a", "b", "c", "d", "e", "f" }, new Dictionary<string, LooseSpot>(), NoAnchors, new[] { Side, Main }, Cell, Array.Empty<RECT>());
        Assert.Equal((Main.Device, 0, 0), Where(r, "a"));
        Assert.Equal((Main.Device, 0, 4), Where(r, "e"));
        Assert.Equal((Main.Device, 1, 0), Where(r, "f"));
    }

    [Fact]
    public void Items_keep_their_cells_and_new_ones_go_around_them()
    {
        var spots = new Dictionary<string, LooseSpot> { ["a"] = Spot(Main, 0, 0), ["b"] = Spot(Side, 2, 3) };
        var r = LooseGrid.Arrange(new[] { "a", "b", "new" }, spots, NoAnchors, Screens, Cell, Array.Empty<RECT>());
        Assert.Equal((Main.Device, 0, 0), Where(r, "a"));
        Assert.Equal((Side.Device, 2, 3), Where(r, "b"));
        Assert.Equal((Main.Device, 0, 1), Where(r, "new"));
    }

    [Fact]
    public void A_garden_over_an_item_moves_it_to_the_nearest_free_cell()
    {
        var spots = new Dictionary<string, LooseSpot> { ["a"] = Spot(Main, 5, 2) };
        var garden = new RECT { Left = 450, Top = 150, Right = 650, Bottom = 350 }; // covers cells 4–6 × 1–3
        var r = LooseGrid.Arrange(new[] { "a" }, spots, NoAnchors, Screens, Cell, new[] { garden });
        var (device, col, row) = Where(r, "a");
        Assert.Equal(Main.Device, device);
        Assert.False(col is >= 4 and <= 6 && row is >= 1 and <= 3);
        Assert.True(Math.Abs(col - 5) + Math.Abs(row - 2) <= 3);
    }

    [Fact]
    public void A_dropped_item_takes_the_free_cell_nearest_the_drop()
    {
        var spots = new Dictionary<string, LooseSpot> { ["a"] = Spot(Main, 0, 0), ["b"] = Spot(Main, 3, 2) };
        // "a" dropped right on "b"'s cell: "b" stays, "a" goes next to it.
        var anchors = new Dictionary<string, POINT> { ["a"] = new(350, 250) };
        var r = LooseGrid.Arrange(new[] { "a", "b" }, spots, anchors, Screens, Cell, Array.Empty<RECT>());
        Assert.Equal((Main.Device, 3, 2), Where(r, "b"));
        var (device, col, row) = Where(r, "a");
        Assert.Equal(Main.Device, device);
        Assert.Equal(1, Math.Abs(col - 3) + Math.Abs(row - 2));
    }

    [Fact]
    public void A_drop_on_another_screen_lands_there()
    {
        var anchors = new Dictionary<string, POINT> { ["a"] = new(1420, 30) };
        var r = LooseGrid.Arrange(new[] { "a" }, new Dictionary<string, LooseSpot>(), anchors, Screens, Cell, Array.Empty<RECT>());
        Assert.Equal((Side.Device, 4, 0), Where(r, "a"));
    }

    [Fact]
    public void Items_of_a_screen_that_is_gone_go_to_the_main_one_near_the_same_cell()
    {
        var spots = new Dictionary<string, LooseSpot> { ["a"] = Spot(Side, 4, 4) };
        var r = LooseGrid.Arrange(new[] { "a" }, spots, NoAnchors, new[] { Main }, Cell, Array.Empty<RECT>());
        Assert.Equal((Main.Device, 4, 4), Where(r, "a"));
    }

    [Fact]
    public void Two_items_in_one_cell_are_split()
    {
        var spots = new Dictionary<string, LooseSpot> { ["a"] = Spot(Main, 2, 2), ["b"] = Spot(Main, 2, 2) };
        var r = LooseGrid.Arrange(new[] { "a", "b" }, spots, NoAnchors, Screens, Cell, Array.Empty<RECT>());
        Assert.Equal((Main.Device, 2, 2), Where(r, "a"));
        Assert.NotEqual(Where(r, "a"), Where(r, "b"));
    }

    [Fact]
    public void Cells_outside_a_smaller_grid_are_brought_inside()
    {
        var spots = new Dictionary<string, LooseSpot> { ["a"] = Spot(Main, 30, 30) };
        var r = LooseGrid.Arrange(new[] { "a" }, spots, NoAnchors, Screens, Cell, Array.Empty<RECT>());
        Assert.Equal((Main.Device, 9, 4), Where(r, "a"));
    }

    [Fact]
    public void A_full_desktop_leaves_the_rest_without_a_cell()
    {
        var names = Enumerable.Range(0, 80).Select(i => "i" + i).ToList();
        var r = LooseGrid.Arrange(names, new Dictionary<string, LooseSpot>(), NoAnchors, Screens, Cell, Array.Empty<RECT>());
        Assert.Equal(75, r.Count); // 50 + 25 cells
        Assert.Equal(75, r.Values.Select(s => (s.Monitor, s.Col, s.Row)).Distinct().Count());
    }

    [Fact]
    public void The_cell_under_a_point()
    {
        Assert.Equal((Main.Device, 2, 1), Where(new() { ["p"] = LooseGrid.CellAt(Screens, Cell, new POINT(250, 199))! }, "p"));
        Assert.Equal((Side.Device, 0, 0), Where(new() { ["p"] = LooseGrid.CellAt(Screens, Cell, new POINT(1000, 0))! }, "p"));
        // Off every screen: the nearest one, at its edge.
        Assert.Equal((Side.Device, 4, 4), Where(new() { ["p"] = LooseGrid.CellAt(Screens, Cell, new POINT(5000, 5000))! }, "p"));
    }

    [Fact]
    public void New_settings_have_HDE_draw_the_desktop_and_older_ones_keep_Explorers_icons()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        Assert.True(store.Load().DesktopDrawn);

        var path = Path.Combine(temp.Path, "old.json");
        File.WriteAllText(path, """{ "Version": 8, "Gardens": [] }""");
        var old = store.LoadFrom(path)!;
        old.Normalize();
        Assert.Equal(DesktopLook.ExplorerIcons, old.Desktop);
        Assert.False(old.DesktopDrawn);
    }

    [Fact]
    public void Loose_places_are_saved_and_read_back_whatever_the_case()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        var config = new AppConfig { Desktop = DesktopLook.DrawnByHde };
        config.LooseSpots["C:\\Users\\me\\Desktop\\a.txt"] = Spot(Main, 3, 1);
        store.Save(config);

        var back = store.Load();
        back.Normalize();
        Assert.True(back.DesktopDrawn);
        Assert.Equal(3, back.LooseSpots["c:\\users\\ME\\desktop\\A.TXT"].Col);
    }

    [Fact]
    public void Page_wallpapers_follow_the_pages_and_are_kept_from_clean_up()
    {
        var config = new AppConfig { Pages = { "", "Work", "Play" }, PageWallpapers = { "pictures/a.png" } };
        config.Normalize();
        Assert.Equal(new string?[] { "pictures/a.png", null, null }, config.PageWallpapers);
        Assert.Contains("a.png", GardenPictures.UsedBy(config));

        config.Pages.RemoveAt(2);
        config.Normalize();
        Assert.Equal(2, config.PageWallpapers.Count);
    }

    [Fact]
    public void Explorers_own_place_is_saved_with_the_cell()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        var config = new AppConfig();
        config.LooseSpots["x"] = new LooseSpot { Monitor = "m", Col = 1, Row = 2, Explorer = new[] { 37, 205 } };
        store.Save(config);
        Assert.Equal(new[] { 37, 205 }, store.Load().LooseSpots["x"].Explorer);
    }

    [Fact]
    public void Standard_gardens_draw_their_items_while_HDE_draws_the_desktop()
    {
        var g = new GardenModel { Kind = GardenKind.Standard, IconStyle = GardenIconStyle.Desktop };
        try
        {
            GardenModel.DesktopDrawnByHde = true;
            Assert.True(g.DrawsItems);
            Assert.Equal(GardenIconStyle.Desktop, g.IconStyle); // its own choice is kept for Explorer's icons
        }
        finally
        {
            GardenModel.DesktopDrawnByHde = false;
        }
        Assert.False(g.DrawsItems);
    }
}
