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
            Assert.False(fresh.IsOn("groups")); // window groups: off until turned on
            fresh.Modules["groups"] = true;
            Assert.True(fresh.IsOn("groups"));
            fresh.Modules.Remove("groups");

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
    public void The_first_start_copies_Jardines_settings_into_HUMA_and_keeps_the_old_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "huma-tests-" + Guid.NewGuid().ToString("N"));
        var (data, legacy) = (HumaPaths.DataFolder, HumaPaths.LegacyFolder);
        HumaPaths.DataFolder = Path.Combine(root, "HUMA");
        HumaPaths.LegacyFolder = Path.Combine(root, "Jardines");
        try
        {
            HumaPaths.MoveFromJardines(); // nothing to copy: no HUMA folder is made either
            Assert.False(Directory.Exists(HumaPaths.DataFolder));

            // HUMA's own folder may be there already (an error logged early): no reason to skip the copy.
            Directory.CreateDirectory(HumaPaths.DataFolder);
            File.WriteAllText(Path.Combine(HumaPaths.DataFolder, "huma.log"), "an early error");

            Directory.CreateDirectory(Path.Combine(HumaPaths.LegacyFolder, "backups"));
            File.WriteAllText(Path.Combine(HumaPaths.LegacyFolder, "config.json"), "{}");
            File.WriteAllText(Path.Combine(HumaPaths.LegacyFolder, "backups", "config 2026-12-01.json"), "{}");
            File.WriteAllText(Path.Combine(HumaPaths.LegacyFolder, "huma.json"), "{}");
            File.WriteAllText(Path.Combine(HumaPaths.LegacyFolder, "jardines.log"), "old errors");

            HumaPaths.MoveFromJardines();
            var module = HumaPaths.ModuleFolder("Jardines");
            Assert.True(File.Exists(Path.Combine(module, "config.json")));
            Assert.True(File.Exists(Path.Combine(module, "backups", "config 2026-12-01.json")));
            Assert.True(File.Exists(Path.Combine(HumaPaths.DataFolder, "huma.json")));
            Assert.False(File.Exists(Path.Combine(module, "huma.json")));
            Assert.False(File.Exists(Path.Combine(module, "jardines.log")));
            Assert.True(File.Exists(Path.Combine(HumaPaths.LegacyFolder, "config.json"))); // the old folder stays
            Assert.Single(Directory.GetDirectories(HumaPaths.DataFolder)); // no half-made folder left

            File.WriteAllText(Path.Combine(module, "config.json"), "{ \"changed\": true }");
            HumaPaths.MoveFromJardines(); // only once: HUMA's folder is never overwritten
            Assert.Contains("changed", File.ReadAllText(Path.Combine(module, "config.json")));
        }
        finally
        {
            (HumaPaths.DataFolder, HumaPaths.LegacyFolder) = (data, legacy);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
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
