using System.Text.Json;
using System.Text.Json.Serialization;
using MagicDesktops.Services;

namespace MagicDesktops.Tests;

/// <summary>v0.36: window rules: desktop, place and size, shown how, on top, every desktop.</summary>
public class WindowRulesTests
{
    private static readonly ScreenRect Main = new(0, 0, 1920, 1040), Second = new(1920, 0, 1920 + 2560, 1400);
    private static readonly List<(string Device, ScreenRect Work, bool Main)> Screens = [(@"\\.\DISPLAY1", Main, true), (@"\\.\DISPLAY2", Second, false)];
    private static readonly Guid Home = Guid.NewGuid(), Work = Guid.NewGuid();

    [Fact]
    public void An_app_rule_is_found_for_its_app()
    {
        var rules = new List<WindowRule> { new() { Program = @"C:\a.exe", DesktopId = Work }, new() { AppId = "Mail", DesktopId = Home } };
        Assert.Equal(Work, WindowRules.RuleFor(rules, null, @"C:\A.exe")!.DesktopId);
        Assert.Equal(Home, WindowRules.RuleFor(rules, "mail", @"C:\other.exe")!.DesktopId);
        Assert.Null(WindowRules.RuleFor(rules, null, @"C:\b.exe"));
    }

    [Fact]
    public void A_rule_with_nothing_set_does_nothing()
    {
        Assert.False(WindowRules.DoesSomething(new WindowRule { Program = @"C:\a.exe" }));
        Assert.True(WindowRules.DoesSomething(new WindowRule { DesktopName = "Work" }));
        Assert.True(WindowRules.DoesSomething(new WindowRule { State = SetWindowState.Maximized }));
        Assert.True(WindowRules.DoesSomething(new WindowRule { OnTop = true }));
        Assert.True(WindowRules.DoesSomething(new WindowRule { EveryDesktop = true }));
        Assert.True(WindowRules.DoesSomething(new WindowRule { Frame = new ScreenRect(0, 0, 10, 10) }));
    }

    [Fact]
    public void A_window_goes_exactly_where_saved_on_the_same_screen()
    {
        var rule = new WindowRule { Screen = @"\\.\DISPLAY2", ScreenWork = Second };
        var frame = new ScreenRect(2000, 100, 3000, 900);
        Assert.Equal(frame, WindowRules.Placement(rule, frame, Screens));
    }

    [Fact]
    public void A_screen_no_longer_there_puts_it_on_the_main_one_in_proportion()
    {
        var rule = new WindowRule { Screen = @"\\.\DISPLAY3", ScreenWork = Second };
        var placed = WindowRules.Placement(rule, new ScreenRect(1920, 0, 1920 + 1280, 1400), Screens); // the left half
        Assert.Equal(new ScreenRect(0, 0, 960, 1040), placed);
    }

    [Fact]
    public void Rules_of_v035_still_read_and_only_move_to_their_desktop()
    {
        var json = """{"Rules":[{"AppId":"Mail","Title":"Mail","DesktopId":"7d2f0b5e-0000-0000-0000-000000000001","DesktopName":"Work"}]}""";
        var plans = JsonSerializer.Deserialize<DesktopPlans>(json, new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } })!;
        var rule = plans.Rules.Single();
        Assert.True(rule.HasDesktop);
        Assert.Null(rule.Frame);
        Assert.Null(rule.State);
        Assert.False(rule.OnTop || rule.EveryDesktop);
    }

    [Fact]
    public void A_rule_without_a_desktop_leaves_windows_where_they_open() =>
        Assert.False(new WindowRule { Program = @"C:\a.exe", OnTop = true }.HasDesktop);
}
