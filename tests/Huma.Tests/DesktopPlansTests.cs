using Huma.Core;

namespace Huma.Tests;

/// <summary>v0.35: desktop names, apps that open on a desktop, app sets.</summary>
public class DesktopPlansTests
{
    private static readonly Guid Home = Guid.NewGuid(), Work = Guid.NewGuid();
    private static readonly List<VirtualDesktops.Desktop> Desktops = [new(Home, "Home"), new(Work, "Work")];

    [Fact]
    public void A_saved_desktop_is_found_by_its_id_then_its_name()
    {
        Assert.Equal(1, DesktopPlans.Resolve(Desktops, Work, "Home")); // the ID wins
        Assert.Equal(1, DesktopPlans.Resolve(Desktops, Guid.NewGuid(), "work")); // gone: by name
        Assert.Equal(0, DesktopPlans.Resolve(Desktops, null, "Home"));
        Assert.Equal(-1, DesktopPlans.Resolve(Desktops, Guid.NewGuid(), "Games"));
        Assert.Equal(-1, DesktopPlans.Resolve(Desktops, null, null));
    }

    [Theory]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", null, "microsoft.windowsnotepad_8wekyb3d8bbwe!app", @"C:\x.exe", true)]
    [InlineData("App.Id", null, "Other.Id", null, false)]
    [InlineData("App.Id", @"C:\a.exe", null, @"C:\a.exe", false)] // saved by ID: the ID must match
    [InlineData(null, @"C:\Tools\a.exe", "Some.Id", @"c:\tools\A.EXE", true)]
    [InlineData(null, null, "Some.Id", @"C:\a.exe", false)]
    public void Apps_are_matched_by_id_else_program(string? savedId, string? savedProgram, string? appId, string? program, bool same) =>
        Assert.Equal(same, DesktopPlans.SameApp(savedId, savedProgram, appId, program));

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

    [Fact]
    public void Plans_are_saved_and_read_back()
    {
        var path = DesktopPlans.FilePath;
        var file = Path.Combine(Path.GetTempPath(), $"huma-desktops-{Guid.NewGuid():N}.json");
        try
        {
            DesktopPlans.FilePath = file;
            var plans = new DesktopPlans { HdeNames = ["Home", "Work"] };
            plans.Rules.Add(new AppDesktopRule { AppId = "Mail", Title = "Mail", DesktopId = Work, DesktopName = "Work" });
            plans.Sets.Add(new AppSet { Name = "Coding", Keys = "Win+Alt+1", Apps = [new AppSetItem { Program = @"C:\a.exe", Frame = new ScreenRect(1, 2, 3, 4), State = SetWindowState.Maximized, Screen = @"\\.\DISPLAY2" }] });
            DesktopPlans.Reset(plans);
            DesktopPlans.Save();
            var read = DesktopPlans.Load();
            Assert.Equal(["Home", "Work"], read.HdeNames);
            Assert.Equal(Work, read.Rules.Single().DesktopId);
            var item = read.Sets.Single().Apps.Single();
            Assert.Equal(new ScreenRect(1, 2, 3, 4), item.Frame);
            Assert.Equal(SetWindowState.Maximized, item.State);
            Assert.Equal("Win+Alt+1", read.Sets.Single().Keys);
            Assert.Contains("\"Maximized\"", File.ReadAllText(file)); // readable by people
        }
        finally
        {
            DesktopPlans.FilePath = path;
            DesktopPlans.Reset();
            File.Delete(file);
        }
    }
}
