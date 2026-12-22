using System.Diagnostics;

namespace Huma.Tests;

/// <summary>
/// Windows Hello through its ABI, called by hand: only what asks nothing of the user (whether it's
/// there; a key that doesn't exist). Signing needs a person, and is checked by hand.
/// </summary>
public class HelloKeyTests
{
    [Fact]
    public void Whether_Hello_is_there_is_told_without_asking()
    {
        var clock = Stopwatch.StartNew();
        var supported = HelloKey.IsSupported(); // either is right: a build server has no Hello
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15));
        _ = supported;
    }

    [Fact]
    public void A_key_that_does_not_exist_signs_nothing()
    {
        // A name no account has: Magic dungeons' own key may well be there (and Windows would ask for it).
        var (outcome, signature) = HelloKey.Sign([1, 2, 3], key: "HUMA tests - " + Guid.NewGuid().ToString("N"));
        Assert.Null(signature);
        Assert.NotEqual(HelloKey.Outcome.Signed, outcome);
        if (HelloKey.IsSupported()) Assert.Equal(HelloKey.Outcome.NotFound, outcome);
    }
}
