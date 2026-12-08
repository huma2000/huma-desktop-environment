using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

public class RuleEngineTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0);

    private static RuleEngine.Facts File(string name, long bytes = 1000, int daysOld = 1) =>
        new(name, IsFolder: false, bytes, Now.AddDays(-daysOld));

    private static RuleEngine.Facts Folder(string name, int daysOld = 1) =>
        new(name, IsFolder: true, 0, Now.AddDays(-daysOld));

    private static bool Matches(SortRule rule, RuleEngine.Facts facts) => RuleEngine.Matches(rule, facts, Now);

    // ------------------------------------------------------------ conditions one by one

    [Theory]
    [InlineData("report.pdf", true)]
    [InlineData("REPORT.PDF", true)]
    [InlineData("report.docx", false)]
    [InlineData("pdf", false)]          // no extension at all
    [InlineData("report.pdf.zip", false)] // only the last extension counts
    public void Extensions_match_the_last_extension_ignoring_case(string name, bool expected) =>
        Assert.Equal(expected, Matches(new SortRule { Extensions = { ".pdf" } }, File(name)));

    [Fact]
    public void Extensions_in_the_rule_ignore_case_too() =>
        Assert.True(Matches(new SortRule { Extensions = { ".PDF" } }, File("a.pdf")));

    [Fact]
    public void Any_of_several_extensions_matches()
    {
        var rule = new SortRule { Extensions = { ".jpg", ".png" } };
        Assert.True(Matches(rule, File("a.png")));
        Assert.True(Matches(rule, File("a.jpg")));
        Assert.False(Matches(rule, File("a.gif")));
    }

    [Fact]
    public void A_folder_has_no_extension_even_with_a_dot_in_its_name() =>
        Assert.False(Matches(new SortRule { Extensions = { ".backup" } }, Folder("old.backup")));

    [Fact]
    public void Kind_files_skips_folders_and_kind_folders_skips_files()
    {
        Assert.True(Matches(new SortRule { Kind = RuleKind.Files }, File("a.txt")));
        Assert.False(Matches(new SortRule { Kind = RuleKind.Files }, Folder("a")));
        Assert.True(Matches(new SortRule { Kind = RuleKind.Folders }, Folder("a")));
        Assert.False(Matches(new SortRule { Kind = RuleKind.Folders }, File("a.txt")));
    }

    [Theory]
    [InlineData("invoice*", "Invoice March.pdf", true)]
    [InlineData("invoice*", "My invoice.pdf", false)]       // the pattern covers the whole name
    [InlineData("*invoice*", "My invoice.pdf", true)]
    [InlineData("*.tmp", "draft.TMP", true)]
    [InlineData("report-?.txt", "report-7.txt", true)]
    [InlineData("report-?.txt", "report-12.txt", false)]     // ? is exactly one character
    [InlineData("file(1)*", "file(1) copy.txt", true)]       // regex characters are taken literally
    [InlineData("a+b.txt", "aab.txt", false)]
    [InlineData("x*; *receipt* ", "Taxi receipt.pdf", true)]  // several patterns, spaces trimmed
    [InlineData("x*,y*", "yes.txt", true)]                   // commas separate too
    public void Name_patterns_use_wildcards(string pattern, string name, bool expected) =>
        Assert.Equal(expected, Matches(new SortRule { NamePattern = pattern }, File(name)));

    [Theory]
    [InlineData(@"^\d{4}-\d{2}", "2026-11 budget.xlsx", true)]
    [InlineData(@"^\d{4}-\d{2}", "budget 2026-11.xlsx", false)]
    [InlineData("SCAN", "scan_001.png", true)]   // case-insensitive
    [InlineData("(", "a(b).txt", false)]         // invalid pattern never matches (and doesn't throw)
    public void Regular_expressions_match_the_name(string regex, string name, bool expected) =>
        Assert.Equal(expected, Matches(new SortRule { Regex = regex }, File(name)));

    [Fact]
    public void A_runaway_regex_gives_up_instead_of_freezing()
    {
        // Catastrophic backtracking: without a timeout this would take far longer than a test run.
        var rule = new SortRule { Regex = "^(a+)+$" };
        var started = DateTime.UtcNow;
        Assert.False(Matches(rule, File(new string('a', 40) + "!")));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Dates_in_the_future_count_as_recent_not_old()
    {
        var fromTheFuture = new RuleEngine.Facts("clock-skew.txt", false, 10, Now.AddDays(2));
        Assert.True(Matches(new SortRule { ModifiedWithinDays = 1 }, fromTheFuture));
        Assert.False(Matches(new SortRule { OlderThanDays = 1 }, fromTheFuture));
    }

    [Fact]
    public void Regex_validation()
    {
        Assert.True(RuleEngine.IsValidRegex(@"^\w+\.pdf$"));
        Assert.False(RuleEngine.IsValidRegex("(unclosed"));
        Assert.False(RuleEngine.IsValidRegex("[z-a]"));
    }

    [Theory]
    [InlineData(100L, null, 100 * 1024, true)]   // at the minimum
    [InlineData(100L, null, 100 * 1024 - 1, false)]
    [InlineData(null, 100L, 100 * 1024, true)]   // at the maximum
    [InlineData(null, 100L, 100 * 1024 + 1, false)]
    [InlineData(10L, 20L, 15 * 1024, true)]
    [InlineData(10L, 20L, 25 * 1024, false)]
    [InlineData(0L, null, 0, true)]              // empty files count as 0 KB
    public void Size_limits_are_inclusive_kilobytes(long? min, long? max, long bytes, bool expected) =>
        Assert.Equal(expected, Matches(new SortRule { MinSizeKB = min, MaxSizeKB = max }, File("a.bin", bytes)));

    [Fact]
    public void Size_limits_never_match_folders() =>
        Assert.False(Matches(new SortRule { MaxSizeKB = 1_000_000 }, Folder("a")));

    [Fact]
    public void Large_sizes_do_not_overflow() =>
        Assert.True(Matches(new SortRule { MinSizeKB = 3L * 1024 * 1024 }, File("movie.mkv", 4L * 1024 * 1024 * 1024)));

    [Theory]
    [InlineData(7, 3, true)]
    [InlineData(7, 7, true)]   // exactly N days ago still counts
    [InlineData(7, 8, false)]
    public void Modified_within_days(int within, int daysOld, bool expected) =>
        Assert.Equal(expected, Matches(new SortRule { ModifiedWithinDays = within }, File("a.txt", daysOld: daysOld)));

    [Theory]
    [InlineData(30, 31, true)]
    [InlineData(30, 30, true)]
    [InlineData(30, 29, false)]
    public void Older_than_days(int older, int daysOld, bool expected) =>
        Assert.Equal(expected, Matches(new SortRule { OlderThanDays = older }, File("a.txt", daysOld: daysOld)));

    [Fact]
    public void Date_conditions_apply_to_folders_too() =>
        Assert.True(Matches(new SortRule { OlderThanDays = 10 }, Folder("old", daysOld: 100)));

    // ------------------------------------------------------------ combining

    [Fact]
    public void Every_condition_must_match()
    {
        var rule = new SortRule
        {
            Kind = RuleKind.Files,
            Extensions = { ".pdf" },
            NamePattern = "invoice*",
            MaxSizeKB = 500,
            ModifiedWithinDays = 30,
        };
        Assert.True(Matches(rule, File("invoice 1.pdf", 200 * 1024, 5)));
        Assert.False(Matches(rule, File("invoice 1.docx", 200 * 1024, 5)));  // extension
        Assert.False(Matches(rule, File("receipt 1.pdf", 200 * 1024, 5)));   // name
        Assert.False(Matches(rule, File("invoice 1.pdf", 900 * 1024, 5)));   // size
        Assert.False(Matches(rule, File("invoice 1.pdf", 200 * 1024, 60)));  // date
    }

    [Fact]
    public void A_rule_without_conditions_never_matches()
    {
        var empty = new SortRule();
        Assert.False(RuleEngine.HasConditions(empty));
        Assert.False(Matches(empty, File("a.txt")));
        Assert.False(Matches(empty, Folder("a")));
    }

    [Fact]
    public void Blank_text_conditions_do_not_count_as_conditions()
    {
        var rule = new SortRule { NamePattern = "   ", Regex = "" };
        Assert.False(RuleEngine.HasConditions(rule));
        Assert.False(Matches(rule, File("a.txt")));
    }

    [Fact]
    public void Each_kind_of_condition_counts_on_its_own()
    {
        Assert.True(RuleEngine.HasConditions(new SortRule { Kind = RuleKind.Folders }));
        Assert.True(RuleEngine.HasConditions(new SortRule { Extensions = { ".x" } }));
        Assert.True(RuleEngine.HasConditions(new SortRule { NamePattern = "a*" }));
        Assert.True(RuleEngine.HasConditions(new SortRule { Regex = "a" }));
        Assert.True(RuleEngine.HasConditions(new SortRule { MinSizeKB = 1 }));
        Assert.True(RuleEngine.HasConditions(new SortRule { MaxSizeKB = 1 }));
        Assert.True(RuleEngine.HasConditions(new SortRule { ModifiedWithinDays = 1 }));
        Assert.True(RuleEngine.HasConditions(new SortRule { OlderThanDays = 1 }));
    }

    [Fact]
    public void A_disabled_rule_never_matches() =>
        Assert.False(Matches(new SortRule { Enabled = false, Extensions = { ".pdf" } }, File("a.pdf")));

    // ------------------------------------------------------------ priority

    [Fact]
    public void The_first_matching_rule_wins()
    {
        Guid docs = Guid.NewGuid(), invoices = Guid.NewGuid();
        var rules = new[]
        {
            new SortRule { Garden = invoices, NamePattern = "invoice*" },
            new SortRule { Garden = docs, Extensions = { ".pdf" } },
        };
        Assert.Equal(invoices, RuleEngine.FirstMatch(rules, File("invoice.pdf"), Now, _ => true)?.Garden);
        Assert.Equal(docs, RuleEngine.FirstMatch(rules, File("manual.pdf"), Now, _ => true)?.Garden);
        Assert.Null(RuleEngine.FirstMatch(rules, File("photo.jpg"), Now, _ => true));
    }

    [Fact]
    public void Order_is_priority_so_reordering_changes_the_winner()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var first = new SortRule { Garden = a, Extensions = { ".pdf" } };
        var second = new SortRule { Garden = b, Extensions = { ".pdf" } };
        Assert.Equal(a, RuleEngine.FirstMatch(new[] { first, second }, File("x.pdf"), Now, _ => true)?.Garden);
        Assert.Equal(b, RuleEngine.FirstMatch(new[] { second, first }, File("x.pdf"), Now, _ => true)?.Garden);
    }

    [Fact]
    public void Rules_for_deleted_gardens_and_disabled_rules_are_skipped()
    {
        Guid gone = Guid.NewGuid(), off = Guid.NewGuid(), kept = Guid.NewGuid();
        var rules = new[]
        {
            new SortRule { Garden = gone, Extensions = { ".pdf" } },
            new SortRule { Garden = off, Extensions = { ".pdf" }, Enabled = false },
            new SortRule { Garden = kept, Extensions = { ".pdf" } },
        };
        Assert.Equal(kept, RuleEngine.FirstMatch(rules, File("x.pdf"), Now, id => id != gone)?.Garden);
    }

    // ------------------------------------------------------------ older versions

    [Fact]
    public void Old_extension_lists_become_a_file_rule_and_a_folder_rule()
    {
        var garden = new GardenModel { AutoCollect = new() { ".pdf", "folder", ".docx" } };
        var rules = RuleEngine.FromLegacy(garden);

        Assert.Equal(2, rules.Count);
        Assert.Equal(RuleKind.Files, rules[0].Kind);
        Assert.Equal(new[] { ".pdf", ".docx" }, rules[0].Extensions);
        Assert.Equal(RuleKind.Folders, rules[1].Kind);
        Assert.All(rules, r => Assert.Equal(garden.Id, r.Garden));

        // They behave like the old lists did.
        Assert.True(Matches(rules[0], File("a.docx")));
        Assert.False(Matches(rules[0], Folder("a")));
        Assert.True(Matches(rules[1], Folder("a")));
    }

    [Fact]
    public void Old_lists_with_only_folders_or_only_extensions()
    {
        Assert.Single(RuleEngine.FromLegacy(new GardenModel { AutoCollect = new() { "folder" } }));
        Assert.Single(RuleEngine.FromLegacy(new GardenModel { AutoCollect = new() { ".txt" } }));
        Assert.Empty(RuleEngine.FromLegacy(new GardenModel { AutoCollect = new() }));
        Assert.Empty(RuleEngine.FromLegacy(new GardenModel { AutoCollect = null }));
    }

    // ------------------------------------------------------------ reading real items

    [Fact]
    public void Read_reports_files_with_size_and_date()
    {
        using var temp = new TempFolder();
        var modified = new DateTime(2025, 6, 1, 10, 0, 0);
        var facts = RuleEngine.Read(temp.File("Notes.TXT", 2048, modified));

        Assert.NotNull(facts);
        Assert.Equal("Notes.TXT", facts!.Name);
        Assert.False(facts.IsFolder);
        Assert.Equal(2048, facts.SizeBytes);
        Assert.Equal(".txt", facts.Extension);
        Assert.Equal(modified, facts.Modified);
    }

    [Fact]
    public void Read_reports_folders_even_with_a_trailing_backslash()
    {
        using var temp = new TempFolder();
        var path = temp.Folder("Projects");
        var facts = RuleEngine.Read(path + "\\");

        Assert.NotNull(facts);
        Assert.Equal("Projects", facts!.Name);
        Assert.True(facts.IsFolder);
        Assert.Equal("", facts.Extension);
    }

    [Fact]
    public void Read_returns_nothing_for_missing_items() =>
        Assert.Null(RuleEngine.Read(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid())));

    [Fact]
    public void Real_files_go_through_the_whole_chain()
    {
        using var temp = new TempFolder();
        var garden = Guid.NewGuid();
        var rules = new[] { new SortRule { Garden = garden, Kind = RuleKind.Files, Extensions = { ".csv" }, MinSizeKB = 1 } };

        var big = RuleEngine.Read(temp.File("data.csv", 4096))!;
        var empty = RuleEngine.Read(temp.File("empty.csv", 0))!;
        Assert.Equal(garden, RuleEngine.FirstMatch(rules, big, DateTime.Now, _ => true)?.Garden);
        Assert.Null(RuleEngine.FirstMatch(rules, empty, DateTime.Now, _ => true));
    }

    // ------------------------------------------------------------ descriptions

    [Fact]
    public void Descriptions_name_the_conditions_and_the_garden()
    {
        var text = RuleEngine.Describe(new SortRule
        {
            Kind = RuleKind.Files,
            Extensions = { ".pdf" },
            NamePattern = "inv*",
            Regex = @"\d+",
            MinSizeKB = 2048,
            MaxSizeKB = 3 * 1024 * 1024,
            OlderThanDays = 30,
        }, "Docs");

        Assert.Contains("Files only", text);
        Assert.Contains(".pdf", text);
        Assert.Contains("\"inv*\"", text);
        Assert.Contains(@"/\d+/", text);
        Assert.Contains("≥ 2 MB", text);
        Assert.Contains("≤ 3 GB", text);
        Assert.Contains("older than 30 days", text);
        Assert.EndsWith("→ Docs", text);
    }

    [Fact]
    public void A_rule_without_conditions_says_so() =>
        Assert.Contains("never matches", RuleEngine.Describe(new SortRule(), "Docs"));
}
