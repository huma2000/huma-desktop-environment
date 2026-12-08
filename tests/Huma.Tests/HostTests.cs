namespace Huma.Tests;

/// <summary>v0.20: HUMA's program: which modules are on, and loading them.</summary>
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
            Assert.True(fresh.IsOn("jardines"));
            Assert.True(fresh.IsOn("a-module-added-later"));

            fresh.Modules["Jardines"] = false; // ids are matched in any case
            fresh.Save();
            var loaded = HostSettings.Load();
            Assert.False(loaded.IsOn("jardines"));
            Assert.True(loaded.IsOn("docks"));

            File.WriteAllText(HostSettings.FilePath, "{ not json");
            Assert.True(HostSettings.Load().IsOn("jardines")); // a damaged file turns nothing off
        }
        finally
        {
            HostSettings.FilePath = before;
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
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
