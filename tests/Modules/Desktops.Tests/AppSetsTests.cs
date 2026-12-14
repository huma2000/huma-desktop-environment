using Desktops.Services;

namespace Desktops.Tests;

/// <summary>v0.35: apps that open on a desktop, app sets in their places, PowerToys Workspaces.</summary>
public class AppSetsTests
{
    private static readonly Guid Home = Guid.NewGuid(), Work = Guid.NewGuid();

    [Fact]
    public void An_app_rule_is_found_for_its_app()
    {
        var rules = new List<AppDesktopRule> { new() { Program = @"C:\a.exe", DesktopId = Work }, new() { AppId = "Mail", DesktopId = Home } };
        Assert.Equal(Work, AppDesktopRules.RuleFor(rules, null, @"C:\A.exe")!.DesktopId);
        Assert.Equal(Home, AppDesktopRules.RuleFor(rules, "mail", @"C:\other.exe")!.DesktopId);
        Assert.Null(AppDesktopRules.RuleFor(rules, null, @"C:\b.exe"));
    }

    [Fact]
    public void On_the_same_screen_a_window_goes_back_exactly()
    {
        var work = new ScreenRect(0, 0, 1920, 1040);
        var frame = new ScreenRect(100, 50, 900, 650);
        Assert.Equal(frame, AppSets.Map(frame, work, work));
    }

    [Fact]
    public void On_a_changed_screen_it_goes_in_proportion_and_stays_on_it()
    {
        var saved = new ScreenRect(0, 0, 1920, 1040);
        var now = new ScreenRect(1920, 0, 1920 + 3840, 2080);
        Assert.Equal(new ScreenRect(1920 + 1920, 0, 1920 + 3840, 2080), AppSets.Map(new ScreenRect(960, 0, 1920, 1040), saved, now));
        var smaller = new ScreenRect(0, 0, 1280, 680);
        var big = AppSets.Map(new ScreenRect(-50, -50, 2000, 1100), saved, smaller);
        Assert.True(big.Left >= 0 && big.Top >= 0 && big.Right <= 1280 && big.Bottom <= 680);
    }

    [Fact]
    public void PowerToys_workspaces_are_read_from_its_file()
    {
        var json = """{"workspaces":[{"id":"{A1}","name":"Coding","applications":[]},{"id":"{B2}","name":""},{"name":"no id"}]}""";
        Assert.Equal(new[] { ("{A1}", "Coding"), ("{B2}", "{B2}") }, PowerToysWorkspaces.Parse(json));
        Assert.Empty(PowerToysWorkspaces.Parse("{}"));
        Assert.Empty(PowerToysWorkspaces.Parse("not json"));
    }
}
