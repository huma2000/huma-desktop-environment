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

    /// <summary>The strings are looked up in one module after another: a key two of them had would show the first one's text in both.</summary>
    [Fact]
    public void No_two_modules_have_a_string_with_the_same_key()
    {
        var owners = new Dictionary<string, string>();
        foreach (var name in ModuleCatalog.Known.Select(e => e.Assembly).Prepend("Huma"))
        {
            var assembly = System.Reflection.Assembly.Load(name);
            var strings = new System.Resources.ResourceManager(name + ".Resources.Strings", assembly);
            var set = strings.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, true, true)!;
            foreach (System.Collections.DictionaryEntry text in set)
                Assert.True(owners.TryAdd((string)text.Key, name), $"{text.Key}: in {name} and {owners[(string)text.Key]}");
        }
        Assert.True(owners.Count > 1000);
    }

    [Fact]
    public void Installing_PowerToys_is_told_in_both_languages()
    {
        var strings = new System.Resources.ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly);
        foreach (var key in new[] { "PtInstall", "PtInstalling", "PtInstallStore", "PtInstallFailed", "PtStatusInstalled", "WelcomePtText", "WelcomePtHint" })
        {
            var english = strings.GetString(key, System.Globalization.CultureInfo.InvariantCulture);
            Assert.False(string.IsNullOrEmpty(english), key);
            Assert.NotEqual(english, strings.GetString(key, new System.Globalization.CultureInfo("es")));
        }
    }

    /// <summary>PowerToys is installed only if asked for; the page says how it went.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PowerToys_is_offered_and_installed_only_when_asked(bool works) => OnSta(() =>
    {
        Version? there = null;
        var runs = 0;
        var offer = new PowerToysOffer(() => there, () =>
        {
            runs++;
            if (works) there = new Version(0, 102, 0);
            return Task.FromResult(works);
        });
        Assert.Equal((0, Visibility.Visible), (runs, offer.Button.Visibility));
        Assert.True(offer.InstallAsync().IsCompletedSuccessfully);
        Assert.Equal((1, works ? Visibility.Collapsed : Visibility.Visible), (runs, offer.Button.Visibility));
        Assert.True(offer.Button.IsEnabled); // a try that failed can be made again
        Assert.NotEqual("", offer.Status);
    });

    [Theory]
    [InlineData("magicstart")]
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

    [Theory]
    [InlineData(true, true, 1)]   // ticked as it comes: its button goes on the dock
    [InlineData(false, true, 0)]  // unticked
    [InlineData(true, false, 0)]  // the docks turned off in the welcome
    public void Quick_settings_put_their_button_on_the_dock(bool ticked, bool docks, int added) => OnSta(() =>
    {
        var actions = new List<HumaAction>();
        ShellPanels.AddToDock = a => { actions.Add(a); return true; };
        WelcomeKit.Uses = id => id != "magicdocks" || docks;
        try
        {
            var part = Assert.Single(ModuleCatalog.Load(e => e.Id == "quicksettings")).Welcome()!;
            var page = (StackPanel)Assert.Single(part.Steps).Page();
            var block = page.Children.OfType<StackPanel>().Single();
            Assert.Equal(docks ? Visibility.Visible : Visibility.Collapsed, block.Visibility);
            var box = block.Children.OfType<CheckBox>().Single();
            Assert.True(box.IsChecked);
            box.IsChecked = ticked;
            Assert.Empty(actions); // nothing before Finish
            part.Finish();
            Assert.Equal(added, actions.Count);
            Assert.All(actions, a => Assert.Equal((HumaActionKind.Command, ShellPanels.QuickSettingsCommand), (a.Kind, a.Target)));
        }
        finally
        {
            ShellPanels.AddToDock = null;
            WelcomeKit.Uses = null;
        }
    });

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    public void Magic_desktops_put_their_widget_on_the_dock(bool ticked, bool docks, int added) => OnSta(() =>
    {
        var widgets = new List<Huma.Core.Widgets.WidgetKind>();
        ShellPanels.AddToDock = _ => true;
        ShellPanels.AddWidgetToDock = k => { widgets.Add(k); return true; };
        WelcomeKit.Uses = id => id != "magicdocks" || docks;
        try
        {
            var part = Assert.Single(ModuleCatalog.Load(e => e.Id == "magicdesktops")).Welcome()!;
            var page = (StackPanel)Assert.Single(part.Steps).Page();
            var block = page.Children.OfType<StackPanel>().Single(p => p.Children.OfType<CheckBox>().Any());
            Assert.Equal(docks ? Visibility.Visible : Visibility.Collapsed, block.Visibility);
            var box = block.Children.OfType<CheckBox>().Single();
            Assert.True(box.IsChecked);
            box.IsChecked = ticked;
            Assert.Empty(widgets); // nothing before Finish
            part.Finish();
            Assert.Equal(added, widgets.Count);
            Assert.All(widgets, k => Assert.Equal(Huma.Core.Widgets.WidgetKind.Desktops, k));
        }
        finally
        {
            (ShellPanels.AddToDock, ShellPanels.AddWidgetToDock) = (null, null);
            WelcomeKit.Uses = null;
        }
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
        foreach (var key in new[] { "SpellsWelcome", "WheelWelcome", "SnapWelcome", "StartWelcome", "DesktopsWelcome", "DesktopsWelcomeDock", "DesktopsWelcomeDockHint", "SetsWelcome", "QsWelcome", "QsWelcomeTry", "QsWelcomeDock", "QsWelcomeDockHint",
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
