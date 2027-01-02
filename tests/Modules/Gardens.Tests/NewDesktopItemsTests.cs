using Gardens.Models;
using Gardens.Services;

namespace Gardens.Tests;

public class NewDesktopItemsTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Only_what_was_not_seen_before_is_new()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Desktop\loose.txt" };
        var present = new[] { @"C:\Desktop\LOOSE.txt", @"C:\Public\Desktop\Game.lnk", @"C:\Desktop\film.mkv.crdownload", @"C:\Desktop\now.pdf", @"C:\Desktop\future.pdf" };
        var missed = NewItems.Missed(present, seen, Now, p => p.EndsWith("now.pdf") ? Now.AddSeconds(-1) : p.EndsWith("future.pdf") ? Now.AddDays(1) : Now.AddDays(-5));
        Assert.Equal(new[] { @"C:\Public\Desktop\Game.lnk", @"C:\Desktop\future.pdf" }, missed); // now.pdf: still being written, at the next look
    }

    [Theory]
    [InlineData("film.mkv.crdownload", true)]
    [InlineData("film.PART", true)]
    [InlineData("~WRL0001.tmp", true)]
    [InlineData("20270102", false)] // a folder named after a day
    [InlineData("partial.pdf", false)]
    [InlineData("Game.lnk", false)]
    public void Files_still_being_written_wait_for_their_name(string name, bool unfinished) => Assert.Equal(unfinished, NewItems.IsUnfinished(@"C:\Desktop\" + name));

    [Fact]
    public void What_was_seen_is_read_back_whatever_its_case()
    {
        var config = new AppConfig { DesktopSeen = new() { @"C:\Desktop\A.txt" } };
        config.Normalize();
        Assert.Contains(@"c:\desktop\a.TXT", config.DesktopSeen!);
        var old = new AppConfig();
        old.Normalize();
        Assert.Null(old.DesktopSeen); // never looked
    }
}
