using System.IO.Compression;

namespace Huma.Tests;

[Collection("Settings folder")]
public class SettingsBackupsTests
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "huma-backups-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void One_backup_a_day_and_only_when_something_changed()
    {
        var folder = NewFolder();
        var before = SettingsTransfer.Folder;
        SettingsTransfer.Folder = folder;
        try
        {
            Assert.Null(SettingsBackups.Daily(new DateTime(2026, 12, 1))); // no settings yet: nothing to back up
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "huma.json"), "{}");
            File.SetLastWriteTimeUtc(Path.Combine(folder, "huma.json"), DateTime.UtcNow.AddMinutes(-5));
            var first = SettingsBackups.Daily(new DateTime(2026, 12, 1));
            Assert.NotNull(first);
            Assert.True(SettingsTransfer.IsSettingsFile(first!));
            Assert.Null(SettingsBackups.Daily(new DateTime(2026, 12, 1))); // today has one
            Assert.Null(SettingsBackups.Daily(new DateTime(2026, 12, 2))); // nothing changed since
            File.WriteAllText(Path.Combine(folder, "theme.json"), "{}");
            File.SetLastWriteTimeUtc(Path.Combine(folder, "theme.json"), DateTime.UtcNow.AddMinutes(5));
            Assert.NotNull(SettingsBackups.Daily(new DateTime(2026, 12, 2)));
            Assert.Equal(2, SettingsBackups.List().Count);

            // A backup isn't in the next one, nor in a settings file
            using var zip = ZipFile.OpenRead(SettingsBackups.Now());
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith(SettingsTransfer.BackupsFolderName, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            SettingsTransfer.Folder = before;
            HumaPaths.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Only_the_newest_are_kept_and_loading_one_keeps_the_others()
    {
        var folder = NewFolder();
        var before = SettingsTransfer.Folder;
        SettingsTransfer.Folder = folder;
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":1}");
            for (var i = 0; i < SettingsBackups.Kept + 3; i++)
            {
                var day = new DateTime(2026, 11, 1).AddDays(i);
                File.SetLastWriteTimeUtc(Path.Combine(folder, "huma.json"), DateTime.UtcNow.AddHours(i - 100));
                var made = SettingsBackups.Daily(day)!;
                File.SetLastWriteTimeUtc(made, DateTime.UtcNow.AddHours(i - 99.5));
            }
            var kept = SettingsBackups.List();
            Assert.Equal(SettingsBackups.Kept, kept.Count);
            Assert.StartsWith("2026-11-13", kept[0].Name); // the newest first

            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":2}");
            SettingsTransfer.Stage(kept[^1].FullName);
            Assert.True(SettingsTransfer.ApplyPending());
            Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(folder, "huma.json")));
            Assert.Equal(SettingsBackups.Kept, SettingsBackups.List().Count); // the backups are still there
        }
        finally
        {
            SettingsTransfer.Folder = before;
            HumaPaths.DeleteFolder(folder);
        }
    }
}
