using Jardines.Models;

namespace Jardines.Tests;

/// <summary>The config model: defaults, tabs, and what <c>Normalize</c> fixes or moves.</summary>
[Collection("DesktopLook")] // LooseGridTests switches GardenModel.DesktopDrawnByHde for a moment
public class ConfigModelTests
{
    // ------------------------------------------------------------ defaults

    [Fact]
    public void A_new_config_has_sensible_defaults()
    {
        var c = new AppConfig();
        Assert.Equal("auto", c.Language);
        Assert.Equal(AppTheme.Auto, c.Theme);
        Assert.True(c.PushIconsAside);
        Assert.True(c.SnapToEdges);
        Assert.True(c.SnapToGardens);
        Assert.False(c.SnapToGrid);
        Assert.True(c.WheelSwitchesPages);
        Assert.Empty(c.Gardens);
        Assert.Empty(c.Rules);
        Assert.False(c.IconsHiddenByJardines);
        Assert.False(c.IconsParkedByJardines);
    }

    [Fact]
    public void Default_shortcuts()
    {
        var s = new ShortcutSettings();
        Assert.Equal("Win+Alt+Space", s.Peek);
        Assert.Equal("Win+Alt+J", s.Search);
        Assert.Equal("Win+Alt+PageDown", s.NextPage);
        Assert.Equal("Win+Alt+PageUp", s.PreviousPage);
        Assert.Equal("", s.ToggleGardens);
        Assert.Equal("", s.NewGarden);
        Assert.Equal("", s.OpenSettings);
        Assert.Equal("Escape", s.EndPeek);
        Assert.Equal("Enter", s.SearchOpen);
        Assert.Equal("Alt+Enter", s.SearchReveal);
        Assert.Equal("Escape", s.SearchClose);

        Assert.True(s.QuickHide.Enabled);
        Assert.Equal(MouseButtonChoice.Left, s.QuickHide.Button);
        Assert.Equal(ClickKind.DoubleClick, s.QuickHide.Click);
        Assert.Equal("Ctrl", s.QuickHide.Modifiers);

        Assert.True(s.DrawGarden.Enabled);
        Assert.Equal(MouseButtonChoice.Right, s.DrawGarden.Button);
        Assert.Equal("", s.DrawGarden.Modifiers);

        Assert.Equal("Alt", s.FreeMoveModifiers);
        Assert.Equal("Ctrl", s.DropCopyModifiers);
        Assert.Equal("Shift", s.DropMoveModifiers);
        Assert.Equal(TitleDoubleClickAction.RollUp, s.TitleDoubleClick);
        Assert.Equal(TabDoubleClickAction.Rename, s.TabDoubleClick);
    }

    [Fact]
    public void A_new_garden_has_sensible_defaults()
    {
        var g = new GardenModel();
        Assert.Equal(GardenKind.Standard, g.Kind);
        Assert.Equal("auto", g.Color);
        Assert.Equal(GardenIconStyle.Desktop, g.IconStyle);
        Assert.Equal(GardenOverflow.Grow, g.Overflow);
        Assert.False(g.Locked);
        Assert.False(g.DrawsItems);
    }

    // ------------------------------------------------------------ garden: computed settings

    [Fact]
    public void A_locked_garden_scrolls_instead_of_growing()
    {
        var g = new GardenModel { Overflow = GardenOverflow.Grow };
        Assert.Equal(GardenOverflow.Grow, g.EffectiveOverflow);
        g.Locked = true;
        Assert.Equal(GardenOverflow.Scroll, g.EffectiveOverflow);
        Assert.Equal(GardenOverflow.Grow, g.Overflow); // the choice itself is kept for when it's unlocked
    }

    [Fact]
    public void Portals_and_drawn_gardens_draw_their_items()
    {
        Assert.True(new GardenModel { Kind = GardenKind.Portal }.DrawsItems);
        Assert.True(new GardenModel { IconStyle = GardenIconStyle.Drawn }.DrawsItems);
        Assert.False(new GardenModel { IconStyle = GardenIconStyle.Desktop }.DrawsItems);
    }

    // ------------------------------------------------------------ garden: tabs

    [Fact]
    public void A_garden_always_has_a_tab()
    {
        var g = new GardenModel();
        Assert.Empty(g.Items);
        Assert.Single(g.Tabs);
    }

