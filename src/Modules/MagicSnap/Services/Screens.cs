using System.Runtime.InteropServices;
using static Huma.Core.Native.WindowFrames;

namespace MagicSnap.Services;

/// <summary>The screens: each one's whole rectangle and its work area (without docks and the taskbar), in pixels.</summary>
internal static class Screens
{
    public readonly record struct Screen(RECT Bounds, RECT Work);

    public static List<Screen> All()
    {
        var screens = new List<Screen>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info)) screens.Add(new Screen(info.rcMonitor, info.rcWork));
            return true;
        }, IntPtr.Zero);
        return screens;
    }

    /// <summary>The screen a window is mostly on.</summary>
    public static Screen Of(IntPtr hwnd) => Info(MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */));

    /// <summary>The screen under a point.</summary>
    public static Screen At(int x, int y) => Info(MonitorFromPoint(new POINT { X = x, Y = y }, 2));

    /// <summary>Whether another screen lies just beyond each edge of <paramref name="screen"/> at the point (x, y): the pointer passes on there.</summary>
    public static (bool Left, bool Top, bool Right, bool Bottom) OpenEdges(RECT screen, int x, int y)
    {
        bool Nothing(int px, int py) => MonitorFromPoint(new POINT { X = px, Y = py }, 0 /* MONITOR_DEFAULTTONULL */) == IntPtr.Zero;
        return (Nothing(screen.Left - 1, y), Nothing(x, screen.Top - 1), Nothing(screen.Right, y), Nothing(x, screen.Bottom));
    }

    private static Screen Info(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return new Screen(info.rcMonitor, info.rcWork);
    }

    /// <summary>The screen's scale (1 at 100 %).</summary>
    public static double Scale(IntPtr hwnd)
    {
        try { return GetDpiForWindow(hwnd) is var dpi and > 0 ? dpi / 96.0 : 1; }
        catch (EntryPointNotFoundException) { return 1; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
}
