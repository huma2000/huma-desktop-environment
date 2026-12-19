using Gardens.Models;
using Gardens.Services;

namespace Gardens.Tests;

/// <summary>The first-run setup: which garden each desktop item goes to, and where the gardens go.</summary>
public class DesktopSetupTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 12, 0, 0);

    private static RuleEngine.Facts File(string name) => new(name, IsFolder: false, 1000, Now.AddDays(-1));

    private static string? KindOf(RuleEngine.Facts f) => DesktopSetup.Classify(f, Now)?.Key;

    [Theory]
    [InlineData("Projects", true, "Folders")]
    [InlineData("Firefox.lnk", false, "Apps")]
    [InlineData("tool.EXE", false, "Apps")]
    [InlineData("News.url", false, "Links")]
    [InlineData("report.pdf", false, "Documents")]
    [InlineData("budget.xlsx", false, "Documents")]
    [InlineData("notes.txt", false, "Documents")]
    [InlineData("photo.JPG", false, "Images")]
    [InlineData("song.mp3", false, "Media")]
    [InlineData("clip.mp4", false, "Media")]
    [InlineData("backup.zip", false, "Archives")]
    [InlineData("setup.msi", false, "Archives")]
    [InlineData("data.xyz", false, "Other")]
    [InlineData("README", false, "Other")] // no extension: still a file
    public void Every_item_has_one_kind(string name, bool folder, string expected) =>
        Assert.Equal(expected, KindOf(folder ? new RuleEngine.Facts(name, true, 0, Now) : File(name)));

    [Fact]
    public void A_folder_with_a_dot_in_its_name_is_still_a_folder() =>
        Assert.Equal("Folders", KindOf(new RuleEngine.Facts("v1.2.pdf", true, 0, Now)));

    [Fact]
    public void Each_kinds_rule_sorts_new_items_the_same_way_as_the_wizard()
    {
        // The rule made for a kind must take what Classify put there (and the catch-all comes last,
        // so rules added in this order never let it take items meant for the others).
        var samples = new[] { "a.lnk", "a.url", "a.pdf", "a.png", "a.mp3", "a.zip", "a.xyz" };
        foreach (var name in samples)
        {
            var kind = DesktopSetup.Classify(File(name), Now)!;
            var rules = DesktopSetup.Categories.Where(c => !c.Windows).Select(c => c.RuleFor(Guid.NewGuid())).ToList();
            var first = RuleEngine.FirstMatch(rules, File(name), Now, _ => true)!;
            Assert.Equal(kind.Kind, first.Kind);
            Assert.Equal(kind.Extensions, first.Extensions);
        }
        Assert.Equal("Other", DesktopSetup.Categories[^1].Key);
    }

    [Fact]
    public void Every_kind_has_a_rule_with_conditions()
    {
        foreach (var c in DesktopSetup.Categories.Where(c => !c.Windows))
            Assert.True(RuleEngine.HasConditions(c.RuleFor(Guid.NewGuid())), c.Key);
    }

    [Fact]
    public void No_extension_is_claimed_by_two_kinds()
    {
        var all = DesktopSetup.Categories.SelectMany(c => c.Extensions).ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, e => Assert.StartsWith(".", e));
    }

    [Fact]
    public void Group_lists_every_kind_and_sorts_items_by_name()
    {
        var paths = new[] { "::{645FF040-5081-101B-9F08-00AA002F954E}", @"C:\D\b.pdf", @"C:\D\A.pdf", @"C:\D\Work", @"C:\D\gone.txt" };
        RuleEngine.Facts? Read(string p) => p switch
        {
            @"C:\D\Work" => new RuleEngine.Facts("Work", true, 0, Now),
            @"C:\D\gone.txt" => null, // deleted meanwhile: left out
            _ => File(System.IO.Path.GetFileName(p)),
        };

        var groups = DesktopSetup.Group(paths, Read, Now);

        Assert.Equal(DesktopSetup.Categories.Length, groups.Count);
        Assert.Equal(new[] { @"C:\D\Work" }, groups.Single(g => g.Category.Key == "Folders").Items);
        Assert.Equal(new[] { @"C:\D\A.pdf", @"C:\D\b.pdf" }, groups.Single(g => g.Category.Key == "Documents").Items);
        Assert.Empty(groups.Single(g => g.Category.Key == "Images").Items);
        Assert.Single(groups.Single(g => g.Category.Windows).Items); // the Recycle Bin has a garden too
        Assert.Equal(4, groups.Sum(g => g.Items.Count));
    }

    /// <summary>The user's folder is one of Windows' icons too, though its name is a path: it was left out of every garden.</summary>
    [Theory]
    [InlineData("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true)]
    [InlineData(@"C:\Users\someone", true)]
    [InlineData(@"C:\Users\someone\OneDrive\Desktop\Work", false)]
    [InlineData(@"c:\users\someone\onedrive\desktop\a.pdf", false)]
    [InlineData(@"C:\Users\Public\Desktop\App.lnk", false)]
    public void The_users_folder_goes_with_Windows_icons(string icon, bool windows)
    {
        Assert.Equal(windows, DesktopSetup.IsWindowsIcon(icon, @"C:\Users\someone\OneDrive\Desktop", @"C:\Users\Public\Desktop\"));
        var groups = DesktopSetup.Group([icon], p => new RuleEngine.Facts(System.IO.Path.GetFileName(p), p.EndsWith("Work"), 0, Now), Now, windows ? [icon] : []);
        Assert.Equal(windows, groups.Single(g => g.Category.Windows).Items.Count == 1);
        Assert.Equal(1, groups.Sum(g => g.Items.Count)); // in one garden, and only one
    }

    [Fact]
    public void Layout_puts_gardens_in_one_row_when_they_fit()
    {
        var slots = DesktopSetup.Layout(4, workWidth: 1920, workHeight: 1040);

        Assert.Equal(4, slots.Count);
        Assert.All(slots, s => Assert.Equal(slots[0].Y, s.Y));
        Assert.All(slots, s => Assert.False(s.Scroll)); // one row: room to grow downwards
        for (var i = 1; i < slots.Count; i++) Assert.True(slots[i].X >= slots[i - 1].X + slots[i - 1].Width); // no overlap
        Assert.True(slots[^1].X + slots[^1].Width <= 1920);
    }

    [Fact]
    public void Layout_wraps_into_rows_that_scroll_and_stay_on_screen()
    {
        var slots = DesktopSetup.Layout(8, workWidth: 1280, workHeight: 680);

        Assert.True(slots.Select(s => s.Y).Distinct().Count() > 1);
        Assert.All(slots, s => Assert.True(s.Scroll)); // several rows: they must not grow into each other
        Assert.All(slots, s => Assert.True(s.X + s.Width <= 1280));
        Assert.All(slots, s => Assert.True(s.Y + s.Height <= 680));
        // Rows don't overlap.
        var rows = slots.GroupBy(s => s.Y).OrderBy(r => r.Key).ToList();
        for (var i = 1; i < rows.Count; i++) Assert.True(rows[i].Key >= rows[i - 1].Key + rows[i - 1].First().Height);
    }

    [Fact]
    public void Sorting_by_name_ignores_case_and_folders_come_first_by_type()
    {
        using var temp = new TempFolder();
        var dir = System.IO.Path.Combine(temp.Path, "zfolder");
        System.IO.Directory.CreateDirectory(dir);
        var b = System.IO.Path.Combine(temp.Path, "b.txt");
        var a = System.IO.Path.Combine(temp.Path, "A.pdf");
        System.IO.File.WriteAllText(b, "");
        System.IO.File.WriteAllText(a, "");

        Assert.Equal(new[] { a, b, dir }, GardenOptions.Sorted(new[] { dir, b, a }, GardenSort.Name));
        Assert.Equal(new[] { dir, a, b }, GardenOptions.Sorted(new[] { b, a, dir }, GardenSort.Type));
    }

    /// <summary>Whatever the screen and the number of gardens, no two go over each other, nor over one already there.</summary>
    [Theory]
    [InlineData(1368, 912, 9, false)]
    [InlineData(1280, 680, 9, false)]
    [InlineData(2560, 1400, 9, false)]
    [InlineData(1920, 1040, 5, true)]
    [InlineData(1368, 850, 3, true)]
    public void No_garden_goes_over_another(double width, double height, int count, bool there)
    {
        var taken = there ? new[] { new System.Windows.Rect(60, 60, 340, 230), new System.Windows.Rect(700, 300, 340, 230) } : [];
        var all = DesktopSetup.Layout(count, width, height, taken).Select(s => new System.Windows.Rect(s.X, s.Y, s.Width, s.Height)).ToList();
        Assert.Equal(count, all.Count);
        Assert.All(all, r => Assert.True(r.Right <= width && r.Bottom <= height));
        all.AddRange(taken);
        for (var i = 0; i < all.Count; i++)
            for (var j = i + 1; j < all.Count; j++) Assert.False(all[i].IntersectsWith(all[j]), $"{i} and {j}");
    }

    [Fact]
    public void Layout_of_nothing_is_empty() => Assert.Empty(DesktopSetup.Layout(0, 1920, 1080));

    [Fact]
    public void A_very_narrow_screen_still_gets_one_column() =>
        Assert.All(DesktopSetup.Layout(3, workWidth: 200, workHeight: 2000), s => Assert.Equal(DesktopSetup.Margin, s.X));
}