    [Fact]
    public void Items_from_older_versions_go_into_the_first_tab()
    {
        var g = new GardenModel { LegacyItems = new() { @"C:\Desk\a.txt", @"C:\Desk\b.txt" } };
        g.Normalize();
        Assert.Single(g.Tabs);
        Assert.Equal(new[] { @"C:\Desk\a.txt", @"C:\Desk\b.txt" }, g.Tabs[0].Items);
        Assert.Null(g.LegacyItems);
    }

    [Fact]
    public void Old_items_are_merged_into_existing_tabs_without_duplicates()
    {
        var g = new GardenModel
        {
            Tabs = { new GardenTab { Items = { @"C:\Desk\a.txt" } } },
            LegacyItems = new() { @"c:\desk\A.TXT", @"C:\Desk\new.txt" },
        };
        g.Normalize();
        Assert.Equal(new[] { @"C:\Desk\a.txt", @"C:\Desk\new.txt" }, g.Tabs[0].Items);
        Assert.Null(g.LegacyItems);
    }

    [Fact]
    public void Items_is_the_shown_tab_and_editing_it_edits_that_tab()
    {
        var g = new GardenModel { Tabs = { new GardenTab { Items = { "a" } }, new GardenTab { Items = { "b", "c" } } } };
        Assert.Equal(new[] { "a" }, g.Items);

        g.ActiveTab = 1;
        Assert.Equal(new[] { "b", "c" }, g.Items);
        g.Items.Add("d");
        Assert.Equal(new[] { "b", "c", "d" }, g.Tabs[1].Items);
    }

    [Fact]
    public void AllItems_and_InactiveItems()
    {
        var g = new GardenModel
        {
            Tabs = { new GardenTab { Items = { "a" } }, new GardenTab { Items = { "b" } }, new GardenTab { Items = { "c" } } },
            ActiveTab = 1,
        };
        Assert.Equal(new[] { "a", "b", "c" }, g.AllItems);
        Assert.Equal(new[] { "a", "c" }, g.InactiveItems);
    }

    [Fact]
    public void TabContaining_ignores_case()
    {
        var second = new GardenTab { Items = { @"C:\Desk\Report.pdf" } };
        var g = new GardenModel { Tabs = { new GardenTab(), second } };
        Assert.Same(second, g.TabContaining(@"c:\desk\report.PDF"));
        Assert.Null(g.TabContaining(@"C:\Desk\other.pdf"));
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(1, 1)]
    [InlineData(9, 1)]
    public void An_active_tab_out_of_range_is_brought_back(int stored, int expected)
    {
        var g = new GardenModel { Tabs = { new GardenTab(), new GardenTab() }, ActiveTab = stored };
        g.Normalize();
        Assert.Equal(expected, g.ActiveTab);
        _ = g.Items; // never throws
    }

    // ------------------------------------------------------------ config: pages and ranges

    [Fact]
    public void Normalize_adds_a_first_page_and_keeps_indexes_in_range()
    {
        var c = new AppConfig
        {
            CurrentPage = 5,
            Gardens = { new GardenModel { Page = 3 }, new GardenModel { Page = -1 } },
        };
        c.Normalize();
        Assert.Single(c.Pages);
        Assert.Equal(0, c.CurrentPage);
        Assert.All(c.Gardens, g => Assert.Equal(0, g.Page));
    }

    [Fact]
    public void Gardens_keep_valid_pages()
    {
        var c = new AppConfig { Pages = { "Home", "Work", "Games" }, CurrentPage = 2, Gardens = { new GardenModel { Page = 1 } } };
        c.Normalize();
        Assert.Equal(2, c.CurrentPage);
        Assert.Equal(1, c.Gardens[0].Page);
    }

