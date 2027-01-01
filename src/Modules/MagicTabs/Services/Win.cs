using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MagicTabs.Services;

/// <summary>What the groups need to know of, and do to, other programs' windows.</summary>
internal static class Win
{
    public const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_CHILD = 0x40000000;
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200, SWP_ASYNCWINDOWPOS = 0x4000;
    public const int SW_SHOWNOACTIVATE = 4, SW_MAXIMIZE = 3, SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9;

    /// <summary>Not programs' windows, or not ones to group.</summary>
    private static readonly HashSet<string> SkippedClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "#32768", "Windows.UI.Core.CoreWindow",
        "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "ForegroundStaging", "MultitaskingViewFrame",
    };

    /// <summary>For live tests: only windows whose title starts with this are grouped, so nobody else's windows change.</summary>
    internal static readonly string? OnlyTitles = Environment.GetEnvironmentVariable("HUMA_TEST_GROUPS_ONLY");

    /// <summary>
    /// A program's window that can be in a group: shown, resizable, not HDE's; run as administrator
    /// only while HDE's helper for those runs (or, <paramref name="orAsk"/>, if it may be asked for).
    /// </summary>
    public static bool Groupable(IntPtr hwnd, bool orAsk = false)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId || pid == 0) return false;
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((style & WS_CHILD) != 0 || (style & (WS_CAPTION | WS_THICKFRAME)) == 0) return false;
        if ((ex & (WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE)) != 0) return false;
        if (GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return false; // a dialog or a palette of another window
        if (Cloaked(hwnd) || SkippedClasses.Contains(ClassOf(hwnd))) return false;
        var title = TitleOf(hwnd);
        if (title.Length == 0 || (OnlyTitles is { Length: > 0 } only && !title.StartsWith(only, StringComparison.Ordinal))) return false;
        if (!IsIconic(hwnd)) // a minimized window's size says nothing
        {
            var frame = Frame(hwnd);
            var dpi = Math.Max(96, GetDpiForWindow(hwnd));
            if (frame.Right - frame.Left < 160 * dpi / 96 || frame.Bottom - frame.Top < 100 * dpi / 96) return false;
        }
        return orAsk || !Elevated(pid) || AdminWindows.Running;
    }

    /// <summary>
    /// Could be a program's main window, from what costs nothing to ask (no process opened): for
    /// sorting out the many windows shown every moment (menus, tooltips) before <see cref="Groupable"/>.
    /// </summary>
    public static bool MaybeMain(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return false;
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        return (style & WS_CHILD) == 0 && (style & (WS_CAPTION | WS_THICKFRAME)) != 0 && (ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) == 0;
    }

    /// <summary>The process runs as administrator (or HDE can't tell): its windows can't be moved from here.</summary>
    public static bool Elevated(uint pid)
    {
        // By process id and when the process started: Windows gives a process id to a new process
        // once the old one is gone, and the new one may not be elevated (or may be).
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return true;
        long born;
        try { born = GetProcessTimes(process, out var created, out _, out _, out _) ? created : 0; }
        finally { CloseHandle(process); }
        lock (ElevatedKnown)
        {
            if (ElevatedKnown.TryGetValue((pid, born), out var known)) return known;
            if (ElevatedKnown.Count > 256) ElevatedKnown.Clear();
            return ElevatedKnown[(pid, born)] = AskElevated(pid);
        }
    }

    /// <summary>What <see cref="Elevated"/> found, by process (asked once: it opens the process's token).</summary>
    private static readonly Dictionary<(uint Pid, long Born), bool> ElevatedKnown = new();

    private static bool AskElevated(uint pid)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return true;
        try
        {
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return true;
            try
            {
                return !GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, sizeof(int), out _) || elevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public static int ProcessOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    /// <summary>The window's program, its full path; null if Windows doesn't say.</summary>
    public static string? ProgramOf(IntPtr hwnd)
    {
        var process = OpenProcess(0x1000, false, (uint)ProcessOf(hwnd));
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The program's file name ("notepad.exe").</summary>
    public static string? ExeOf(IntPtr hwnd) => ProgramOf(hwnd) is { } path ? Path.GetFileName(path) : null;

    public static string TitleOf(IntPtr hwnd)
    {
        var text = new StringBuilder(512);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    public static string ClassOf(IntPtr hwnd)
    {
        var text = new StringBuilder(256);
        GetClassName(hwnd, text, text.Capacity);
        return text.ToString();
    }

    public static bool Cloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>The window as Windows draws it (without the invisible borders for resizing).</summary>
    public static Rect Frame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out Rect frame, Marshal.SizeOf<Rect>()) == 0 && frame.Right > frame.Left) return frame;
        GetWindowRect(hwnd, out var rect);
        return rect;
    }

    public static Rect WindowRect(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var rect);
        return rect;
    }

    /// <summary>The height of a title bar Windows draws, in the window's pixels.</summary>
    public static int CaptionHeight(IntPtr hwnd)
    {
        var dpi = Math.Max(96, GetDpiForWindow(hwnd));
        return GetSystemMetricsForDpi(4 /* SM_CYCAPTION */, dpi) + GetSystemMetricsForDpi(92 /* SM_CXPADDEDBORDER */, dpi) + GetSystemMetricsForDpi(33 /* SM_CYSIZEFRAME */, dpi);
    }

    public static double Scale(IntPtr hwnd) => Math.Max(96, GetDpiForWindow(hwnd)) / 96.0;

    /// <summary>The work area of the screen the window is on.</summary>
    public static Rect WorkArea(IntPtr hwnd)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
        return info.Work;
    }

    /// <summary>The screen the window is on, whole.</summary>
    public static Rect Screen(IntPtr hwnd)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
        return info.Monitor;
    }

    /// <summary>Puts <paramref name="hwnd"/> exactly over <paramref name="target"/> (a drawn frame), just behind <paramref name="after"/>.</summary>
    public static void Cover(IntPtr hwnd, Rect target, IntPtr after)
    {
        var to = GroupLogic.Cover(target.Tuple, WindowRect(hwnd).Tuple, Frame(hwnd).Tuple);
        // Asynchronous: a program that's busy (or hung) never holds HDE up.
        SetWindowPos(hwnd, after, to.Left, to.Top, to.Width, to.Height,
            SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS | (after == IntPtr.Zero ? SWP_NOZORDER : 0));
    }

    /// <summary>Moves or sizes a window; one run as administrator through HDE's helper for those.</summary>
    public static bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags) =>
        AdminWindows.Handles(hwnd) ? AdminWindows.SetWindowPos(hwnd, after, x, y, cx, cy, flags) : SetWindowPosNative(hwnd, after, x, y, cx, cy, flags);

    /// <summary>Shows, minimizes, maximizes or restores a window; one run as administrator through the helper.</summary>
    public static bool ShowWindowAsync(IntPtr hwnd, int command) =>
        AdminWindows.Handles(hwnd) ? AdminWindows.ShowWindow(hwnd, command) : ShowWindowAsyncNative(hwnd, command);

    /// <summary>Starts moving the window with the mouse, as if its title bar were held (the button is down).</summary>
    public static void StartMove(IntPtr hwnd)
    {
        SetForegroundWindow(hwnd);
        ReleaseCapture();
        if (AdminWindows.Handles(hwnd)) AdminWindows.StartMove(hwnd);
        else PostMessage(hwnd, 0x0112 /* WM_SYSCOMMAND */, new IntPtr(0xF012) /* SC_MOVE | HTCAPTION */, IntPtr.Zero);
    }

    public static void Close(IntPtr hwnd)
    {
        if (AdminWindows.Handles(hwnd)) AdminWindows.Close(hwnd, viaMenu: true);
        else PostMessage(hwnd, 0x0112, new IntPtr(0xF060) /* SC_CLOSE */, IntPtr.Zero);
    }

    public static void Activate(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
        SetForegroundWindow(hwnd);
    }

    public static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static (int X, int Y) Cursor()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    /// <summary>The top-level windows, front to back.</summary>
    public static List<IntPtr> TopLevel()
    {
        var list = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            list.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Makes <paramref name="window"/> (one of HDE's) owned by <paramref name="owner"/>: above it always, minimized and hidden with it.</summary>
    public static void SetOwner(IntPtr window, IntPtr owner) => SetWindowLongPtr(window, -8 /* GWLP_HWNDPARENT */, owner);

    /// <summary>Makes one of HDE's windows a tool window that never takes the focus (and, if asked, lets the mouse through).</summary>
    public static void MakeTool(IntPtr window, bool clickThrough = false)
    {
        var ex = GetWindowLongPtr(window, -20).ToInt64() | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        if (clickThrough) ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
        SetWindowLongPtr(window, -20, new IntPtr(ex));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;

        public Rect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public (int, int, int, int) Tuple => (Left, Top, Right, Bottom);
        public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
        public bool SameAs(Rect o) => Left == o.Left && Top == o.Top && Right == o.Right && Bottom == o.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    public delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "ShowWindowAsync")] private static extern bool ShowWindowAsyncNative(IntPtr hwnd, int command);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool SetWindowPosNative(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int returned);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
