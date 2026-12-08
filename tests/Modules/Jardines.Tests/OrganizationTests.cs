using System.Text.Json;
using Jardines.Models;
using Jardines.Native;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Tests;

/// <summary>v0.14: rules on shortcut targets and exact names, times opened, swapping screens, quick-hide options.</summary>
public class OrganizationTests
{
    private static readonly DateTime Now = new(2026, 12, 1);

    private static RuleEngine.Facts Shortcut(string name, string? target) => new(name, false, 1024, Now, target);

    // ------------------------------------------------------------ rules

    [Theory]
    [InlineData("Steam.lnk", "steam", true)]
    [InlineData("Steam.lnk", "Steam.lnk", true)]
    [InlineData("Steam Deck.lnk", "Steam", false)]
    [InlineData("notes.txt", "todo; Notes", true)]
    [InlineData("notes.txt.bak", "notes.txt", true)]
    [InlineData("notes.txt", "note", false)]
    public void Exact_names_match_the_whole_name_with_or_without_extension(string name, string names, bool matches) =>
        Assert.Equal(matches, RuleEngine.MatchesExactName(names, name));

    [Fact]
    public void A_target_rule_catches_every_game_of_a_launcher()
    {
        var rule = new SortRule { TargetPattern = "steam://*", Garden = Guid.NewGuid() };
        Assert.True(RuleEngine.Matches(rule, Shortcut("Portal 2.url", "steam://rungameid/620"), Now));
        Assert.False(RuleEngine.Matches(rule, Shortcut("Docs.url", "https://example.com"), Now));
    }

    [Fact]
    public void A_target_rule_matches_program_paths_with_wildcards()
    {
        var rule = new SortRule { TargetPattern = @"*\Steam\*;*\Epic Games\*", Garden = Guid.NewGuid() };
        Assert.True(RuleEngine.Matches(rule, Shortcut("Game.lnk", @"C:\Program Files (x86)\Steam\steamapps\common\Game\game.exe"), Now));
        Assert.True(RuleEngine.Matches(rule, Shortcut("Other.lnk", @"D:\Epic Games\Other\other.exe -launch"), Now));
        Assert.False(RuleEngine.Matches(rule, Shortcut("Word.lnk", @"C:\Program Files\Microsoft Office\WINWORD.EXE"), Now));
    }

    [Fact]
    public void Things_that_point_nowhere_never_match_a_target_rule()
    {
        var rule = new SortRule { TargetPattern = "*", Garden = Guid.NewGuid() };
        Assert.False(RuleEngine.Matches(rule, new RuleEngine.Facts("report.pdf", false, 10, Now), Now));
        Assert.False(RuleEngine.Matches(rule, new RuleEngine.Facts("Folder", true, 0, Now), Now));
    }

    [Fact]
    public void Exact_names_and_targets_count_as_conditions()
    {
        Assert.True(RuleEngine.HasConditions(new SortRule { ExactNames = "x" }));
        Assert.True(RuleEngine.HasConditions(new SortRule { TargetPattern = "steam://*" }));
        Assert.False(RuleEngine.HasConditions(new SortRule { ExactNames = "  ", TargetPattern = "" }));
    }

    [Fact]
    public void Targets_are_only_read_when_a_rule_that_is_on_needs_them()
    {
        Assert.False(RuleEngine.NeedsTargets(new[] { new SortRule { ExactNames = "x" } }));
        Assert.False(RuleEngine.NeedsTargets(new[] { new SortRule { TargetPattern = "steam://*", Enabled = false } }));
        Assert.True(RuleEngine.NeedsTargets(new[] { new SortRule { TargetPattern = "steam://*" } }));
    }

    [Fact]
    public void An_internet_shortcut_points_to_its_url()
    {
        var lines = new[] { "[{000214A0-0000-0000-C000-000000000046}]", "Prop3=19,0", "[InternetShortcut]", "IDList=", "URL=steam://rungameid/620", "IconIndex=0" };
        Assert.Equal("steam://rungameid/620", ShortcutTarget.ParseUrlFile(lines));
        Assert.Null(ShortcutTarget.ParseUrlFile(new[] { "[Other]", "URL=https://not-this" }));
        Assert.Null(ShortcutTarget.ParseUrlFile(new[] { "[InternetShortcut]", "URL=" }));
    }

