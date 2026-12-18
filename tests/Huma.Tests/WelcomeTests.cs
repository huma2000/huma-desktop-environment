using System.Windows;
using System.Windows.Controls;

namespace Huma.Tests;

/// <summary>
/// The first-run wizard asks each chosen module for its own steps before the module has ever run,
/// so every module must make its pages, and finish them, without being started.
/// </summary>
public class WelcomeTests
{
    private static void OnSta(Action work)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception ex) { failed = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }

    [Theory]
    [InlineData("start")]
    [InlineData("quicksettings")]
    [InlineData("magicwheel")]
    [InlineData("magicsnap")]
    [InlineData("spells")]
    [InlineData("magicdesktops")]
    [InlineData("magicsets")]
    [InlineData("magictabs")]
    public void A_module_that_never_ran_has_its_welcome_steps(string id) => OnSta(() =>
    {
        var module = Assert.Single(ModuleCatalog.Load(e => e.Id == id));
        var part = module.Welcome();
        Assert.NotNull(part);
        Assert.NotEmpty(part.Steps);
        foreach (var step in part.Steps)
        {
            Assert.False(string.IsNullOrWhiteSpace(step.Heading));
            var page = step.Page();
            Assert.NotNull(page);
            Assert.Same(page, step.Page()); // made once: Back shows it as it was left
            page.Measure(new Size(640, 2000)); // it lays out
        }
        part.Finish(); // nothing changed: saving the same choices works without the module running
    });

    [Fact]
    public void The_kit_makes_choices_that_report_what_is_chosen() => OnSta(() =>
    {
        var (block, box) = WelcomeKit.Choice("Pick", [("One", 1), ("Two", 2)], 2, "a hint");
        Assert.Equal(3, block.Children.Count); // label, list, hint
        Assert.Equal(2, WelcomeKit.Chosen(box, 0));
        box.SelectedIndex = 0;
        Assert.Equal(1, WelcomeKit.Chosen(box, 0));
        box.SelectedIndex = -1;
        Assert.Equal(7, WelcomeKit.Chosen(box, 7));

        var (check, tick) = WelcomeKit.Check("Tick", true);
        Assert.Single(check.Children);
        Assert.True(tick.IsChecked);

        var page = WelcomeKit.Page("First.\n\nSecond.", check);
        Assert.Equal(3, page.Children.Count);
        Assert.Equal("Second.", ((TextBlock)page.Children[1]).Text);
    });

    [Fact]
    public void Every_module_names_its_welcome_text_in_both_languages()
    {
        var sources = ModuleCatalog.Load().Select(m => m.GetType().Assembly).Append(typeof(HostSettings).Assembly)
            .Select(a => new System.Resources.ResourceManager(a.GetName().Name + ".Resources.Strings", a)).ToList();
        string? Text(string key, string language) => sources.Select(s => s.GetString(key, new System.Globalization.CultureInfo(language))).FirstOrDefault(t => t is not null);
        foreach (var key in new[] { "SpellsWelcome", "WheelWelcome", "SnapWelcome", "StartWelcome", "DesktopsWelcome", "SetsWelcome", "QsWelcome", "QsWelcomeTry",
                     "WelcomeStepWelcome", "WelcomeSteps", "WelcomeStepLook", "WelcomeLookText", "WelcomeLookKeep", "WelcomeLookHint",
                     "WelcomeModulesText", "WelcomeModulesDesktop", "WelcomeModulesMagic", "WelcomeLastModules" })
        {
            var en = Text(key, "en");
            var es = Text(key, "es");
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.NotEqual(en, es);
        }
    }
}
