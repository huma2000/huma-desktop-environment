using System.Runtime.InteropServices;
using System.Text;

namespace Huma.Core;

/// <summary>An app's window: which app it is, and where it is.</summary>
public sealed record OpenWindow(IntPtr Handle, int ProcessId, string? AppId, string? Program, string Title);

/// <summary>
/// The apps' windows on every desktop (the ones a taskbar shows), with the app each belongs to and
/// where it is: for app sets and apps that open on a desktop (v0.35), shared by Magic desktops and
/// Magic sets.
/// </summary>
public static class OpenWindows
{
    /// <summary>Top first, on every desktop: Windows' (cloaked by the shell when on another) and HDE's (hidden by HDE).</summary>
    public static List<OpenWindow> All() => Handles().Select(Of).OfType<OpenWindow>().ToList();

    /// <summary>The same windows, without asking which app each is (cheap: for telling new windows from old).</summary>
    public static List<IntPtr> Handles()
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (Listed(hwnd)) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>A window a taskbar would show, on this desktop or another.</summary>
    private static bool Listed(IntPtr hwnd)
    {
        var away = OwnDesktops.IsAway(hwnd);
        if (!away && !IsWindowVisible(hwnd)) return false;
        if (GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd || GetWindowTextLength(hwnd) == 0) return false;
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        var appWindow = (ex & 0x40000 /* WS_EX_APPWINDOW */) != 0;
        if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0 && !appWindow) return false;
        if ((ex & 0x08000000 /* WS_EX_NOACTIVATE */) != 0 && !appWindow) return false;
        if (!appWindow && GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return false;
        // Cloaked by the shell: on another of Windows' desktops. Cloaked otherwise: not really shown.
        return DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out var cloaked, 4) != 0 || cloaked is 0 or 2;
    }

    /// <summary>The window's app; null if it's gone.</summary>
    public static OpenWindow? Of(IntPtr hwnd)
    {
        if (!IsWindow(hwnd)) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        var title = new StringBuilder(256);
        GetWindowText(hwnd, title, title.Capacity);
        string? appId = null;
        try { appId = Huma.Core.Native.WindowApps.AppId(hwnd, (int)pid); }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { }
        return new OpenWindow(hwnd, (int)pid, appId, ProgramOf((int)pid), title.ToString());
    }

    /// <summary>The program file a process runs; null if Windows won't say (a process run as administrator, say).</summary>
    public static string? ProgramOf(int pid)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageNameW(process, 0, path, ref size) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The window's frame as it is when neither maximized nor minimized, and how it's shown now.</summary>
    public static (ScreenRect Frame, SetWindowState State) Placement(IntPtr hwnd)
    {
        var state = IsIconic(hwnd) ? SetWindowState.Minimized : IsZoomed(hwnd) ? SetWindowState.Maximized : SetWindowState.Normal;
        if (state == SetWindowState.Normal)
        {
            var f = Huma.Core.Native.WindowFrames.Frame(hwnd);
            return (new ScreenRect(f.Left, f.Top, f.Right, f.Bottom), state);
        }
        // Where it goes when restored: in workspace coordinates (from its screen's work area).
        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        GetWindowPlacement(hwnd, ref placement);
        var r = placement.normal;
        var (monitor, work) = ScreenAt(MonitorFromRect(ref r, 2));
        var dx = work.Left - monitor.Left;
        var dy = work.Top - monitor.Top;
        // Its outer rectangle; a normal window's frame is what's seen of it, and is placed as that.
        var seen = Huma.Core.Native.WindowFrames.Visible(hwnd, new Huma.Core.Native.WindowFrames.RECT { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom });
        return (new ScreenRect(seen.Left + dx, seen.Top + dy, seen.Right + dx, seen.Bottom + dy), state);
    }

    /// <summary>The screen a window is on: its device name ("\\.\DISPLAY1") and work area.</summary>
    public static (string Device, ScreenRect Work) ScreenOf(IntPtr hwnd)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref info);
        return (info.szDevice, ToRect(info.rcWork));
    }

    /// <summary>Every screen now: device name and work area; the main one first.</summary>
    public static List<(string Device, ScreenRect Work, bool Main)> Screens()
    {
        var screens = new List<(string, ScreenRect, bool)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfoW(m, ref info)) screens.Add((info.szDevice, ToRect(info.rcWork), (info.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return screens.OrderByDescending(s => s.Item3).ToList();
    }

    private static (ScreenRect Monitor, ScreenRect Work) ScreenAt(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        GetMonitorInfoW(monitor, ref info);
        return (ToRect(info.rcMonitor), ToRect(info.rcWork));
    }

    /// <summary>
    /// A saved frame on the screen it goes to now: as saved if that screen's work area is the same,
    /// else in proportion (a screen with another resolution, or the main one if its own is gone),
    /// and never bigger than it or off it.
    /// </summary>
    public static ScreenRect Map(ScreenRect frame, ScreenRect from, ScreenRect to)
    {
        if (from == to || from.Width <= 0 || from.Height <= 0)
        {
            if (from == to) return frame;
            from = to;
        }
        double sx = (double)to.Width / from.Width, sy = (double)to.Height / from.Height;
        var w = Math.Min(to.Width, (int)Math.Round(frame.Width * sx));
        var h = Math.Min(to.Height, (int)Math.Round(frame.Height * sy));
        var x = to.Left + (int)Math.Round((frame.Left - from.Left) * sx);
        var y = to.Top + (int)Math.Round((frame.Top - from.Top) * sy);
        x = Math.Clamp(x, to.Left, to.Right - w);
        y = Math.Clamp(y, to.Top, to.Bottom - h);
        return new ScreenRect(x, y, x + w, y + h);
    }

    private static ScreenRect ToRect(RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length, flags, showCmd;
        public int minX, minY, maxX, maxY;
        public RECT normal;
    }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder path, ref int size);
}
