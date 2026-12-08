using System.Runtime.InteropServices;

namespace Huma.Spikes;

/// <summary>
/// Question: can Windows 11's taskbar be hidden cleanly while HUMA's docks take its place, and
/// brought back exactly as it was?
///
/// Turns on the taskbar's auto-hide (so the space it reserves is given back to windows), then hides
/// the main and secondary taskbar windows; on Enter shows them again and restores the auto-hide
/// setting as it was. Things to watch: does the taskbar come back by itself (on Explorer restart,
/// on Win key, on a notification), and does the work area really reach the screen edge?
/// </summary>
internal static class HideTaskbarSpike
{
    private const int ABM_GETSTATE = 4, ABM_SETSTATE = 10;
    private const int ABS_AUTOHIDE = 1;
    private const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;

    public static int Run()
    {
        var bars = Taskbars();
        if (bars.Count == 0)
        {
            Console.WriteLine("No taskbar found (is Explorer running?).");
            return 2;
        }
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = bars[0] };
        var stateBefore = (int)SHAppBarMessage(ABM_GETSTATE, ref data);
        try
        {
            data.lParam = (IntPtr)(stateBefore | ABS_AUTOHIDE);
            SHAppBarMessage(ABM_SETSTATE, ref data);
            foreach (var bar in bars) ShowWindow(bar, SW_HIDE);
            Console.WriteLine($"{bars.Count} taskbar(s) hidden. Press Enter to bring them back.");
            Console.ReadLine();
            return 0;
        }
        finally
        {
            foreach (var bar in Taskbars()) ShowWindow(bar, SW_SHOWNOACTIVATE);
            data.lParam = (IntPtr)stateBefore;
            SHAppBarMessage(ABM_SETSTATE, ref data);
            Console.WriteLine("Taskbars shown again, auto-hide as it was.");
        }
    }

    /// <summary>The main taskbar, then one per other monitor.</summary>
    private static List<IntPtr> Taskbars()
    {
        var bars = new List<IntPtr>();
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) bars.Add(main);
        var other = IntPtr.Zero;
        while ((other = FindWindowEx(IntPtr.Zero, other, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) bars.Add(other);
        return bars;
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
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
}
