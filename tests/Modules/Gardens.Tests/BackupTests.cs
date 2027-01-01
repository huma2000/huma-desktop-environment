using Gardens.Models;
using Gardens.Services;

namespace Gardens.Tests;

/// <summary>v0.15: daily backups of the settings, and falling back to one when config.json is damaged.</summary>
public class BackupTests
{
    private static readonly DateTime Day = new(2026, 12, 4);

    private static AppConfig WithGardens(params string[] titles)
    {
        var config = new AppConfig();
        foreach (var t in titles) config.Gardens.Add(new GardenModel { Title = t });
        return config;
    }

    [Fact]
    public void A_snapshot_carries_the_other_modules_parts_and_config_json_never_does()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        var config = WithGardens("Monday");
        store.Save(config);
        config.Parts = new() { ["desktopWidgets"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"X":0.25}]""")! };
        var snapshot = store.SaveSnapshot(config);
        Assert.Equal(0.25, store.LoadFrom(snapshot)!.Parts!["desktopWidgets"]![0]!["X"]!.GetValue<double>());
        Assert.Null(store.LoadFrom(store.ConfigPath)!.Parts);
        Assert.DoesNotContain("Parts", File.ReadAllText(store.ConfigPath));
    }

    [Fact]
    public void One_backup_a_day_of_the_file_as_it_was()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        store.Save(WithGardens("Monday"));

        store.BackUpIfDue(Day);
        store.Save(WithGardens("Monday", "Later that day"));
        store.BackUpIfDue(Day); // already done today: the morning's copy stays

        var backup = Assert.Single(store.ListBackups());
        Assert.Equal(Day, ConfigStore.BackupDate(backup));
        Assert.Equal(["Monday"], store.LoadFrom(backup)!.Gardens.Select(g => g.Title));

        store.BackUpIfDue(Day.AddDays(1));
        Assert.Equal(2, store.ListBackups().Count());
        Assert.Equal(2, store.LoadFrom(store.ListBackups().First())!.Gardens.Count); // newest first
    }

    [Fact]
    public void Only_the_newest_backups_are_kept_however_old()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        store.Save(WithGardens("A"));

        // Used now and then over two months: the last few uses are kept, not just the last few days.
        for (var i = 0; i < 12; i++) store.BackUpIfDue(Day.AddDays(i * 5));

        var kept = store.ListBackups().Select(f => ConfigStore.BackupDate(f)!.Value).ToList();
        Assert.Equal(ConfigStore.BackupsKept, kept.Count);
        Assert.Equal(Day.AddDays(55), kept[0]);
        Assert.Equal(Day.AddDays(55 - 5 * (ConfigStore.BackupsKept - 1)), kept[^1]);
    }

    [Fact]
    public void A_damaged_file_never_becomes_a_backup()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        File.WriteAllText(store.ConfigPath, "{ \"Gardens\": [ { \"Title\": \"cut sho");

        store.BackUpIfDue(Day);

        Assert.Empty(store.ListBackups());
    }

    [Fact]
    public void Other_files_in_the_backup_folder_are_ignored()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        Directory.CreateDirectory(store.BackupFolder);
        File.WriteAllText(Path.Combine(store.BackupFolder, "notes.json"), "{}");
        File.WriteAllText(Path.Combine(store.BackupFolder, "2026-13-45.json"), "{}");
        File.WriteAllText(Path.Combine(store.BackupFolder, "2026-12-03.json.tmp"), "{}");
        store.Save(WithGardens("A"));
        store.BackUpIfDue(Day);

        Assert.Equal([store.BackupPath(Day)], store.ListBackups());
        Assert.True(File.Exists(Path.Combine(store.BackupFolder, "notes.json"))); // pruning only touches backups
    }

    [Fact]
    public void A_damaged_settings_file_is_kept_aside_and_the_newest_good_backup_used()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        Directory.CreateDirectory(store.BackupFolder);
        new ConfigStore(temp.Path).SaveTo(store.BackupPath(Day.AddDays(-2)), WithGardens("Older"));
        new ConfigStore(temp.Path).SaveTo(store.BackupPath(Day.AddDays(-1)), WithGardens("Yesterday", "Games"));
        File.WriteAllText(store.BackupPath(Day), "not json"); // a damaged backup is skipped
        File.WriteAllText(store.ConfigPath, "{ broken");

        var loaded = store.Load();

        Assert.Equal(["Yesterday", "Games"], loaded.Gardens.Select(g => g.Title));
        Assert.Equal(Day.AddDays(-1), store.RecoveredFrom);
        var broken = Assert.Single(Directory.GetFiles(temp.Path, "config.broken *.json"));
        Assert.Equal("{ broken", File.ReadAllText(broken));
    }

    [Fact]
    public void A_damaged_file_without_backups_starts_empty_but_is_kept()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        File.WriteAllText(store.ConfigPath, "{ broken");

        var loaded = store.Load();

        Assert.Empty(loaded.Gardens);
        Assert.Null(store.RecoveredFrom);
        Assert.Single(Directory.GetFiles(temp.Path, "config.broken *.json"));
    }

    [Fact]
    public void A_readable_file_is_loaded_as_it_is()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        store.Save(WithGardens("Home"));

        Assert.Equal("Home", Assert.Single(store.Load().Gardens).Title);
        Assert.Null(store.RecoveredFrom);
        Assert.Empty(Directory.GetFiles(temp.Path, "config.broken *.json"));
    }

    [Fact]
    public void A_settings_file_held_by_another_program_is_never_saved_over()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        Directory.CreateDirectory(store.BackupFolder);
        store.SaveTo(store.BackupPath(Day.AddDays(-1)), WithGardens("Yesterday"));
        store.SaveTo(store.ConfigPath, WithGardens("Today"));

        using (new FileStream(store.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var loaded = store.Load();
            store.Save(loaded); // what the module does after a recovery
        }

        Assert.Equal("Today", Assert.Single(new ConfigStore(temp.Path).Load().Gardens).Title);
    }

    [Fact]
    public void Once_a_held_file_is_let_go_it_is_kept_aside_then_saved_over()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        store.SaveTo(store.ConfigPath, WithGardens("Today"));
        using (new FileStream(store.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None)) store.Load();

        store.Save(WithGardens("Later"));

        Assert.Equal("Later", Assert.Single(new ConfigStore(temp.Path).Load().Gardens).Title);
        var kept = Assert.Single(Directory.GetFiles(temp.Path, "config.broken *.json"));
        Assert.Contains("Today", File.ReadAllText(kept));
    }
}
