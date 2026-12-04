using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

/// <summary>Gardens dropped on each other become tabs; tabs dragged out become gardens; styles are copied.</summary>
public class GardenTabsTests
{
    private static string Name(int i) => $"Tab {i + 1}";

    private static GardenModel Garden(string title, string color, params string[] items)
    {
        var g = new GardenModel { Title = title, Color = color };
        g.Normalize();
        g.Tabs[0].Items.AddRange(items);
        return g;
    }

    [Fact]
    public void Merging_turns_both_gardens_into_named_tabs_and_keeps_the_target_tab_shown()
    {
        var target = Garden("Work", "#1E3A5F", @"C:\D\a.txt");
        var source = Garden("Games", "#5F1E2A", @"C:\D\game.lnk");
        var rules = new List<SortRule>();

        GardenTabs.Merge(source, target, rules, Name);

        Assert.Equal(new[] { "Work", "Games" }, target.Tabs.Select(t => t.Name));
        Assert.Equal(0, target.ActiveTab);
        Assert.Equal(new[] { @"C:\D\a.txt", @"C:\D\game.lnk" }, target.AllItems);
        Assert.Null(target.Tabs[0].Color);
        Assert.Equal("#5F1E2A", target.Tabs[1].Color); // the merged garden keeps its color on its tab
        Assert.Empty(source.Tabs);
    }

    [Fact]
    public void Merging_a_garden_of_the_same_color_leaves_its_tab_without_its_own_color()
    {
        var target = Garden("A", "auto");
        var source = Garden("B", "AUTO");
        GardenTabs.Merge(source, target, new List<SortRule>(), Name);
        Assert.Null(target.Tabs[1].Color);
    }

    [Fact]
    public void Merging_a_garden_with_tabs_brings_all_of_them_and_names_the_unnamed_ones()
    {
        var target = Garden("Main", "auto");
        var source = Garden("Media", "auto", "x");
        source.Tabs.Add(new GardenTab { Name = "Videos", Items = { "y" } });
        source.Tabs.Add(new GardenTab { Items = { "z" } });

        GardenTabs.Merge(source, target, new List<SortRule>(), Name);

        Assert.Equal(new[] { "Main", "Media · Tab 1", "Videos", "Media · Tab 3" }, target.Tabs.Select(t => t.Name));
    }

    [Fact]
    public void Merging_moves_the_rules_to_the_tab_the_garden_became()
    {
        var target = Garden("Work", "auto");
        var source = Garden("Games", "auto");
        var other = new SortRule { Garden = Guid.NewGuid(), Extensions = { ".txt" } };
        var toSource = new SortRule { Garden = source.Id, Extensions = { ".lnk" } };
        var shownTab = source.Tabs[0].Id;

        GardenTabs.Merge(source, target, new List<SortRule> { other, toSource }, Name);

        Assert.Equal(target.Id, toSource.Garden);
        Assert.Equal(shownTab, toSource.Tab);
        Assert.NotEqual(target.Id, other.Garden);
    }

    [Fact]
    public void An_item_in_both_gardens_stays_in_one_tab()
    {
        var target = Garden("A", "auto", @"C:\D\same.txt");
        var source = Garden("B", "auto", @"C:\D\SAME.txt", @"C:\D\other.txt");
        GardenTabs.Merge(source, target, new List<SortRule>(), Name);
        Assert.Equal(2, target.AllItems.Count());
    }

    [Fact]
    public void A_garden_cannot_merge_into_itself()
    {
        var g = Garden("A", "auto", "x");
        GardenTabs.Merge(g, g, new List<SortRule>(), Name);
        Assert.Single(g.Tabs);
    }

    [Fact]
    public void Splitting_a_tab_makes_a_garden_that_looks_like_the_old_one_in_the_tab_color()
    {
        var g = Garden("Main", "#202020", "a");
        g.Opacity = 0.8;
        g.TitleFont = "Georgia";
        g.Tabs.Add(new GardenTab { Name = "Games", Color = "#5F1E2A", Items = { "b" } });
        g.ActiveTab = 1;
        var rule = new SortRule { Garden = g.Id, Tab = g.Tabs[1].Id };

        var created = GardenTabs.Split(g, 1, Name)!;
        GardenTabs.MoveRules(g, created, new List<SortRule> { rule });

        Assert.Equal("Games", created.Title);
        Assert.Equal("#5F1E2A", created.Color);
        Assert.Equal(0.8, created.Opacity);
        Assert.Equal("Georgia", created.TitleFont);
        Assert.Equal(new[] { "b" }, created.AllItems);
        Assert.Null(created.Tabs[0].Color);
        Assert.Equal(new[] { "a" }, g.AllItems);
        Assert.Equal(0, g.ActiveTab); // the shown tab left: the one before it is shown
        Assert.Equal(created.Id, rule.Garden);
    }

    [Fact]
    public void Splitting_another_tab_keeps_the_shown_one()
    {
        var g = Garden("Main", "auto", "a");
        g.Tabs.Add(new GardenTab { Name = "B", Items = { "b" } });
        g.Tabs.Add(new GardenTab { Name = "C", Items = { "c" } });
        g.ActiveTab = 2;

        GardenTabs.Split(g, 0, Name);

        Assert.Equal("C", g.Tabs[g.ActiveTab].Name);
    }

    [Fact]
    public void A_garden_with_one_tab_or_a_portal_cannot_be_split()
    {
        Assert.Null(GardenTabs.Split(Garden("A", "auto", "a"), 0, Name));
        var portal = new GardenModel { Kind = GardenKind.Portal };
        portal.Normalize();
        portal.Tabs.Add(new GardenTab());
        Assert.Null(GardenTabs.Split(portal, 1, Name));
    }

    [Fact]
    public void Pasting_a_style_copies_the_look_but_not_what_the_garden_is()
    {
        var from = new GardenModel
        {
            Title = "From", Color = "#1E4D2B", Opacity = 0.3, Blur = true, TitleFont = "Bahnschrift", TitleSize = 16,
            TitleBold = false, TitleAlign = TitleAlignment.Left, HideTitle = true, TitleOpacity = 0,
            IconStyle = GardenIconStyle.Drawn, View = PortalView.List, IconSize = 64, ShowLabels = false, LabelLines = 1,
            TitleIcon = @"C:\icon.png", Locked = true,
        };
        var standard = new GardenModel { Title = "To" };
        var portal = new GardenModel { Kind = GardenKind.Portal, PortalPath = @"C:\X" };

        var style = GardenStyle.Of(from);
        style.ApplyTo(standard);
        style.ApplyTo(portal);

        Assert.Equal(style, GardenStyle.Of(standard));
        Assert.Equal("To", standard.Title);
        Assert.Null(standard.TitleIcon); // the title icon says what a garden is: not part of its style
        Assert.False(standard.Locked);
        Assert.Equal(GardenIconStyle.Desktop, portal.IconStyle); // portals always draw their folder
        Assert.Equal(PortalView.List, portal.View);
    }

    [Fact]
    public void A_tab_color_round_trips_and_is_left_out_when_not_set()
    {
        var g = Garden("A", "auto", "a");
        g.Tabs.Add(new GardenTab { Name = "B", Color = "#3B1E5F" });
        var json = System.Text.Json.JsonSerializer.Serialize(g);
        var back = System.Text.Json.JsonSerializer.Deserialize<GardenModel>(json)!;

        Assert.Null(back.Tabs[0].Color);
        Assert.Equal("#3B1E5F", back.Tabs[1].Color);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(json, "\"Color\":\"#3B1E5F\"").Count);
    }
}
