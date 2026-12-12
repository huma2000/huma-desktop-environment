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
}
