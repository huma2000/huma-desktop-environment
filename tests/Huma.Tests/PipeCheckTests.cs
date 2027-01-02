using System.Security.Principal;

namespace Huma.Tests;

public class PipeCheckTests
{
    private static readonly SecurityIdentifier Me = new("S-1-5-21-1-2-3-1001"), Other = new("S-1-5-21-1-2-3-1002"), Admins = new("S-1-5-32-544");

    [Fact]
    public void A_pipe_is_this_users_by_its_user_or_by_the_owner_windows_gives_its_programs()
    {
        Assert.True(PipeCheck.Mine(Me, Me, Me));
        Assert.True(PipeCheck.Mine(Admins, Me, Admins)); // HDE run as administrator: its pipes are Administrators'
        Assert.False(PipeCheck.Mine(Admins, Me, Me));
        Assert.False(PipeCheck.Mine(Other, Me, Me));
        Assert.False(PipeCheck.Mine(Other, Me, Admins));
        Assert.False(PipeCheck.Mine(null, Me, null));
    }
}
