using System.Text.Json;
using Gardens.Models;
using Gardens.Services;

namespace Gardens.Tests;

/// <summary>v0.16: quick-hide exceptions, rules from an item, tab styles, the menu entries, new settings.</summary>
public class FinishingTouchesTests
{
    // ------------------------------------------------------------ quick-hide exceptions

    [Theory]
    [InlineData("*.website", "Docs", "Docs.website", true)]
    [InlineData("*.website", "Docs", "Docs.url", false)]
    [InlineData("Steam", "Steam", "Steam.lnk", true)] // the extension the desktop hides
    [InlineData("steam", "Steam", "Steam.lnk", true)] // any case
    [InlineData("Recycle Bin", "Recycle Bin", null, true)] // a shell item: only its shown name
    [InlineData("Recycle*; *.pdf", "report", "report.pdf", true)]
    [InlineData("Recycle*; *.pdf", "report", "report.docx", false)]
    [InlineData("", "anything", "anything.txt", false)]
    [InlineData(" ; ", "anything", "anything.txt", false)]
    public void Exceptions_match_the_shown_name_or_the_file_name(string patterns, string shown, string? file, bool matches) =>
        Assert.Equal(matches, QuickHideExceptions.Matches(patterns, shown, file));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ;, ", false)]
    [InlineData("*.lnk", true)]
    public void Any_exceptions(string? patterns, bool any) => Assert.Equal(any, QuickHideExceptions.Any(patterns));

