using Huma.AdminHelper;

namespace Huma.Tests;

/// <summary>The administrator helper's Magic dungeons jobs: what can be checked without being an administrator.</summary>
public class DungeonsJobTests
{
    [Fact]
    public void The_guard_made_a_service_is_always_the_one_installed_beside_the_helper()
    {
        Assert.Equal(@"C:\Program Files\HUMA\Dungeons\Huma.DungeonGuard.exe", DungeonsJob.GuardPath(@"C:\Program Files\HUMA\AdminHelper\Huma.AdminHelper.exe"));
    }

    [Fact]
    public void The_guards_folder_is_in_SYSTEMs_profile_whoever_asks()
    {
        // Not this test's own known folder (inside Windows Installer, SYSTEM is given the user's).
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "config", "systemprofile", "AppData", "Local", "HUMA", "Dungeons"),
            Huma.Core.DungeonProtocol.StoreFolder(), ignoreCase: true);
    }

    [Fact]
    public void At_uninstall_the_vault_goes_only_once_nothing_is_locked()
    {
        var parent = Path.Combine(Path.GetTempPath(), "huma-forget-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "Dungeons");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "cells"));
            File.WriteAllText(Path.Combine(root, "vault.json"), "{}");
            File.WriteAllText(Path.Combine(root, "cells.json"), """["C:\\Games\\game.exe"]""");
            DungeonsJob.Forget(root, service: false);
            Assert.True(File.Exists(Path.Combine(root, "vault.json"))); // still locked: kept, or it'd be lost

            File.WriteAllText(Path.Combine(root, "cells.json"), "[]");
            DungeonsJob.Forget(root, service: false);
            Assert.False(Directory.Exists(parent)); // its folder too, now empty

            DungeonsJob.Forget(root, service: false); // nothing there: nothing to do
            // The tests never touch this PC's own service (run as an administrator, they'd delete it).
        }
        finally
        {
            if (Directory.Exists(parent)) Directory.Delete(parent, true);
        }
    }

    [Fact]
    public void Each_job_is_its_own_start_and_takes_nothing_more()
    {
        Assert.Equal(AdminProtocol.BadArguments, Jobs.Run([AdminProtocol.DungeonsOn, "C:\\elsewhere\\guard.exe"])); // never a path from anyone
        Assert.Equal(AdminProtocol.BadArguments, Jobs.Run([AdminProtocol.DungeonsOff, "now"]));
        Assert.Equal(AdminProtocol.BadArguments, Jobs.Run([AdminProtocol.DungeonsKeep, "C:\\elsewhere"]));
    }

    [Fact]
    public void Programs_count_as_locked_while_their_list_has_any_or_cant_be_read()
    {
        var root = Path.Combine(Path.GetTempPath(), "huma-locked-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.False(Huma.Core.DungeonProtocol.HasLocked(root)); // no folder: never turned on
            Directory.CreateDirectory(root);
            var cells = Path.Combine(root, "cells.json");
            File.WriteAllText(cells, "[]");
            Assert.False(Huma.Core.DungeonProtocol.HasLocked(root));
            File.WriteAllText(cells, """["C:\\Games\\game.exe"]""");
            Assert.True(Huma.Core.DungeonProtocol.HasLocked(root));
            File.WriteAllText(cells, "{ not json");
            Assert.True(Huma.Core.DungeonProtocol.HasLocked(root)); // unreadable: maybe locked, never taken for none
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void An_install_makes_the_guard_again_only_if_programs_are_still_locked()
    {
        var root = Path.Combine(Path.GetTempPath(), "huma-keep-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "cells.json"), "[]");
            Assert.Equal(AdminProtocol.Done, DungeonsJob.Keep(root)); // nothing locked: no service made
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void An_upgrade_never_deletes_the_guard_and_an_install_makes_it_again_if_needed()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Huma.sln"))) dir = Path.GetDirectoryName(dir)!;
        var installer = File.ReadAllText(Path.Combine(dir, "installer", "Package.wxs"));
        var control = System.Text.RegularExpressions.Regex.Match(installer, "<ServiceControl [^>]*HumaDungeons[^>]*>").Value;
        Assert.NotEmpty(control);
        Assert.DoesNotContain("Remove=", control); // an upgrade uninstalls the old version first: it'd go with it
        Assert.Contains($"ExeCommand=\"{AdminProtocol.DungeonsKeep}\"", installer);
        Assert.Contains("<Custom Action=\"KeepDungeons\" After=\"InstallFiles\" Condition=\"NOT REMOVE=&quot;ALL&quot;\" />", installer);
    }
}