    [Fact]
    public void A_real_internet_shortcut_file_is_read()
    {
        var path = Path.Combine(Path.GetTempPath(), $"jardines-test-{Guid.NewGuid():N}.url");
        File.WriteAllLines(path, new[] { "[InternetShortcut]", "URL=https://example.com/page" });
        try
        {
            Assert.Equal("https://example.com/page", ShortcutTarget.Read(path));
            Assert.Equal("https://example.com/page", RuleEngine.Read(path, withTarget: true)?.Target);
            Assert.Null(RuleEngine.Read(path)?.Target); // not asked for
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_real_shortcut_points_to_its_program_and_arguments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"jardines-test-{Guid.NewGuid():N}.lnk");
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path })!;
        link.TargetPath = @"C:\Windows\System32\notepad.exe";
        link.Arguments = "/A";
        link.Save();
        try
        {
            Assert.Equal(@"C:\Windows\System32\notepad.exe /A", ShortcutTarget.Read(path), ignoreCase: true);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Old_rules_have_no_exact_names_or_targets()
    {
        var r = JsonSerializer.Deserialize<SortRule>("""{"Extensions":[".pdf"]}""")!;
        Assert.Null(r.ExactNames);
        Assert.Null(r.TargetPattern);
    }

    // ------------------------------------------------------------ times opened

    [Fact]
    public void Opening_counts_up_ignoring_case_and_follows_renames()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        OpenCounts.Count(counts, @"C:\D\a.txt");
        OpenCounts.Count(counts, @"c:\d\A.TXT");
        Assert.Equal(2, OpenCounts.Of(counts, @"C:\D\a.txt"));

        OpenCounts.Rename(counts, @"C:\D\a.txt", @"C:\D\b.txt");
        Assert.Equal(0, OpenCounts.Of(counts, @"C:\D\a.txt"));
        Assert.Equal(2, OpenCounts.Of(counts, @"C:\D\b.txt"));
    }

    [Fact]
    public void The_least_opened_are_forgotten_past_the_limit()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["keep"] = 50 };
        for (var i = 0; i < OpenCounts.MaxEntries; i++) counts[$"item{i}"] = 1;
        OpenCounts.Count(counts, "new");
        Assert.True(counts.Count <= OpenCounts.MaxEntries);
        Assert.Equal(50, counts["keep"]);
    }

    [Fact]
    public void Counts_read_from_a_file_ignore_case_and_drop_nonsense()
    {
        var c = JsonSerializer.Deserialize<AppConfig>("""{"OpenCounts":{"C:\\a.txt":3,"c:\\A.txt":5,"":2,"C:\\b.txt":-1}}""")!;
        c.Normalize();
        Assert.Equal(5, c.OpenCounts[@"C:\A.TXT"]);
        Assert.Single(c.OpenCounts);
    }

    [Fact]
    public void Sorting_by_times_opened_puts_the_most_opened_first_then_by_name()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [@"C:\d\b.txt"] = 3, [@"C:\d\c.txt"] = 7 };
        var sorted = GardenOptions.Sorted(new[] { @"C:\d\d.txt", @"C:\d\b.txt", @"C:\d\a.txt", @"C:\d\c.txt" }, GardenSort.TimesOpened, counts);
        Assert.Equal(new[] { @"C:\d\c.txt", @"C:\d\b.txt", @"C:\d\a.txt", @"C:\d\d.txt" }, sorted);
    }

    // ------------------------------------------------------------ swapping screens

    private static readonly MonitorInfo Left = new(@"\\.\DISPLAY1", R(0, 0, 1920, 1080), R(0, 0, 1920, 1040), 1.0, true);
    private static readonly MonitorInfo Right = new(@"\\.\DISPLAY2", R(1920, 0, 4480, 1440), R(1920, 0, 4480, 1440), 1.5, false);

    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Theory]
    [InlineData(@"\\.\DISPLAY1", false, @"\\.\DISPLAY2")]
    [InlineData(@"\\.\DISPLAY2", false, null)]
    [InlineData(@"\\.\DISPLAY2", true, @"\\.\DISPLAY1")]
    [InlineData(@"\\.\DISPLAY3", true, null)]
    public void Moving_or_swapping_says_where_each_screen_goes(string device, bool swap, string? expected) =>
        Assert.Equal(expected, ScreenSwap.Target(device, @"\\.\DISPLAY1", @"\\.\DISPLAY2", swap));

    [Fact]
    public void A_garden_moved_to_another_screen_keeps_its_relative_spot_and_size()
    {
        var setup = DisplaySetup.Of(Left, Right);
        var p = new GardenPlacement { Monitor = Left.Device, X = 960, Y = 520, RelX = 0.5, RelY = 0.5, Width = 300, Height = 200 };
        var moved = ScreenSwap.Move(p, Right.Device, setup);
        Assert.Equal(Right.Device, moved.Monitor);
        Assert.Equal((0.5, 0.5), (Math.Round(moved.RelX, 3), Math.Round(moved.RelY, 3)));
        Assert.Equal((300, 200), (moved.Width, moved.Height)); // logical size, whatever the scaling
    }

    [Fact]
    public void A_garden_too_big_for_the_other_screen_is_made_to_fit()
    {
        var setup = DisplaySetup.Of(Left, Right);
        var p = new GardenPlacement { Monitor = Right.Device, RelX = 0.9, RelY = 0.9, Width = 1700, Height = 900 };
        var moved = ScreenSwap.Move(p, Left.Device, setup);
        Assert.True(moved.Width <= 1920 && moved.Height <= 1040);
        Assert.True(moved.X + moved.Width <= 1920 && moved.Y + moved.Height <= 1040);
    }

    [Fact]
    public void A_garden_moved_there_and_back_returns_to_its_spot()
    {
        var setup = DisplaySetup.Of(Left, Right);
        // Fits on the left screen (1920 x 1040 DIPs); the right one is 1707 x 960 DIPs at 150%.
        var p = new GardenPlacement { Monitor = Left.Device, X = 960, Y = 832, RelX = 0.5, RelY = 0.8, Width = 300, Height = 200 };
        var there = ScreenSwap.Move(p, Right.Device, setup);
        Assert.Equal(760, Math.Round(there.Y)); // pushed up to fit
        var back = ScreenSwap.Move(there, Left.Device, setup);
        Assert.Equal((960, 832), (Math.Round(back.X), Math.Round(back.Y)));
    }

    [Fact]
    public void An_icon_goes_to_the_same_relative_spot_of_the_other_screen()
    {
        var at = ScreenSwap.MapPoint(new POINT(960, 520), Left.Work, Right.Work);
        Assert.Equal((1920 + 1280, 720), (at.X, at.Y));
        var corner = ScreenSwap.MapPoint(new POINT(-50, 5000), Left.Work, Right.Work); // off the screen: kept on the other
        Assert.Equal((1920, 1440), (corner.X, corner.Y));
    }

    [Fact]
    public void Icons_moved_to_a_full_screen_stay_where_they_were_rather_than_spill_back()
    {
        // A small screen on the right with room for 2 x 2 icons; 6 icons come from the left one.
        var big = new MonitorInfo("L", R(0, 0, 1000, 600), R(0, 0, 1000, 600), 1, true);
        var small = new MonitorInfo("S", R(1000, 0, 1200, 200), R(1000, 0, 1200, 200), 1, false);
        var icons = Enumerable.Range(0, 6).Select(i => new DesktopIcon($"icon{i}", IntPtr.Zero, new POINT(800, i * 100))).ToList();
        using var snap = new IconSnapshot(icons, new POINT(100, 100), new POINT(0, 0), IntPtr.Zero);
        var plan = IconParking.PlanMoves(snap, icons.Select(i => (i, new POINT(1000, 0), (IReadOnlyList<MonitorInfo>)new[] { small })).ToList(), Array.Empty<RECT>());
        Assert.Equal(4, plan.Count);
        Assert.All(plan, m => Assert.True(m.At.X >= 1000 && m.At.X + 100 <= 1200 && m.At.Y + 100 <= 200, $"{m.At.X},{m.At.Y}"));
        Assert.Equal(4, plan.Select(m => (m.At.X, m.At.Y)).Distinct().Count());
        _ = big;
    }

    [Fact]
    public void Moved_icons_land_on_the_destination_grid_inside_its_work_area()
    {
        var at = ScreenSwap.SnapToGrid(new POINT(1920 + 130, 260), Right.Work, new POINT(76, 99));
        Assert.Equal((1920 + 152, 297), (at.X, at.Y));
        var edge = ScreenSwap.SnapToGrid(new POINT(4480, 1440), Right.Work, new POINT(76, 99));
        Assert.True(edge.X + 76 <= 4480 && edge.Y + 99 <= 1440);
    }

    // ------------------------------------------------------------ quick-hide, docking, peek

    [Fact]
    public void Quick_hide_that_keeps_loose_icons_still_lets_them_be_clicked()
    {
        var icons = new[] { R(10, 10, 80, 100) };
        var p = new POINT(20, 20);
        var hiddenAll = DesktopHitTest.Empty.WithIcons(icons).WithGardens(Array.Empty<RECT>(), Array.Empty<(Guid, RECT)>(), hidden: true, iconsHidden: true);
        var keepsLoose = DesktopHitTest.Empty.WithIcons(icons).WithGardens(Array.Empty<RECT>(), Array.Empty<(Guid, RECT)>(), hidden: true, iconsHidden: false);
        Assert.False(hiddenAll.IsIconAt(p));
        Assert.True(keepsLoose.IsIconAt(p));
        Assert.False(keepsLoose.CanDrawAt(new POINT(500, 500))); // no new gardens while they're hidden
    }

    [Fact]
    public void Older_settings_files_keep_quick_hide_docking_and_peek_as_they_were()
    {
        var c = JsonSerializer.Deserialize<AppConfig>("""{"Version":8,"Gardens":[{"Title":"Old"}]}""")!;
        c.Normalize();
        Assert.False(c.QuickHideKeepsLooseIcons || c.HideWhenDesktopNotInUse || c.PeekTaskbarButton);
        Assert.False(c.Gardens[0].RollUpWhenDocked);
        Assert.Empty(c.OpenCounts);
    }
}
