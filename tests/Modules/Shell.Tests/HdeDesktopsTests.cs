using Huma.Core.Native;

namespace Shell.Tests;

/// <summary>
/// v0.34: HDE's own virtual desktops. Never started here: that would hide the windows on this PC.
/// </summary>
public class HdeDesktopsTests
{
    [Fact]
    public void The_record_of_hidden_windows_reads_back()
    {
        Assert.Equal(new[] { new IntPtr(123), new IntPtr(4567890123L) }, HdeDesktops.Parse("123, 4567890123"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",,")]
    [InlineData("0")]
    [InlineData("window")]
    public void What_is_not_a_handle_is_skipped(string list) => Assert.Empty(HdeDesktops.Parse(list));

    [Fact]
    public void A_bad_entry_does_not_lose_the_others() =>
        Assert.Equal(new[] { (IntPtr)7, (IntPtr)9 }, HdeDesktops.Parse("7,x,9"));

    [Fact]
    public void Nothing_changes_before_it_starts()
    {
        HdeDesktops.Add();
        HdeDesktops.Step(1);
        HdeDesktops.MoveForeground(1);
        HdeDesktops.CloseCurrent();
        Assert.Equal(1, HdeDesktops.Count);
        Assert.Equal(0, HdeDesktops.Current);
    }
}
