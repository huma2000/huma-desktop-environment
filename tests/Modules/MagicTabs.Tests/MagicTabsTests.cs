using MagicTabs.Models;
using MagicTabs.Services;

namespace MagicTabs.Tests;

public class MagicTabsTests
{
    private static readonly IntPtr A = new(0x10), B = new(0x20), C = new(0x30);

    [Fact]
    public void Tabs_step_round_the_ends()
    {
        Assert.Equal(1, GroupLogic.Step(3, 0, 1));
        Assert.Equal(0, GroupLogic.Step(3, 2, 1));
        Assert.Equal(2, GroupLogic.Step(3, 0, -1));
        Assert.Equal(-1, GroupLogic.Step(0, 0, 1));
    }

    [Fact]
    public void The_tab_in_front_leaving_hands_the_front_to_the_next_one()
    {
        var members = new List<IntPtr> { A, B, C };
        Assert.Equal(A, GroupLogic.FrontAfterRemoving(members, B, A)); // not the front: no change
        Assert.Equal(C, GroupLogic.FrontAfterRemoving(members, B, B)); // the one after it
        Assert.Equal(B, GroupLogic.FrontAfterRemoving(members, C, C)); // the last: the one before
        Assert.Equal(IntPtr.Zero, GroupLogic.FrontAfterRemoving(new List<IntPtr> { A }, A, A));
    }

    [Fact]
    public void Tabs_move_along_the_strip()
    {
        var list = new List<IntPtr> { A, B, C };
        GroupLogic.Move(list, 0, 2);
        Assert.Equal(new[] { B, C, A }, list);
        GroupLogic.Move(list, 2, 0);
        Assert.Equal(new[] { A, B, C }, list);
        GroupLogic.Move(list, 5, 0); // out of range: nothing
        Assert.Equal(new[] { A, B, C }, list);
        Assert.Equal(0, GroupLogic.TabAt(-10, 100, 3));
        Assert.Equal(1, GroupLogic.TabAt(150, 100, 3));
        Assert.Equal(2, GroupLogic.TabAt(900, 100, 3));
    }

    [Fact]
    public void Tabs_share_the_width_when_they_dont_fit()
    {
        Assert.Equal(200, GroupLogic.TabWidth(2, 1000, 200, 50));
        Assert.Equal(100, GroupLogic.TabWidth(10, 1000, 200, 50));
        Assert.Equal(50, GroupLogic.TabWidth(40, 1000, 200, 50)); // never narrower than the least
    }

    [Fact]
    public void Rules_find_a_program_unless_it_is_never_grouped()
    {
        var rules = new List<GroupRule> { new() { Program = "notepad.exe" }, new() { Program = "code.exe", Mode = RuleMode.IntoGroup, Group = "Work" } };
        Assert.Equal(RuleMode.WithEachOther, GroupLogic.RuleFor("NOTEPAD.EXE", rules, Array.Empty<string>())?.Mode);
        Assert.Equal("Work", GroupLogic.RuleFor("code.exe", rules, Array.Empty<string>())?.Group);
        Assert.Null(GroupLogic.RuleFor("notepad.exe", rules, new[] { "Notepad.exe" }));
        Assert.Null(GroupLogic.RuleFor("calc.exe", rules, Array.Empty<string>()));
        Assert.Null(GroupLogic.RuleFor(null, rules, Array.Empty<string>()));
    }

    [Fact]
    public void A_window_covers_another_exactly_whatever_its_invisible_borders()
    {
        // The target's drawn frame; the window has 7-pixel invisible borders on the sides and bottom.
        var to = GroupLogic.Cover((100, 50, 900, 650), (0, 0, 414, 307), (7, 0, 407, 300));
        Assert.Equal((93, 50, 814, 607), to);
    }

