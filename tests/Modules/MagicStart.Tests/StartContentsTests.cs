using MagicStart.Services;

namespace MagicStart.Tests;

public class StartContentsTests
{
    [Fact]
    public void Icons_of_apps_that_are_gone_are_let_go()
    {
        var kept = new StartMenu.Contents();
        foreach (var key in new[] { "A.App!x|32", "a.app!X|64", "B|32" }) kept.Icons[key] = null;
        kept.KeepOnly([new InstalledApp("A.App!x", "A", null, null)]);
        Assert.Equal(["A.App!x|32", "a.app!X|64"], kept.Icons.Keys.Order(StringComparer.Ordinal));
    }
}
