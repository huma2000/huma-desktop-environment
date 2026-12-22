using System.Diagnostics;

namespace Huma.Tests;

/// <summary>Magic dungeons' hider: what it can be asked without hiding anything (hiding is checked by hand, with Windows locked).</summary>
public class DungeonHiderTests
{
    [Fact]
    public void A_session_in_use_is_not_taken_for_locked()
    {
        if (Process.GetCurrentProcess().SessionId == 0) return; // a service's session (a build server) is neither
        Assert.False(DungeonHider.IsLocked()); // the tests run while someone is at the PC, or in a session no one locked
    }
}
