using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

/// <summary>Browsing inside a portal: staying in its folder tree, going up, per-folder views, the live search.</summary>
public class PortalBrowsingTests
{
    private const string Root = @"C:\Portal";

    [Theory]
    [InlineData(@"C:\Portal", true)]
    [InlineData(@"C:\Portal\", true)]
    [InlineData(@"C:\portal\Sub", true)]
    [InlineData(@"C:\Portal\Sub\Deeper", true)]
    [InlineData(@"C:\Portal2", false)] // same start, another folder
    [InlineData(@"C:\Other", false)]
    [InlineData(@"C:\", false)]
    public void A_portal_only_browses_its_own_folder_tree(string path, bool inside) =>
        Assert.Equal(inside, PortalBrowsing.IsInside(Root, path));

    [Fact]
    public void A_drive_as_the_portal_folder_contains_its_folders() =>
        Assert.True(PortalBrowsing.IsInside(@"D:\", @"D:\Photos"));

    [Fact]
    public void Up_goes_one_level_and_stops_at_the_portal_folder()
    {
        Assert.Equal(@"C:\Portal\Sub", PortalBrowsing.Parent(Root, @"C:\Portal\Sub\Deeper"));
        Assert.Equal(@"C:\Portal", PortalBrowsing.Parent(Root, @"C:\Portal\Sub"));
        Assert.Null(PortalBrowsing.Parent(Root, Root));
        Assert.Null(PortalBrowsing.Parent(Root, @"C:\Elsewhere\Sub"));
    }

    [Fact]
    public void The_title_says_where_the_portal_is_and_shortens_deep_paths()
    {
        Assert.Equal("Work", PortalBrowsing.Breadcrumb(Root, Root, "Work"));
        Assert.Equal("Work › Sub", PortalBrowsing.Breadcrumb(Root, @"C:\Portal\Sub", "Work"));
        Assert.Equal("Work › Sub › Deeper", PortalBrowsing.Breadcrumb(Root, @"C:\Portal\Sub\Deeper", "Work"));
        Assert.Equal("Work › … › Deepest", PortalBrowsing.Breadcrumb(Root, @"C:\Portal\Sub\Deeper\Deepest", "Work"));
    }

    private static GardenModel Portal() => new() { Kind = GardenKind.Portal, PortalPath = Root, View = PortalView.Icons, IconSize = 64 };

    [Fact]
    public void Each_folder_remembers_its_own_view_and_new_ones_look_like_the_portal()
    {
        var g = Portal();
        PortalBrowsing.Remember(g, @"C:\Portal\Docs", PortalView.Details, 48, new List<double> { 250, 120, 100, 60 });

        Assert.Equal((PortalView.Details, 48), (PortalBrowsing.ViewFor(g, @"c:\portal\docs\").View, PortalBrowsing.ViewFor(g, @"C:\Portal\Docs").IconSize));
        Assert.Equal(250, PortalBrowsing.ViewFor(g, @"C:\Portal\Docs").Columns![0]);
        Assert.Equal((PortalView.Icons, 64), (PortalBrowsing.ViewFor(g, @"C:\Portal\New").View, PortalBrowsing.ViewFor(g, @"C:\Portal\New").IconSize));
        Assert.Equal(PortalView.Icons, g.View); // the portal's own folder didn't change
    }

    [Fact]
    public void The_portal_folder_view_is_the_portal_setting()
    {
        var g = Portal();
        PortalBrowsing.Remember(g, Root, PortalView.List, 32, new List<double> { 300 });
        Assert.Equal(PortalView.List, g.View);
        Assert.Equal(32, g.IconSize);
        Assert.Equal(300, g.ColumnWidths![0]);
        Assert.Empty(g.FolderViews);
    }

    [Fact]
    public void Remembered_folders_are_capped_keeping_the_latest()
    {
        var g = Portal();
        for (var i = 0; i < PortalBrowsing.MaxFolderViews + 10; i++)
            PortalBrowsing.Remember(g, $@"C:\Portal\F{i}", PortalView.List, 48, null);
        PortalBrowsing.Remember(g, @"C:\Portal\F20", PortalView.Details, 48, null); // used again: moves to the end

        Assert.Equal(PortalBrowsing.MaxFolderViews, g.FolderViews.Count);
        Assert.Equal(@"C:\Portal\F20", g.FolderViews[^1].Path);
        Assert.Equal(PortalView.Icons, PortalBrowsing.ViewFor(g, @"C:\Portal\F0").View); // forgotten: like the portal
        Assert.Single(g.FolderViews, v => v.Path == @"C:\Portal\F20");
    }

    [Theory]
    [InlineData("Quarterly report 2026.pdf", "", true)]
    [InlineData("Quarterly report 2026.pdf", "report", true)]
    [InlineData("Quarterly report 2026.pdf", "REPORT", true)]
    [InlineData("Quarterly report 2026.pdf", "2026 quarterly", true)] // every word, any order
    [InlineData("Quarterly report 2026.pdf", "report 2025", false)]
    [InlineData("Quarterly report 2026.pdf", "  ", true)]
    public void The_live_search_keeps_names_with_every_word_typed(string name, string filter, bool shown) =>
        Assert.Equal(shown, PortalBrowsing.Matches(name, filter));

    [Fact]
    public void Browsing_settings_round_trip_and_older_files_browse_in_place()
    {
        var g = Portal();
        g.ReturnHomeOnLeave = true;
        g.BrowseInPlace = false;
        PortalBrowsing.Remember(g, @"C:\Portal\Docs", PortalView.Details, 48, null);
        var back = System.Text.Json.JsonSerializer.Deserialize<GardenModel>(System.Text.Json.JsonSerializer.Serialize(g))!;

        Assert.False(back.BrowseInPlace);
        Assert.True(back.ReturnHomeOnLeave);
        Assert.Equal(PortalView.Details, back.FolderViews.Single().View);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<GardenModel>("""{"Kind":1,"PortalPath":"C:\\X"}""")!.BrowseInPlace);
    }
}
