namespace Huma.Tests;

/// <summary>v0.20: HUMA's program: which modules are on, and loading them.</summary>
[Collection("Alone")] // switches the language and the settings folder, which every other class reads
public class HostTests
{
    [Fact]
    public void Modules_are_on_unless_turned_off_and_that_is_kept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests-" + Guid.NewGuid().ToString("N"));
        var before = HostSettings.FilePath;
        HostSettings.FilePath = Path.Combine(folder, "huma.json");
        try
        {
            var fresh = HostSettings.Load(); // no file yet
            Assert.True(fresh.IsOn("gardens"));
            Assert.True(fresh.IsOn("a-module-added-later"));
            Assert.False(fresh.IsOn("magictabs")); // magic tabs: off until turned on
            fresh.Modules["magictabs"] = true;
            Assert.True(fresh.IsOn("magictabs"));
            fresh.Modules.Remove("magictabs");

            fresh.Modules["Gardens"] = false; // ids are matched in any case
            fresh.Save();
            var loaded = HostSettings.Load();
            Assert.False(loaded.IsOn("gardens"));
            Assert.True(loaded.IsOn("magicdocks"));

            File.WriteAllText(HostSettings.FilePath, "{ not json");
            Assert.True(HostSettings.Load().IsOn("gardens")); // a damaged file turns nothing off
        }
        finally
        {
            HostSettings.FilePath = before;
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_first_start_is_one_with_nothing_kept_but_a_log()
    {
        var root = Path.Combine(Path.GetTempPath(), "huma-tests-" + Guid.NewGuid().ToString("N"));
        var data = HumaPaths.DataFolder;
        HumaPaths.DataFolder = root;
        try
        {
            HumaPaths.LookForFirstStart();
            Assert.True(HumaPaths.FirstStart);
            Assert.False(Directory.Exists(root)); // looking makes nothing

            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "huma.log"), "an early error");
            HumaPaths.LookForFirstStart();
            Assert.True(HumaPaths.FirstStart);

            Directory.CreateDirectory(HumaPaths.ModuleFolder("Gardens"));
            HumaPaths.LookForFirstStart();
            Assert.False(HumaPaths.FirstStart); // an update, not a new install
        }
        finally
        {
            HumaPaths.DataFolder = data;
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Every_known_module_loads_and_says_who_it_is()
    {
        var modules = ModuleCatalog.Load();
        Assert.Equal(ModuleCatalog.Known.Select(e => e.Id), modules.Select(m => m.Id));
        Assert.Empty(ModuleCatalog.Load(_ => false)); // modules that are off aren't loaded
    }

    [Fact]
    public void Every_modules_name_is_in_the_interface_language()
    {
        // Read from each assembly, not through Loc: other tests change its language at the same time.
        var sources = ModuleCatalog.Load().Select(m => m.GetType().Assembly).Append(typeof(HostSettings).Assembly)
            .Select(a => new System.Resources.ResourceManager($"{a.GetName().Name}.Resources.Strings", a)).ToList();
        // In the list of modules (the name comes before the colon), and as each one's settings page and shortcuts are headed.
        var keys = ModuleCatalog.Known.Select(e => e.DescriptionKey).Concat(new[]
        {
            "GardensName", "StartPageTitle", "DesktopsTitle", "SetsTitle", "SetsAppSetsGroup", "DockPageTitle", "DocksHeading", "WheelPageTitle",
            "SnapPageTitle", "SpellsPageTitle", "TabsPageTitle",
        }).ToList();
        List<string?> Names(string language) => keys.Select(k => sources
            .Select(s => s.GetString(k, new System.Globalization.CultureInfo(language))).FirstOrDefault(t => t is not null)?.Split(':')[0]).ToList();
        var (english, spanish) = (Names("en"), Names("es"));
        for (var i = 0; i < keys.Count; i++)
        {
            Assert.False(string.IsNullOrEmpty(english[i]), keys[i]);
            Assert.NotEqual(english[i], spanish[i]);
        }
        Assert.Equal(("Gardens", "Jardines"), (english[0], spanish[0]));
    }

    [Theory]
    [InlineData("spells", "Spells", "Hechizos")]
    [InlineData("magicwheel", "Magic wheel", "Rueda mágica")]
    [InlineData("magicsnap", "Magic snap", "Ajuste mágico")]
    [InlineData("magicdesktops", "Magic desktops", "Escritorios mágicos")]
    [InlineData("magicsets", "Magic sets", "Conjuntos mágicos")]
    [InlineData("magictabs", "Magic tabs", "Pestañas mágicas")]
    public void The_magic_modules_have_their_names_in_both_languages(string id, string english, string spanish)
    {
        var entry = ModuleCatalog.Known.Single(e => e.Id == id);
        var host = new System.Resources.ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly);
        string Name(string language) => host.GetString(entry.DescriptionKey, new System.Globalization.CultureInfo(language))!.Split(':')[0];
        Assert.Equal(english, Name("en"));
        Assert.Equal(spanish, Name("es"));
    }

    [Fact]
    public void The_host_has_its_own_texts_in_every_language()
    {
        Loc.AddStrings(new System.Resources.ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly));
        foreach (var key in new[] { "HumaSettingsTitle", "HumaPageTitle", "HumaModulesHeading", "HumaModulesHint", "HumaRestart", "HumaRestartNeeded", "HumaNoModules" }
                     .Concat(ModuleCatalog.Known.Select(e => e.DescriptionKey)))
        {
            Assert.NotEqual(key, Loc.Get(key));
            try
            {
                Loc.SetLanguage("es");
                Assert.NotEqual(key, Loc.Get(key));
            }
            finally
            {
                Loc.SetLanguage("en");
            }
        }
    }
}

/// <summary>Tests that change what the whole process reads (the language, the settings folder): run once the others are done, on their own.</summary>
[CollectionDefinition("Alone", DisableParallelization = true)]
public class AloneCollection;
