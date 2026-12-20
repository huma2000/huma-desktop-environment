using MagicSets.Services;

namespace MagicSets.Tests;

/// <summary>v0.36: the apps open at sign-out reopened at the next sign-in, once.</summary>
public class LastSessionTests
{
    private static AppSet Session() => new() { Name = LastSession.Name, Apps = [new AppSetItem { Program = @"C:\a.exe" }] };

    [Theory]
    [InlineData(@"C:\Apps\Chat.exe", "", 8)]                                // a startup program: left to open by itself
    [InlineData(@"C:\Apps\Update.exe", "--processStart \"Chat.exe\"", 8)]  // through its starter
    [InlineData(@"C:\Apps\Other.exe", "", 0)]                               // nothing starts it: at once
    public void Only_apps_that_open_by_themselves_are_waited_for(string file, string arguments, int seconds)
    {
        var item = new AppSetItem { Program = @"C:\Apps\Chat.exe" };
        var startup = LastSession.Programs([new StartupPrograms.Entry("Run", "x", file, arguments)]);
        Assert.Equal(TimeSpan.FromSeconds(seconds), LastSession.WaitFor(item, startup, restarts: false));
        Assert.Equal(TimeSpan.FromSeconds(Math.Max(seconds, 3)), LastSession.WaitFor(item, startup, restarts: true));
    }

    [Fact]
    public void A_saved_session_is_taken_once()
    {
        var plans = new DesktopPlans { ReopenLastSession = true, LastSession = Session() };
        Assert.NotNull(LastSession.Take(plans));
        Assert.Null(plans.LastSession);
        Assert.Null(LastSession.Take(plans));
    }

    [Fact]
    public void Its_on_at_first_and_stays_off_once_turned_off()
    {
        Assert.True(new DesktopPlans().ReopenLastSession);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<DesktopPlans>("{}")!.ReopenLastSession);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<DesktopPlans>(System.Text.Json.JsonSerializer.Serialize(new DesktopPlans { ReopenLastSession = false }))!.ReopenLastSession);
    }

    [Fact]
    public void With_the_setting_off_nothing_is_reopened_and_the_session_is_forgotten()
    {
        var plans = new DesktopPlans { ReopenLastSession = false, LastSession = Session() };
        Assert.Null(LastSession.Take(plans));
        Assert.Null(plans.LastSession);
    }

    [Fact]
    public void An_empty_session_opens_nothing() =>
        Assert.Null(LastSession.Take(new DesktopPlans { ReopenLastSession = true, LastSession = new AppSet() }));
}
