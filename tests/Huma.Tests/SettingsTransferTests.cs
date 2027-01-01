using System.IO.Compression;

namespace Huma.Tests;

[Collection("Settings folder")]
public class SettingsTransferTests
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "huma-transfer-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_settings_file_that_unpacks_to_more_than_it_says_gives_only_what_it_says()
    {
        var folder = NewFolder();
        var file = folder + ".humasettings";
        var before = SettingsTransfer.Folder;
        SettingsTransfer.Folder = folder;
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":1}");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var s = zip.CreateEntry("huma.json").Open())
                s.Write(new byte[1 << 20]); // a megabyte of zeros: a few kB packed
            // The stated size (local header at 22, central directory at 24 from its signature) made 10 bytes.
            var bytes = File.ReadAllBytes(file);
            BitConverter.GetBytes(10).CopyTo(bytes, 22);
            var central = bytes.AsSpan().LastIndexOf(new byte[] { 0x50, 0x4B, 0x01, 0x02 });
            BitConverter.GetBytes(10).CopyTo(bytes, central + 24);
            File.WriteAllBytes(file, bytes);

            // Loaded as the app loads it: the size check counts the 10 bytes stated, and unpacking
            // stops there, so the megabyte never reaches the disk.
            SettingsTransfer.Stage(file);
            Assert.True(SettingsTransfer.ApplyPending());
            Assert.Equal(10, new FileInfo(Path.Combine(folder, "huma.json")).Length);
        }
        finally
        {
            SettingsTransfer.Folder = before;
            File.Delete(file);
            HumaPaths.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Settings_saved_to_a_file_come_back_whole_and_replace_what_was_there()
    {
        var folder = NewFolder();
        var file = folder + ".humasettings";
        var before = SettingsTransfer.Folder;
        SettingsTransfer.Folder = folder;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "Gardens", "backups"));
            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":1}");
            File.WriteAllText(Path.Combine(folder, "Gardens", "config.json"), "gardens");
            File.WriteAllText(Path.Combine(folder, "Gardens", "backups", "old.json"), "backup");
            File.WriteAllText(Path.Combine(folder, "huma.log"), "errors");
            SettingsTransfer.Export(file);
            using (var zip = ZipFile.OpenRead(file))
                Assert.DoesNotContain(zip.Entries, e => e.Name == "huma.log"); // the log isn't a setting

            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":2}");
            File.WriteAllText(Path.Combine(folder, "theme.json"), "made after");
            Assert.True(SettingsTransfer.IsSettingsFile(file));
            SettingsTransfer.Stage(file);
            Assert.True(SettingsTransfer.ApplyPending());

            Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(folder, "huma.json")));
            Assert.Equal("backup", File.ReadAllText(Path.Combine(folder, "Gardens", "backups", "old.json")));
            Assert.False(File.Exists(Path.Combine(folder, "theme.json"))); // replaced, not merged
            Assert.True(File.Exists(Path.Combine(folder, "huma.log"))); // the log stays
            Assert.False(File.Exists(Path.Combine(folder, "pending-import.humasettings")));
            Assert.False(SettingsTransfer.ApplyPending()); // once only
        }
        finally
        {
            SettingsTransfer.Folder = before;
            HumaPaths.DeleteFolder(folder);
            File.Delete(file);
        }
    }

    [Fact]
    public void A_load_that_fails_partway_leaves_the_old_settings_whole()
    {
        var folder = NewFolder();
        var file = folder + ".humasettings";
        var before = SettingsTransfer.Folder;
        SettingsTransfer.Folder = folder;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "Gardens"));
            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":1}");
            File.WriteAllText(Path.Combine(folder, "Gardens", "config.json"), "gardens");
            SettingsTransfer.Export(file);
            File.WriteAllText(Path.Combine(folder, "huma.json"), "{\"a\":2}");
            File.WriteAllText(Path.Combine(folder, "Spells.json"), "mine");
            SettingsTransfer.Stage(file);

            // A program still holding one of the current files: its folder can't move aside.
            Directory.CreateDirectory(Path.Combine(folder, "Widgets")); // last, so the others have moved aside by then
            File.WriteAllText(Path.Combine(folder, "Widgets", "notes.json"), "notes");
            using (new FileStream(Path.Combine(folder, "Widgets", "notes.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.False(SettingsTransfer.ApplyPending());

            Assert.Equal("{\"a\":2}", File.ReadAllText(Path.Combine(folder, "huma.json")));
            Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "Spells.json")));
            Assert.Equal("gardens", File.ReadAllText(Path.Combine(folder, "Gardens", "config.json")));
            Assert.Equal("notes", File.ReadAllText(Path.Combine(folder, "Widgets", "notes.json")));
            Assert.DoesNotContain(Directory.GetDirectories(Path.GetDirectoryName(folder)!), d => d.StartsWith(folder + ".", StringComparison.OrdinalIgnoreCase)); // nothing left aside
        }
        finally
        {
            SettingsTransfer.Folder = before;
            HumaPaths.DeleteFolder(folder);
            File.Delete(file);
        }
    }

    [Fact]
    public void A_file_that_would_write_outside_HUMAs_folder_or_isnt_HUMAs_is_refused()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        var evil = Path.Combine(folder, "evil.humasettings");
        var other = Path.Combine(folder, "other.humasettings");
        var text = Path.Combine(folder, "text.humasettings");
        try
        {
            using (var zip = ZipFile.Open(evil, ZipArchiveMode.Create))
            {
                zip.CreateEntry("huma.json");
                zip.CreateEntry("../outside.txt");
            }
            using (var zip = ZipFile.Open(other, ZipArchiveMode.Create)) zip.CreateEntry("notes.txt");
            File.WriteAllText(text, "not a zip");
            Assert.False(SettingsTransfer.IsSettingsFile(evil));
            Assert.False(SettingsTransfer.IsSettingsFile(other));
            Assert.False(SettingsTransfer.IsSettingsFile(text));
        }
        finally
        {
            HumaPaths.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Deleting_a_folder_takes_read_only_files_too()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        var file = Path.Combine(folder, "sub", "locked.json");
        File.WriteAllText(file, "x");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        HumaPaths.DeleteFolder(folder);
        Assert.False(Directory.Exists(folder));
    }
}