    /// <summary>Links had a blank page for icon in gardens: theirs is only made in a single-threaded apartment, and is missing once its program is gone.</summary>
    [Theory]
    [InlineData("[InternetShortcut]\r\nURL=https://example.com/\r\n")]
    [InlineData("[InternetShortcut]\r\nURL=steam://rungameid/1\r\nIconIndex=0\r\nIconFile=C:\\no\\such\\game.ico\r\n")]
    public void A_link_has_an_icon_also_when_asked_from_a_worker_thread(string content)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("huma-link").FullName;
        try
        {
            var link = System.IO.Path.Combine(folder, "link.url");
            var blank = System.IO.Path.Combine(folder, "file.huma-no-such-kind");
            System.IO.File.WriteAllText(link, content);
            System.IO.File.WriteAllText(blank, "");
            var found = new List<(int Link, int Blank)>();
            foreach (var kind in new[] { ApartmentState.MTA, ApartmentState.STA })
            {
                var thread = new Thread(() => found.Add((ShellInfo.Describe(link).IconIndex, ShellInfo.Describe(blank).IconIndex)));
                thread.SetApartmentState(kind);
                thread.Start();
                Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
            }
            Assert.Equal(2, found.Count);
            Assert.All(found, f => Assert.True(f.Link >= 0 && f.Link != f.Blank, $"{f}"));
            Assert.Equal(found[0], found[1]);
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    [Fact]
    public void Quick_hidden_spots_survive_a_save_and_bad_ones_are_dropped()
    {
        var json = """{ "QuickHiddenAt": { "C:\\Desk\\a.txt": [10, 20], "C:\\Desk\\b.txt": [5], "C:\\DESK\\A.TXT": [11, 21] } }""";
        var config = JsonSerializer.Deserialize<AppConfig>(json)!;
        config.Normalize();

        var spot = Assert.Single(config.QuickHiddenAt!);
        Assert.Equal([11, 21], config.QuickHiddenAt![@"c:\desk\a.txt"]); // any case; the later duplicate wins
        Assert.Equal(@"C:\Desk\a.txt", spot.Key, ignoreCase: true);

        var none = JsonSerializer.Deserialize<AppConfig>("""{ "QuickHiddenAt": { "x": [1] } }""")!;
        none.Normalize();
        Assert.Null(none.QuickHiddenAt);
        Assert.DoesNotContain("QuickHiddenAt", JsonSerializer.Serialize(none)); // not written when there's nothing
    }

    [Theory]
    [InlineData("shell:::{645FF040-5081-101B-9F08-00AA002F954E}")]
    [InlineData("::{645FF040-5081-101B-9F08-00AA002F954E}")]
    public void Shell_items_have_their_shown_name_not_their_id(string recycleBin)
    {
        var (name, _, icon) = ShellInfo.Describe(recycleBin);
        Assert.DoesNotContain("645FF040", name); // "Recycle Bin", in the system's language
        Assert.True(icon >= 0);
    }

    // ------------------------------------------------------------ rules from an item

    [Theory]
    [InlineData("steam://rungameid/570", "steam://*")]
    [InlineData("com.epicgames.launcher://apps/Fortnite?action=launch", "com.epicgames.launcher://*")]
    [InlineData("https://example.com/docs/page", "https://example.com/*")]
    [InlineData("https://example.com", "https://example.com/*")]
    [InlineData(@"C:\Games\Game.exe -windowed", @"C:\Games\Game.exe*")]
    [InlineData(@"C:\Tools\tool.exe", @"C:\Tools\tool.exe*")]
    [InlineData(@"D:\Docs\notes.txt", @"D:\Docs\notes.txt*")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Shortcut_targets_become_patterns_for_things_like_them(string? target, string? pattern) =>
        Assert.Equal(pattern, RuleFromItem.TargetPattern(target));

    [Fact]
    public void A_file_suggests_its_type_then_its_name()
    {
        var s = RuleFromItem.For(@"C:\Desk\Invoice March.PDF", isFolder: false, target: null);

        Assert.Equal(2, s.Count);
        Assert.Equal([".pdf"], s[0].Rule.Extensions);
        Assert.Equal(RuleKind.Files, s[0].Rule.Kind);
        Assert.Equal("Invoice March.PDF", s[1].Rule.ExactNames);
    }

    [Fact]
    public void A_shortcut_suggests_what_it_opens_not_every_shortcut()
    {
        var s = RuleFromItem.For(@"C:\Desk\Dota 2.url", isFolder: false, target: "steam://rungameid/570");

        Assert.Equal(2, s.Count);
        Assert.Equal("steam://*", s[0].Rule.TargetPattern);
        Assert.Empty(s[0].Rule.Extensions);
        Assert.Equal("Dota 2.url", s[1].Rule.ExactNames);
    }

    [Fact]
    public void A_shortcut_that_cant_be_read_falls_back_to_its_type()
    {
        var s = RuleFromItem.For(@"C:\Desk\Broken.lnk", isFolder: false, target: null);
        Assert.Equal([".lnk"], s[0].Rule.Extensions);
    }

    [Fact]
    public void A_folder_suggests_every_folder()
    {
        var s = RuleFromItem.For(@"C:\Desk\Projects\", isFolder: true, target: null);

        Assert.Equal(RuleKind.Folders, s[0].Rule.Kind);
        Assert.Equal("Projects", s[1].Rule.ExactNames);
    }

    [Fact]
    public void Suggested_rules_match_the_item_they_came_from()
    {
        var now = new DateTime(2026, 12, 4);
        foreach (var (path, folder, target) in new[]
                 {
                     (@"C:\Desk\a.pdf", false, (string?)null),
                     (@"C:\Desk\Dota 2.url", false, "steam://rungameid/570"),
                     (@"C:\Desk\Game.lnk", false, @"C:\Games\Game.exe -windowed"),
                     (@"C:\Desk\Projects", true, null),
                 })
        {
            var facts = new RuleEngine.Facts(Path.GetFileName(path), folder, 1024, now, target);
            foreach (var s in RuleFromItem.For(path, folder, target))
                Assert.True(RuleEngine.Matches(s.Rule, facts, now), $"{s.Text} should match {path}");
        }
    }

    // ------------------------------------------------------------ menu entries

    [Fact]
    public void Menu_entries_apply_only_to_the_desktop_folders()
    {
        var aqs = ShellMenuEntries.AppliesToFolders(@"C:\Users\me\Desktop\", @"C:\Users\Public\Desktop", @"c:\users\me\desktop", "");
        Assert.Equal(@"System.ItemFolderPathDisplay:=""C:\Users\me\Desktop"" OR System.ItemFolderPathDisplay:=""C:\Users\Public\Desktop""", aqs);
    }

    // ------------------------------------------------------------ styles and settings

    [Fact]
    public void Copy_style_carries_the_tab_style()
    {
        var from = new GardenModel { TabStyle = TabStyle.Rounded };
        var to = new GardenModel();

        GardenStyle.Of(from).ApplyTo(to);

        Assert.Equal(TabStyle.Rounded, to.TabStyle);
    }

    [Fact]
    public void Older_settings_get_the_new_defaults()
    {
        var config = JsonSerializer.Deserialize<AppConfig>("""{ "Gardens": [ { "Title": "Old" } ] }""")!;
        config.Normalize();

        Assert.False(config.Shortcuts.ClickOpensRolledUp);
        Assert.Equal(PeekBackground.None, config.PeekBackground); // as peeking always looked
        Assert.True(config.AutoHideScrollbars);
        Assert.True(config.ShellMenuEntries);
        Assert.Equal("", config.QuickHideExceptions);
        Assert.Null(config.QuickHiddenAt);
        Assert.Equal(TabStyle.Flat, config.Gardens[0].TabStyle);
    }

    [Fact]
    public void Every_new_text_is_translated()
    {
        foreach (var key in new[]
                 {
                     "ShortcutClickOpens", "QuickHideExceptions", "QuickHideExceptionsHint", "PeekBackground", "PeekBackgroundNone",
                     "PeekBackgroundDim", "PeekBackgroundBlur", "AutoHideScrollbars", "DebugPackageMenu", "DebugPackageConfirm",
                     "DebugPackageFailed", "TabMenuTooltip", "TabStyleMenu", "TabStyleMenuOnly", "RuleFromItemMenu", "RuleLikeTarget",
                     "DesktopMenuSettings", "ShellMenuEntries", "ShellMenuEntriesHint",
                 }.Concat(GardenOptions.TabStyles.Select(t => t.Key)))
        {
            Assert.NotEqual(key, Loc.Get(key)); // English exists
            try
            {
                Loc.SetLanguage("es");
                Assert.NotEqual(key, Loc.Get(key));
            }
            finally
            {
                Loc.SetLanguage("en");
            }
        }
    }
}
