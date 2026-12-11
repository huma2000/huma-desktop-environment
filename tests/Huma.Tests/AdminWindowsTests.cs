namespace Huma.Tests;

/// <summary>v0.33: what HDE's helper for windows run as administrator agrees to do (nothing is done here: a dry run).</summary>
public class AdminWindowsTests
{
    private static (bool Done, string? What, HashSet<IntPtr> Off) Try(string line, bool admin = true, HashSet<IntPtr>? off = null)
    {
        off ??= new HashSet<IntPtr>();
        string? what = null;
        var done = AdminWindows.Do(line, off, _ => admin, w => what = w);
        return (done, what, off);
    }

    [Theory]
    [InlineData("P 1234 0 10 20 300 400 20")]
    [InlineData("P 1234 5678 10 20 300 400 4")]
    [InlineData("S 1234 3")]
    [InlineData("S 1234 9")]
    [InlineData("M 1234")]
    [InlineData("X 1234 1")]
    public void Does_what_it_is_for(string line) => Assert.True(Try(line).Done);

    [Theory]
    [InlineData("P 1234 -1 0 0 10 10 0")] // on top of everything
    [InlineData("S 1234 0")]              // hidden
    [InlineData("S 1234 5")]              // shown and activated
    [InlineData("K 1234 1")]              // something it doesn't know
    [InlineData("P 1234 0 a b c d e")]
    [InlineData("S")]
    [InlineData("")]
    public void Refuses_anything_else(string line)
    {
        try { Assert.False(Try(line).Done); }
        catch (FormatException) { } // refused as well
    }

    [Fact]
    public void Only_windows_run_as_administrator() => Assert.False(Try("S 1234 3", admin: false).Done);

    [Fact]
    public void Remembers_the_title_bars_it_took_off()
    {
        var off = new HashSet<IntPtr>();
        Try("C 1234 0", off: off);
        Try("C 99 0", off: off);
        Try("C 1234 1", off: off);
        Assert.Equal(new[] { new IntPtr(99) }, off);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    public void The_helper_obeys_only_the_HDE_that_started_it(bool rightPid, int exit)
    {
        var name = "HUMA-admin-test-" + Guid.NewGuid().ToString("N");
        using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.Out, 1);
        var pid = rightPid ? Environment.ProcessId : Environment.ProcessId + 1;
        var helper = Task.Run(() => AdminWindows.RunHelper(new[] { AdminWindows.HelperArgument, name, pid.ToString() }));
        server.WaitForConnection();
        if (rightPid)
        {
            // Not a window run as administrator (none here): refused, and the helper goes on.
            var bytes = System.Text.Encoding.ASCII.GetBytes("S 1 3\nnonsense\n");
            server.Write(bytes);
            server.Flush();
        }
        server.Disconnect(); // HDE gone: the helper ends
        Assert.True(helper.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(exit, helper.Result);
    }

    [Fact]
    public void The_helper_needs_its_pipe_and_HDE()
    {
        Assert.Equal(1, AdminWindows.RunHelper(new[] { AdminWindows.HelperArgument }));
        Assert.Equal(1, AdminWindows.RunHelper(new[] { AdminWindows.HelperArgument, "other-pipe", "123" }));
        Assert.False(AdminWindows.Running);
    }
}
