using MagicSets.Services;

namespace MagicSets.Tests;

/// <summary>v0.36: the apps open at sign-out reopened at the next sign-in, once.</summary>
public class LastSessionTests
{
    private static AppSet Session() => new() { Name = LastSession.Name, Apps = [new AppSetItem { Program = @"C:\a.exe" }] };

    [Fact]
    public void A_saved_session_is_taken_once()
    {
        var plans = new DesktopPlans { ReopenLastSession = true, LastSession = Session() };
        Assert.NotNull(LastSession.Take(plans));
        Assert.Null(plans.LastSession);
        Assert.Null(LastSession.Take(plans));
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
