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
            DungeonsJob.Forget(root);
            Assert.True(File.Exists(Path.Combine(root, "vault.json"))); // still locked: kept, or it'd be lost

            File.WriteAllText(Path.Combine(root, "cells.json"), "[]");
            DungeonsJob.Forget(root);
            Assert.False(Directory.Exists(parent)); // its folder too, now empty

            DungeonsJob.Forget(root); // nothing there: nothing to do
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
    }
}
