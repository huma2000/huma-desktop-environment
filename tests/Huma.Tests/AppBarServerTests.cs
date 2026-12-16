using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>v0.34: other programs' app bars, answered by HDE's tray window without Explorer.</summary>
public class AppBarServerTests
{
    /// <summary>What SHAppBarMessage sends the tray: APPBARMSGDATA3264, 56 bytes from 32- and 64-bit programs alike.</summary>
    private static byte[] Call(int message, int window, uint callback, int edge, int l, int t, int r, int b, long lParam, int shared, uint pid)
    {
        var data = new byte[56];
        BitConverter.GetBytes(40).CopyTo(data, 0); // APPBARDATA3264's size
        BitConverter.GetBytes(window).CopyTo(data, 4);
        BitConverter.GetBytes(callback).CopyTo(data, 8);
        BitConverter.GetBytes(edge).CopyTo(data, 12);
        BitConverter.GetBytes(l).CopyTo(data, 16);
        BitConverter.GetBytes(t).CopyTo(data, 20);
        BitConverter.GetBytes(r).CopyTo(data, 24);
        BitConverter.GetBytes(b).CopyTo(data, 28);
        BitConverter.GetBytes(lParam).CopyTo(data, 32);
        BitConverter.GetBytes(message).CopyTo(data, 40);
        BitConverter.GetBytes(shared).CopyTo(data, 44);
        BitConverter.GetBytes(pid).CopyTo(data, 48);
        return data;
    }

    [Fact]
    public void App_bar_messages_are_read_as_shell32_sends_them()
    {
        var call = TrayService.ReadAppBar(Call(3, 0x40A12, 0xC123, WorkAreas.Top, 0, 0, 1920, 40, 1, 0x7F4, 4242))!;
        Assert.Equal(3, call.Message);
        Assert.Equal((IntPtr)0x40A12, call.Window);
        Assert.Equal(0xC123u, call.Callback);
        Assert.Equal(WorkAreas.Top, call.Edge);
        Assert.Equal((0, 0, 1920, 40), (call.Rect.Left, call.Rect.Top, call.Rect.Right, call.Rect.Bottom));
        Assert.Equal(1L, call.LParam);
        Assert.Equal((IntPtr)0x7F4, call.Shared);
        Assert.Equal(4242u, call.ProcessId);
        Assert.Null(TrayService.ReadAppBar(new byte[40]));
    }

    [Theory]
    [InlineData(WorkAreas.Top, 40)]
    [InlineData(WorkAreas.Bottom, 40)]
    [InlineData(WorkAreas.Left, 1920)]
    [InlineData(WorkAreas.Right, 1920)]
    public void A_bar_asks_for_its_depth_from_its_edge(int edge, int thickness)
    {
        var rect = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 40 };
        Assert.Equal(thickness, TrayService.Thickness(edge, rect));
    }

    private const int New = 0, Remove = 1, SetPos = 3, GetState = 4, SetAutoHide = 8;

    [Theory]
    [InlineData(New, 100, 0, 42u, 42u, true)]
    [InlineData(SetPos, 100, 3, 42u, 42u, true)]
    [InlineData(GetState, 0, 99, 0u, 42u, true)]       // a question about no window; the edge isn't used
    [InlineData(New, 100, 0, 43u, 42u, true)]          // the process ID is only the sender's word (newer Windows sends HDE's)
    [InlineData(New, 100, 0, 0u, 42u, false)]          // no such window
    [InlineData(New, 100, 0, 0u, 0u, false)]
    [InlineData(New, 0, 0, 0u, 42u, false)]
    [InlineData(Remove, 100, 0, 7u, 7u, false)]        // HDE's own dock, with HDE's process ID
    [InlineData(SetPos, 100, 4, 42u, 42u, false)]
    [InlineData(SetAutoHide, 100, 12345, 42u, 42u, false)]
    public void Only_messages_that_can_be_right_are_heeded(int message, int window, int edge, uint owner, uint says, bool heeded) =>
        Assert.Equal(heeded, TrayService.Plausible(TrayService.ReadAppBar(Call(message, window, 0x500, edge, 0, 0, 10, 10, 1, 0, says))!, owner, 7));

    /// <summary>Newer Windows 11 sends 64 bytes (as captured from build 29704): the shared memory's number in 64 bits, then the process.</summary>
    [Fact]
    public void The_longer_message_of_newer_Windows_is_read_too()
    {
        var data = new byte[64];
        Call(2, 0x906E2, 0x8123, WorkAreas.Top, 0, 0, 300, 40, 0, 0, 0).CopyTo(data, 0);
        BitConverter.GetBytes(0xC082L).CopyTo(data, 48);
        BitConverter.GetBytes(9256).CopyTo(data, 56);
        var call = TrayService.ReadAppBar(data)!;
        Assert.Equal((2, (IntPtr)0x906E2, (IntPtr)0xC082, 9256u), (call.Message, call.Window, call.Shared, call.ProcessId));
    }

    /// <summary>With HDE's own process ID Windows takes the number for an address in HDE: any program could have it written to.</summary>
    [Fact]
    public void The_answer_is_never_written_to_an_address()
    {
        var pid = (uint)Environment.ProcessId;
        var memory = System.Runtime.InteropServices.Marshal.AllocHGlobal(256);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(new byte[256], 0, memory, 256);
            var call = new TrayService.AppBarCall(SetPos, 100, 0, 0, default, 0, memory, pid);
            Assert.False(TrayService.Answer(call, new NativeMethods.RECT { Left = 1, Top = 2, Right = 3, Bottom = 4 }, WorkAreas.Bottom));
            Assert.False(TrayService.Answer(call with { Shared = 0x10 }, default, null)); // ended HDE before
            var after = new byte[256];
            System.Runtime.InteropServices.Marshal.Copy(memory, after, 0, 256);
            Assert.All(after, b => Assert.Equal(0, b));
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(memory); }
    }

    /// <summary>Memory only set aside, or a file's, would end HDE (or change the file) when written to.</summary>
    [Fact]
    public void Only_real_memory_is_written_to()
    {
        Assert.True(Real(CreateFileMapping(-1, IntPtr.Zero, 0x4, 0, 4096, null)));
        Assert.False(Real(CreateFileMapping(-1, IntPtr.Zero, 0x04000004, 0, 4096, null))); // SEC_RESERVE
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, new byte[4096]);
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            Assert.False(Real(CreateFileMapping(file.SafeFileHandle.DangerousGetHandle(), IntPtr.Zero, 0x4, 0, 0, null)));
        }
        finally { File.Delete(path); }

        static bool Real(IntPtr mapping)
        {
            Assert.NotEqual(IntPtr.Zero, mapping);
            try { return TrayService.RealMemory(mapping); }
            finally { CloseHandle(mapping); }
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr CreateFileMapping(IntPtr file, IntPtr security, uint protect, uint high, uint low, string? name);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    [Fact]
    public void Bars_never_take_the_whole_screen()
    {
        var screen = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var bars = Enumerable.Range(1, 32).Select(i => ((IntPtr)i, i % 4, int.MaxValue)).ToList();
        WorkAreas.Layout(screen, bars, out var area);
        Assert.True(area.Width >= 640 && area.Height >= 360, $"{area.Width} x {area.Height}");
    }
}