    [Fact]
    public void The_window_in_front_grows_only_when_a_tab_cannot_be_as_small()
    {
        var front = (100, 100, 586, 443); // 486x343
        // All the same size, or a pixel off (rounding): nothing to do.
        Assert.Null(GroupLogic.Fit(front, new[] { (100, 100, 587, 444) }));
        // Smaller ones (they can't grow) are hidden behind it anyway.
        Assert.Null(GroupLogic.Fit(front, new[] { (100, 100, 400, 300) }));
        // One that won't go below 686x493: the biggest each way.
        Assert.Equal((686, 493), GroupLogic.Fit(front, new[] { (100, 100, 786, 593), (100, 100, 500, 300) }));
        Assert.Equal((486, 500), GroupLogic.Fit(front, new[] { (100, 100, 586, 600) }));
    }

    [Fact]
    public void Groups_from_before_a_restart_keep_the_windows_still_there()
    {
        var live = new LiveGroup
        {
            Name = "Work", Front = 2,
            Members = { new() { Window = 0x10, ProcessId = 1 }, new() { Window = 0x20, ProcessId = 2 }, new() { Window = 0x30, ProcessId = 3 } },
        };
        var found = GroupLogic.StillThere(live, (hwnd, pid) => hwnd != B);
        Assert.NotNull(found);
        Assert.Equal(new[] { A, C }, found.Value.Members);
        Assert.Equal(C, found.Value.Front);
        // The window in front gone: the first one is.
        Assert.Equal(A, GroupLogic.StillThere(live, (hwnd, pid) => hwnd != C)!.Value.Front);
        // One left is no group; a window now another process's isn't the same window.
        Assert.Null(GroupLogic.StillThere(live, (hwnd, pid) => hwnd == A));
        Assert.Null(GroupLogic.StillThere(live, (hwnd, pid) => pid == 1));
    }

    [Fact]
    public void Saved_groups_get_a_free_name()
    {
        Assert.Equal("Group", GroupLogic.FreeName("Group", Array.Empty<string>()));
        Assert.Equal("Group 3", GroupLogic.FreeName("Group", new[] { "group", "Group 2" }));
    }

    [Fact]
    public void Settings_are_made_sound_and_come_back_as_saved()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-groups-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TabsStore(folder);
            var fresh = store.Load();
            Assert.True(fresh.GroupByDragging);
            Assert.Equal(TabsSettings.DefaultNext, fresh.NextTabKeys);

            var s = new TabsSettings
            {
                JoinDelayMilliseconds = 99999,
                Rules = { new() { Program = " notepad.exe " }, new() { Program = "" }, new() { Program = "code.exe", Mode = RuleMode.IntoGroup, Group = " " } },
                Never = { "a.exe", "A.EXE", " " },
                Saved = { new() { Name = "Work", Members = { new() { Program = @"C:\a.exe" }, new() { Program = "" } } }, new() { Name = "" } },
                Live = { new() { Members = { new() { Window = 1 } } } },
            }.Normalize();
            Assert.Equal(TabsSettings.MaxDelay, s.JoinDelayMilliseconds);
            Assert.Equal(new[] { "notepad.exe", "code.exe" }, s.Rules.Select(r => r.Program));
            Assert.Equal(RuleMode.WithEachOther, s.Rules[1].Mode); // into a group with no name: with its own windows
            Assert.Single(s.Never);
            Assert.Single(s.Saved);
            Assert.Single(s.Saved[0].Members);
            Assert.Empty(s.Live); // a group of one isn't one

            s.Tabs = TabsPlace.TitleBar;
            store.Save(s);
            var back = store.Load();
            Assert.Equal(TabsPlace.TitleBar, back.Tabs);
            Assert.Equal("Work", back.Saved[0].Name);

            File.WriteAllText(store.FilePath, "{ not json");
            Assert.True(store.Load().GroupByDragging); // damaged: the defaults
            Assert.Single(Directory.GetFiles(folder, "magictabs.broken*"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_module_has_its_strings_in_both_languages()
    {
        var assembly = typeof(GroupLogic).Assembly;
        var english = new System.Resources.ResourceManager("MagicTabs.Resources.Strings", assembly);
        Assert.Equal("Magic tabs", english.GetString("TabsPageTitle", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Pestañas mágicas", english.GetString("TabsPageTitle", new System.Globalization.CultureInfo("es")));
    }
}
