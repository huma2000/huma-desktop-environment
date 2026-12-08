using System.Runtime.InteropServices;

namespace Huma.Spikes;

/// <summary>
/// Question: can HUMA receive the notification area's icons (v0.23), both while Explorer's taskbar
/// runs and when it doesn't?
///
/// Programs add, change and remove their icons with Shell_NotifyIcon, which sends a WM_COPYDATA to
/// the first window of class "Shell_TrayWnd" it finds, normally Explorer's taskbar. This spike makes
/// a second window of that class, topmost so it's found first, and asks every program to add its
/// icons again (the "TaskbarCreated" broadcast Explorer sends when it starts). Each message is
/// printed and passed on to Explorer's taskbar, if there is one, so its icons keep working; app
/// bar and icon-position requests that arrive the same way are passed on too. On Enter the window
/// goes away and programs are asked once more to add their icons, to Explorer again.
///
/// Things to watch: does Explorer take the top place back (it's topmost too), which programs
/// re-add their icons on request and which don't, and are the icons (32-bit handles, any process)
/// readable from here.
/// </summary>
internal static class TraySpike
{
    private const uint WM_COPYDATA = 0x004A;
    private const int SH_TRAY_DATA = 1;
    private const int TraySignature = 0x34753423;
    private static readonly IntPtr HWND_TOPMOST = new(-1), HWND_BROADCAST = new(0xFFFF);

    private static WndProc? _proc; // kept alive while the window exists
    private static IntPtr _explorerTray;

    public static int Run()
    {
        _explorerTray = FindWindow("Shell_TrayWnd", null);
        Console.WriteLine(_explorerTray == IntPtr.Zero
            ? "Explorer's taskbar isn't running: icons are only received."
            : $"Explorer's taskbar is {_explorerTray:X}: everything received is passed on to it.");

        _proc = WindowProc;
        var cls = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = GetModuleHandle(null), lpszClassName = "Shell_TrayWnd",
        };
        if (RegisterClassEx(ref cls) == 0)
        {
            Console.WriteLine($"FAILED: registering the window class ({Marshal.GetLastWin32Error()}).");
            return 2;
        }
        var window = CreateWindowEx(0x80 | 0x8 /* tool window, topmost */, "Shell_TrayWnd", "", 0x80000000 /* popup */,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, cls.hInstance, IntPtr.Zero);
        SetWindowPos(window, HWND_TOPMOST, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 /* no size, no move, no activate */);
        var found = FindWindow("Shell_TrayWnd", null);
        Console.WriteLine(found == window
            ? "This window is found first: programs talk to it now."
            : $"Explorer's taskbar is still found first ({found:X}): programs won't see this one.");

        var taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        SendNotifyMessage(HWND_BROADCAST, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
        Console.WriteLine("Asked every program to add its icons again. Press Enter to stop.");
        try
        {
            MessageLoop.RunUntilEnter();
        }
        finally
        {
            DestroyWindow(window);
            SendNotifyMessage(HWND_BROADCAST, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
            Console.WriteLine("Stopped; programs were asked to add their icons to Explorer again.");
        }
        return 0;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != WM_COPYDATA) return DefWindowProc(hwnd, msg, wParam, lParam);
        var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
        if ((int)data.dwData == SH_TRAY_DATA && data.cbData >= 32 + 256) Print(data.lpData);
        else Console.WriteLine($"  (request {data.dwData}, {data.cbData} bytes: passed on)");
        return _explorerTray != IntPtr.Zero ? SendMessage(_explorerTray, msg, wParam, lParam) : new IntPtr(1);
    }

    /// <summary>The shell's tray message: a signature, NIM_ADD/MODIFY/DELETE…, then NOTIFYICONDATA with 32-bit handles.</summary>
    private static void Print(IntPtr p)
    {
        if (Marshal.ReadInt32(p, 0) != TraySignature) return;
        var message = Marshal.ReadInt32(p, 4) switch { 0 => "add", 1 => "modify", 2 => "delete", 3 => "focus", 4 => "version", var m => m.ToString() };
        var owner = (uint)Marshal.ReadInt32(p, 12);
        var id = (uint)Marshal.ReadInt32(p, 16);
        var flags = (uint)Marshal.ReadInt32(p, 20);
        var icon = (uint)Marshal.ReadInt32(p, 28);
        var tip = (flags & 0x4) != 0 ? Marshal.PtrToStringUni(p + 32, 128).Split('\0')[0] : "";
        GetWindowThreadProcessId((IntPtr)owner, out var pid);
        string program;
        try { program = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch (Exception) { program = $"process {pid}"; }
        Console.WriteLine($"  {message,-7} {program,-24} id {id,-5} icon {(icon != 0 ? "yes" : "-"),-3} \"{tip}\"");
    }

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX cls);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool SendNotifyMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
