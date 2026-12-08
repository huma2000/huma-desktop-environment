using System.Runtime.InteropServices;

namespace Huma.Spikes;

/// <summary>
/// Question: can a dock reserve an edge of the screen next to Windows' taskbar, so maximized
/// windows stop at it (an "app bar", the way the taskbar itself does it)?
///
/// Registers a 48-pixel app bar on one edge of the main screen with SHAppBarMessage, shows a plain
/// window there, waits for Enter and takes the app bar back. Windows moves maximized windows out
/// of the way while it runs and gives the space back when it ends.
/// </summary>
internal static class AppBarSpike
{
    private const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const uint ABE_LEFT = 0, ABE_TOP = 1, ABE_RIGHT = 2, ABE_BOTTOM = 3;
    private const int Thickness = 48;

    public static int Run(string edgeName)
    {
        var edge = edgeName switch { "top" => ABE_TOP, "right" => ABE_RIGHT, "bottom" => ABE_BOTTOM, _ => ABE_LEFT };
        var window = CreateWindowEx(0x80 /* tool window */, "Static", "HUMA app bar spike", 0x90000000 /* popup, visible */,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = window, uCallbackMessage = 0x8000 + 1 };
        if (SHAppBarMessage(ABM_NEW, ref data) == 0)
        {
            Console.WriteLine("FAILED: Windows refused the app bar.");
            return 2;
        }
        try
        {
            // Ask for the whole edge; Windows moves it off the taskbar and other app bars.
            var screenW = GetSystemMetrics(0);
            var screenH = GetSystemMetrics(1);
            data.uEdge = edge;
            data.rc = edge switch
            {
                ABE_LEFT => new RECT { Left = 0, Top = 0, Right = Thickness, Bottom = screenH },
                ABE_RIGHT => new RECT { Left = screenW - Thickness, Top = 0, Right = screenW, Bottom = screenH },
                ABE_TOP => new RECT { Left = 0, Top = 0, Right = screenW, Bottom = Thickness },
                _ => new RECT { Left = 0, Top = screenH - Thickness, Right = screenW, Bottom = screenH },
            };
            SHAppBarMessage(ABM_QUERYPOS, ref data);
            switch (edge)
            {
                case ABE_LEFT: data.rc.Right = data.rc.Left + Thickness; break;
                case ABE_RIGHT: data.rc.Left = data.rc.Right - Thickness; break;
                case ABE_TOP: data.rc.Bottom = data.rc.Top + Thickness; break;
                default: data.rc.Top = data.rc.Bottom - Thickness; break;
            }
            SHAppBarMessage(ABM_SETPOS, ref data);
            MoveWindow(window, data.rc.Left, data.rc.Top, data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top, true);
            Console.WriteLine($"App bar on the {edgeName} edge at {data.rc.Left},{data.rc.Top} - {data.rc.Right},{data.rc.Bottom}.");
            Console.WriteLine("Maximize a window to see it stop at the bar. Press Enter to take the bar back.");
            MessageLoop.RunUntilEnter();
            return 0;
        }
        finally
        {
            SHAppBarMessage(ABM_REMOVE, ref data);
            DestroyWindow(window);
            Console.WriteLine("App bar removed.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(int message, ref APPBARDATA data);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr h, int x, int y, int w, int height, bool repaint);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
}
