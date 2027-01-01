using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MagicWheel.Services;

/// <summary>
/// What the menu's window slice does to the window it opened over (or, run from elsewhere, the
/// window in front): offered to every action as commands ("magicwheel.window.minimize").
/// </summary>
internal static class WindowActions
{
    public const string Prefix = "magicwheel.window.";

    /// <summary>The id, its title's key (and its short one, for a slice), its glyph, and what it does.</summary>
    public static readonly (string Id, string TitleKey, string ShortKey, string Glyph, Action<IntPtr> Run)[] All =
    {
        (Prefix + "minimize", "WheelWindowMinimize", "WheelShortMinimize", "", h => PostMessage(h, 0x0112, (IntPtr)0xF020, IntPtr.Zero)), // SC_MINIMIZE
        (Prefix + "zoom", "WheelWindowZoom", "WheelShortZoom", "", h => ShowWindowAsync(h, IsZoomed(h) ? 9 : 3)),
        (Prefix + "close", "WheelWindowClose", "WheelShortClose", "", h => PostMessage(h, 0x0112, (IntPtr)0xF060, IntPtr.Zero)), // SC_CLOSE
        (Prefix + "ontop", "WheelWindowOnTop", "WheelShortOnTop", "", ToggleOnTop),
        (Prefix + "screen", "WheelWindowScreen", "WheelShortScreen", "", NextScreen),
        (Prefix + "left", "WheelWindowLeft", "WheelShortLeft", "", h => Snap(h, "Win+Left")),
        (Prefix + "right", "WheelWindowRight", "WheelShortRight", "", h => Snap(h, "Win+Right")),
        (Prefix + "desktopnext", "WheelWindowDesktopNext", "WheelShortDesktopNext", "", h => ToDesktop(h, 1)),
        (Prefix + "desktopprevious", "WheelWindowDesktopPrevious", "WheelShortDesktopPrevious", "", h => ToDesktop(h, -1)),
    };

    /// <summary>The window the menu opened over; null: the one in front.</summary>
    public static IntPtr Target { get; set; }

    public static void Register()
    {
        foreach (var (id, key, _, _, run) in All)
            HumaActions.Register(id, () => Loc.Get(key), () =>
            {
                var hwnd = Target != IntPtr.Zero && IsWindow(Target) ? Target : GetForegroundWindow();
                if (hwnd != IntPtr.Zero && !IsShell(hwnd)) run(hwnd);
            });
    }

    public static string? GlyphOf(string commandId) => All.FirstOrDefault(a => a.Id.Equals(commandId, StringComparison.OrdinalIgnoreCase)).Glyph;

    /// <summary>The desktop and the taskbar aren't windows to minimize or close.</summary>
    private static bool IsShell(IntPtr hwnd)
    {
        var name = new StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    private static void ToggleOnTop(IntPtr hwnd)
    {
        var onTop = (GetWindowLongPtr(hwnd, -20).ToInt64() & 0x8) != 0;
        SetWindowPos(hwnd, onTop ? new IntPtr(-2) : new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | Huma.Core.Native.WindowFrames.NoWait(hwnd)); // NOTOPMOST / TOPMOST; NOSIZE NOMOVE NOACTIVATE; not waiting for another program
    }

    /// <summary>To the next or previous virtual desktop (past the last: a new one), switching there with it.</summary>
    private static void ToDesktop(IntPtr hwnd, int by)
    {
        var desktops = VirtualDesktops.List();
        var here = VirtualDesktopControl.DesktopOf(hwnd) is { } id ? desktops.FindIndex(d => d.Id == id) : VirtualDesktopControl.CurrentIndex(desktops);
        var to = Math.Max(0, here) + by;
        if (to < 0) return;
        _ = VirtualDesktopControl.MoveWindow(hwnd, to); // past the last: a new desktop
    }

    /// <summary>Windows' own snapping, as its keys would (the window must be in front).</summary>
    private static void Snap(IntPtr hwnd, string keys)
    {
        if (GetForegroundWindow() != hwnd) SetForegroundWindow(hwnd);
        HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = keys });
    }

    /// <summary>To the next screen, at the same place on it (in proportion), zoomed again if it was.</summary>
    private static void NextScreen(IntPtr hwnd)
    {
        var screens = new List<Rect32>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(m, ref info)) screens.Add(info.Work);
            return true;
        }, IntPtr.Zero);
        if (screens.Count < 2) return;
        var here = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref here)) return;
        var index = screens.FindIndex(s => s.Equals(here.Work));
        var to = screens[(index + 1) % screens.Count];
        var zoomed = IsZoomed(hwnd);
        if (zoomed && !Huma.Core.Native.WindowFrames.RestoreWithin(hwnd)) return; // restored first, or Windows puts it back where it was; a stuck program is left alone
        GetWindowRect(hwnd, out var r);
        var from = here.Work;
        var (fw, fh, tw, th) = (Math.Max(1, from.Right - from.Left), Math.Max(1, from.Bottom - from.Top), to.Right - to.Left, to.Bottom - to.Top);
        var w = Math.Min(r.Right - r.Left, tw);
        var h = Math.Min(r.Bottom - r.Top, th);
        var x = to.Left + (int)((long)(r.Left - from.Left) * tw / fw);
        var y = to.Top + (int)((long)(r.Top - from.Top) * th / fh);
        x = Math.Clamp(x, to.Left, to.Right - w);
        y = Math.Clamp(y, to.Top, to.Bottom - h);
        SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, 0x0004 | 0x0010 | Huma.Core.Native.WindowFrames.NoWait(hwnd)); // NOZORDER NOACTIVATE
        if (zoomed) ShowWindowAsync(hwnd, 3);
    }

    /// <summary>The program of a window, as a file name ("notepad.exe"); null if Windows won't say (a program run as administrator, say).</summary>
    public static string? ProgramOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? Path.GetFileName(path.ToString()) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect32 Monitor, Work;
        public uint Flags;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
