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
    public void Each_job_is_its_own_start_and_takes_nothing_more()
    {
        Assert.Equal(AdminProtocol.BadArguments, Jobs.Run([AdminProtocol.DungeonsOn, "C:\\elsewhere\\guard.exe"])); // never a path from anyone
        Assert.Equal(AdminProtocol.BadArguments, Jobs.Run([AdminProtocol.DungeonsOff, "now"]));
    }
}