    [Fact]
    public void Normalize_gives_every_garden_a_tab()
    {
        var c = new AppConfig { Gardens = { new GardenModel(), new GardenModel { LegacyItems = new() { "x" } } } };
        c.Normalize();
        Assert.All(c.Gardens, g => Assert.NotEmpty(g.Tabs));
        Assert.Equal(new[] { "x" }, c.Gardens[1].Items);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 3)]
    [InlineData(99, 10)]
    public void Wheel_rows_stay_between_1_and_10(int stored, int expected)
    {
        var c = new AppConfig { Shortcuts = { WheelRowsPerNotch = stored } };
        c.Normalize();
        Assert.Equal(expected, c.Shortcuts.WheelRowsPerNotch);
    }

    [Theory]
    [InlineData(-50, 0)]
    [InlineData(400, 400)]
    [InlineData(99999, 3000)]
    public void Hover_delay_stays_reasonable(int stored, int expected)
    {
        var c = new AppConfig { Shortcuts = { HoverDelayMs = stored } };
        c.Normalize();
        Assert.Equal(expected, c.Shortcuts.HoverDelayMs);
    }

    [Fact]
    public void Missing_shortcut_sections_are_filled_in()
    {
        var c = new AppConfig { Shortcuts = null! };
        c.Normalize();
        Assert.NotNull(c.Shortcuts);

        var d = new AppConfig { Shortcuts = { QuickHide = null!, DrawGarden = null! } };
        d.Normalize();
        Assert.NotNull(d.Shortcuts.QuickHide);
        Assert.Equal(MouseButtonChoice.Right, d.Shortcuts.DrawGarden.Button);
    }

    // ------------------------------------------------------------ config: settings from older versions

    [Theory]
    [InlineData(QuickHideTrigger.CtrlDoubleClick, true, "Ctrl")]
    [InlineData(QuickHideTrigger.ShiftDoubleClick, true, "Shift")]
    [InlineData(QuickHideTrigger.AltDoubleClick, true, "Alt")]
    [InlineData(QuickHideTrigger.DoubleClick, true, "")]
    [InlineData(QuickHideTrigger.Off, false, "")]
    public void The_old_quick_hide_choice_becomes_a_gesture(QuickHideTrigger old, bool enabled, string modifiers)
    {
        var c = new AppConfig { QuickHideTrigger = old };
        c.Normalize();
        var q = c.Shortcuts.QuickHide;
        Assert.Equal(enabled, q.Enabled);
        Assert.Equal(modifiers, q.Modifiers);
        Assert.Equal(MouseButtonChoice.Left, q.Button);
        Assert.Equal(ClickKind.DoubleClick, q.Click);
        Assert.Null(c.QuickHideTrigger);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_old_draw_toggle_becomes_the_draw_gesture_switch(bool old)
    {
        var c = new AppConfig { DrawToCreate = old };
        c.Normalize();
        Assert.Equal(old, c.Shortcuts.DrawGarden.Enabled);
        Assert.Null(c.DrawToCreate);
    }

    [Fact]
    public void Old_shortcuts_are_kept_and_missing_ones_keep_their_defaults()
    {
        var c = new AppConfig { Hotkeys = new HotkeySettings { Peek = "Ctrl+F9", NextPage = "" } };
        c.Normalize();
        Assert.Equal("Ctrl+F9", c.Shortcuts.Peek);
        Assert.Equal("", c.Shortcuts.NextPage);          // switched off on purpose: stays off
        Assert.Equal("Win+Alt+J", c.Shortcuts.Search);   // never set: default
        Assert.Null(c.Hotkeys);
    }

    [Fact]
    public void Migrating_twice_changes_nothing()
    {
        var c = new AppConfig { QuickHideTrigger = QuickHideTrigger.AltDoubleClick };
        c.Normalize();
        c.Shortcuts.QuickHide.Modifiers = "Ctrl+Shift"; // the user changes it afterwards
        c.Normalize();
        Assert.Equal("Ctrl+Shift", c.Shortcuts.QuickHide.Modifiers);
    }

    [Fact]
    public void Only_widget_gardens_carry_widgets_and_keep_them()
    {
        var standard = new GardenModel { Widgets = new() { new Huma.Core.Widgets.WidgetSettings() } };
        standard.Normalize();
        Assert.Null(standard.Widgets);

        var widgets = new GardenModel { Kind = GardenKind.Widgets };
        widgets.Normalize();
        Assert.NotNull(widgets.Widgets);
        widgets.Widgets!.Add(new Huma.Core.Widgets.WidgetSettings { Kind = Huma.Core.Widgets.WidgetKind.Volume });
        widgets.Widgets.Add(new Huma.Core.Widgets.WidgetSettings { Kind = Huma.Core.Widgets.WidgetKind.Clock, Seconds = true });
        Assert.Null(widgets.NewItemsDays);

        var json = System.Text.Json.JsonSerializer.Serialize(widgets);
        var back = System.Text.Json.JsonSerializer.Deserialize<GardenModel>(json)!;
        Assert.Equal(GardenKind.Widgets, back.Kind);
        Assert.Equal(new[] { Huma.Core.Widgets.WidgetKind.Volume, Huma.Core.Widgets.WidgetKind.Clock }, back.Widgets!.Select(w => w.Kind));
        Assert.True(back.Widgets![1].Seconds);
        Assert.DoesNotContain("\"Widgets\"", System.Text.Json.JsonSerializer.Serialize(standard)); // other gardens write none
    }
}
