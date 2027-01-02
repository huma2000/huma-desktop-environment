using Huma.AdminHelper;

namespace Huma.Tests;

/// <summary>v0.33: what HDE's helper for windows run as administrator agrees to do (nothing is done here: a dry run).</summary>
public class AdminWindowsTests
{
    private static (bool Done, string? What, HashSet<IntPtr> Off) Try(string line, bool admin = true, HashSet<IntPtr>? off = null)
    {
        off ??= new HashSet<IntPtr>();
        string? what = null;
        var done = WindowJob.Do(line, off, _ => admin, w => what = w);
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
    [InlineData("P 1234 4294967295 0 0 10 10 0")] // the same, written as Windows also takes it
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
    public async Task The_helper_obeys_only_the_HDE_that_started_it(bool rightPid, int exit)
    {
        var name = "HUMA-admin-test-" + Guid.NewGuid().ToString("N");
        using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.Out, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        // Waited for before the helper starts: refusing, it's gone at once, maybe before a wait begun after.
        var connected = server.WaitForConnectionAsync();
        var pid = rightPid ? Environment.ProcessId : Environment.ProcessId + 1;
        var helper = Task.Run(() => Jobs.Run([AdminProtocol.Windows, name, pid.ToString()], _ => true));
        await connected.WaitAsync(TimeSpan.FromSeconds(10));
        if (rightPid)
        {
            // Not a window run as administrator (none here): refused, and the helper goes on.
            var bytes = System.Text.Encoding.ASCII.GetBytes("S 1 3\nnonsense\n");
            server.Write(bytes);
            server.Flush();
        }
        server.Disconnect(); // HDE gone: the helper ends
        Assert.Equal(exit, await helper.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void The_helper_needs_its_pipe_and_HDE()
    {
        Assert.Equal(1, Jobs.Run([]));
        Assert.Equal(1, Jobs.Run([AdminProtocol.Windows]));
        Assert.Equal(1, Jobs.Run([AdminProtocol.Windows, "other-pipe", "123"]));
        Assert.Equal(1, Jobs.Run([AdminProtocol.Trust, AdminProtocol.PipePrefix + @"..\x", "123"]));
        Assert.Equal(1, Jobs.Run(["anything", AdminProtocol.PipePrefix + "x", "123"]));
        Assert.False(AdminWindows.Running);
    }

    /// <summary>The right process number isn't enough: it must be the Huma.exe next to the helper (here: a test program).</summary>
    [Fact]
    public async Task The_helper_obeys_no_other_program()
    {
        var name = AdminProtocol.PipePrefix + "test-" + Guid.NewGuid().ToString("N");
        using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.Out, 1);
        var helper = Task.Run(() => Jobs.Run([AdminProtocol.Windows, name, Environment.ProcessId.ToString()]));
        server.WaitForConnection();
        Assert.Equal(AdminProtocol.NotHde, await helper.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_line_without_end_isnt_kept_reading()
    {
        Assert.Equal("S 1 3", Jobs.ReadLine(new MemoryStream("S 1 3\nX"u8.ToArray())));
        Assert.Null(Jobs.ReadLine(new MemoryStream("S 1 3"u8.ToArray()))); // HDE gone halfway: not a command
        Assert.Null(Jobs.ReadLine(new MemoryStream(new byte[100_000])));
    }
}
