using System.Buffers.Binary;
using System.Runtime.InteropServices;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// Other programs' app bars when there's no Explorer (HDE as the shell, v0.34). <c>SHAppBarMessage</c>
/// sends <c>WM_COPYDATA</c> 0 to the first <c>Shell_TrayWnd</c>, which is HDE's then. HDE keeps the
/// bars' bands with the docks' (<see cref="WorkAreas"/>), answers where a bar may go, and tells bars
/// when their band moves or a program goes full screen, as Explorer does. While Explorer runs,
/// everything goes on to it unchanged.
/// </summary>
public sealed partial class TrayService
{
    private const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_GETSTATE = 4, ABM_GETTASKBARPOS = 5,
        ABM_ACTIVATE = 6, ABM_GETAUTOHIDEBAR = 7, ABM_SETAUTOHIDEBAR = 8, ABM_WINDOWPOSCHANGED = 9, ABM_SETSTATE = 10,
        ABM_GETAUTOHIDEBAREX = 11, ABM_SETAUTOHIDEBAREX = 12;
    private const int ABN_FULLSCREENAPP = 2, ABS_ALWAYSONTOP = 2;

    /// <summary>At most this many bars kept, and this many of one program (any program can ask).</summary>
    private const int MostAppBars = 32, MostAppBarsPerProgram = 8;

    /// <summary>One app bar message as it arrives (APPBARMSGDATA3264: the same from 32- and 64-bit programs).</summary>
    public sealed record AppBarCall(int Message, IntPtr Window, uint Callback, int Edge, NativeMethods.RECT Rect, long LParam, IntPtr Shared, uint ProcessId);

    // The tray thread's own: registered bars and their callback messages, the auto-hide bars per screen and edge.
    private readonly Dictionary<IntPtr, uint> _appBars = new();
    private readonly Dictionary<(NativeMethods.RECT Monitor, int Edge), IntPtr> _autoHide = new();
    private readonly Dictionary<NativeMethods.RECT, bool> _fullScreen = new();

    /// <summary>APPBARMSGDATA3264: APPBARDATA3264 (cbSize, hWnd, uCallbackMessage, uEdge, rc, lParam as 64 bits), dwMessage, hSharedMemory, dwSourceProcessId.</summary>
    public static AppBarCall? ReadAppBar(byte[] data)
    {
        if (data.Length < 52) return null;
        var rect = new NativeMethods.RECT
        {
            Left = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16)), Top = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(20)),
            Right = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24)), Bottom = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(28)),
        };
        return new AppBarCall(
            Message: BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(40)),
            Window: (IntPtr)BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)),
            Callback: BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)),
            Edge: BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12)),
            Rect: rect,
            LParam: BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(32)),
            // Newer Windows 11 builds send 64 bytes: the shared memory in 64 bits, so it and the process are further on.
            Shared: data.Length >= 64 ? (IntPtr)BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(48)) : (IntPtr)BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(44)),
            ProcessId: BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Length >= 64 ? 56 : 48)));
    }

    /// <summary>
    /// Whether a message can be right. Windows doesn't tell who sent one (the process ID in it is the
    /// sender's word, and newer Windows puts HDE's there), so a program can name another's window
    /// here; it could as well move or close that window itself (sandboxed programs, which can't,
    /// can't send this either). What's refused is what no program needs: a window that isn't there, an
    /// edge no screen has, and HDE's own windows (docks ask <see cref="WorkAreas"/> directly, so a
    /// message about one comes from something else).
    /// </summary>
    /// <param name="owner">The process the window really belongs to; 0: there's no such window.</param>
    internal static bool Plausible(AppBarCall call, uint owner, uint hde)
    {
        if (call.Window != IntPtr.Zero && (owner == 0 || owner == hde)) return false;
        if (call.Window == IntPtr.Zero && call.Message is ABM_NEW or ABM_REMOVE or ABM_QUERYPOS or ABM_SETPOS or ABM_SETAUTOHIDEBAR or ABM_SETAUTOHIDEBAREX) return false;
        return call.Edge is >= 0 and <= 3
            || call.Message is not (ABM_QUERYPOS or ABM_SETPOS or ABM_GETAUTOHIDEBAR or ABM_GETAUTOHIDEBAREX or ABM_SETAUTOHIDEBAR or ABM_SETAUTOHIDEBAREX);
    }

    private static uint OwnerOf(IntPtr window)
    {
        NativeMethods.GetWindowThreadProcessId(window, out var pid);
        return pid;
    }

    /// <summary>The thickness a bar asks for: its rectangle's depth from its edge.</summary>
    public static int Thickness(int edge, NativeMethods.RECT rect) => edge is WorkAreas.Top or WorkAreas.Bottom ? rect.Height : rect.Width;

    private IntPtr AppBar(byte[] bytes)
    {
        if (ReadAppBar(bytes) is not { } call || !Plausible(call, OwnerOf(call.Window), (uint)Environment.ProcessId)) return IntPtr.Zero;
        switch (call.Message)
        {
            case ABM_NEW:
                if (_appBars.ContainsKey(call.Window) || _appBars.Count >= MostAppBars
                    || _appBars.Keys.Count(w => OwnerOf(w) == OwnerOf(call.Window)) >= MostAppBarsPerProgram) return IntPtr.Zero;
                // Bars are told things with a message of their own. Windows' own messages (closing, keys…) aren't sent for anyone.
                _appBars[call.Window] = call.Callback >= WM_USER ? call.Callback : 0;
                return (IntPtr)1;
            case ABM_REMOVE:
                _appBars.Remove(call.Window);
                foreach (var key in _autoHide.Where(a => a.Value == call.Window).Select(a => a.Key).ToList()) _autoHide.Remove(key);
                WorkAreas.Release(call.Window);
                return (IntPtr)1;
            case ABM_QUERYPOS or ABM_SETPOS when _appBars.TryGetValue(call.Window, out var callback):
            {
                var monitor = MonitorOf(call.Rect);
                var thickness = Thickness(call.Edge, call.Rect);
                var band = call.Message == ABM_SETPOS
                    ? WorkAreas.Reserve(call.Window, callback, monitor, call.Edge, thickness)
                    : WorkAreas.Query(call.Window, monitor, call.Edge, thickness);
                return Answer(call, band, null) ? (IntPtr)1 : IntPtr.Zero;
            }
            case ABM_GETSTATE:
                return (IntPtr)ABS_ALWAYSONTOP;
            case ABM_GETTASKBARPOS:
                // The first band on the main screen stands for the taskbar (a dock, as a rule).
                return WorkAreas.First(PrimaryMonitor()) is { } first && Answer(call, first.Band, first.Edge) ? (IntPtr)1 : IntPtr.Zero;
            case ABM_GETAUTOHIDEBAR:
                return _autoHide.GetValueOrDefault((PrimaryMonitor(), call.Edge));
            case ABM_GETAUTOHIDEBAREX:
                return _autoHide.GetValueOrDefault((MonitorOf(call.Rect), call.Edge));
            case ABM_SETAUTOHIDEBAR or ABM_SETAUTOHIDEBAREX:
            {
                var key = (call.Message == ABM_SETAUTOHIDEBAR ? PrimaryMonitor() : MonitorOf(call.Rect), call.Edge);
                var holder = _autoHide.GetValueOrDefault(key);
                if (holder != IntPtr.Zero && !IsWindow(holder)) holder = IntPtr.Zero;
                if (call.LParam != 0)
                {
                    if (holder != IntPtr.Zero && holder != call.Window) return IntPtr.Zero; // one per edge
                    _autoHide[key] = call.Window;
                }
                else if (holder == call.Window) _autoHide.Remove(key);
                return (IntPtr)1;
            }
            case ABM_ACTIVATE or ABM_WINDOWPOSCHANGED or ABM_SETSTATE:
                return (IntPtr)1;
            default:
                return IntPtr.Zero;
        }
    }

    /// <summary>The rectangle (and edge) written back where the program waits for it: its APPBARDATA in the shared memory it sent.</summary>
    internal static bool Answer(AppBarCall call, NativeMethods.RECT rect, int? edge)
    {
        // Newer Windows: a global atom, which only SHLockShared can read.
        if ((long)call.Shared is >= 0xC000 and <= 0xFFFF && GlobalGetAtomName((ushort)call.Shared, new char[256], 256) > 0) return Write(call.Shared, call.ProcessId, rect, edge);
        // Older Windows: a handle of the sender's. Never with HDE's own process ID: SHLockShared would
        // then take the number for an address in HDE, and read and write wherever the sender says.
        if (call.Shared == IntPtr.Zero || call.ProcessId == Environment.ProcessId) return false;
        var process = OpenProcess(0x40 /* PROCESS_DUP_HANDLE */, false, call.ProcessId);
        if (process == IntPtr.Zero) return false;
        var copied = DuplicateHandle(process, call.Shared, GetCurrentProcess(), out var shared, 0, false, 0x2 /* DUPLICATE_SAME_ACCESS */);
        CloseHandle(process);
        if (!copied) return false;
        try { return RealMemory(shared) && Write(call.Shared, call.ProcessId, rect, edge); }
        finally { CloseHandle(shared); }
    }

    /// <summary>
    /// Whether shared memory can be written to. Only set aside and never given, or a file's (which
    /// may go away), reading or writing it would end HDE, and SHLockShared reads it at once.
    /// </summary>
    internal static bool RealMemory(IntPtr shared)
    {
        var view = MapViewOfFile(shared, 0x6 /* FILE_MAP_READ | FILE_MAP_WRITE */, 0, 0, 0);
        if (view == IntPtr.Zero) return false;
        try
        {
            return VirtualQuery(view, out var memory, Marshal.SizeOf<MemoryInfo>()) != 0
                && memory.State == 0x1000 /* MEM_COMMIT */ && memory.Protect == 0x4 /* PAGE_READWRITE */
                && GetMappedFileName(GetCurrentProcess(), view, new char[260], 260) == 0;
        }
        finally { UnmapViewOfFile(view); }
    }

    private static bool Write(IntPtr shared, uint process, NativeMethods.RECT rect, int? edge)
    {
        var view = SHLockShared(shared, process);
        if (view == IntPtr.Zero) return false;
        try
        {
            if (edge is { } e) Marshal.WriteInt32(view, 12, e);
            Marshal.WriteInt32(view, 16, rect.Left);
            Marshal.WriteInt32(view, 20, rect.Top);
            Marshal.WriteInt32(view, 24, rect.Right);
            Marshal.WriteInt32(view, 28, rect.Bottom);
            return true;
        }
        finally
        {
            SHUnlockShared(view);
        }
    }

    private static NativeMethods.RECT MonitorOf(NativeMethods.RECT rect)
    {
        var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
        NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONEAREST), ref info);
        return info.rcMonitor;
    }

    private static NativeMethods.RECT PrimaryMonitor()
    {
        var origin = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1, Bottom = 1 };
        return MonitorOf(origin);
    }

    /// <summary>
    /// Bars that ended without saying so are let go, and bars are told when the window in front
    /// covers their whole screen (a game, a video) and when it no longer does. Every few seconds,
    /// and as the window in front changes. Only without Explorer.
    /// </summary>
    private void FollowAppBars()
    {
        if (_explorer != IntPtr.Zero && IsWindow(_explorer)) return;
        foreach (var gone in _appBars.Keys.Where(w => !IsWindow(w)).ToList()) _appBars.Remove(gone);
        WorkAreas.Prune();
        var bars = WorkAreas.All();
        if (bars.Count == 0) return;
        var front = NativeMethods.GetForegroundWindow();
        NativeMethods.RECT? covered = null;
        if (front != IntPtr.Zero && FullScreen(front, out var screen)) covered = screen;
        foreach (var monitor in bars.Select(b => b.Monitor).Distinct())
        {
            var now = covered is { } c && c.Equals(monitor);
            if (_fullScreen.TryGetValue(monitor, out var was) && was == now) continue;
            _fullScreen[monitor] = now;
            if (!was && !now) continue; // nothing to say the first time
            foreach (var bar in bars.Where(b => b.Monitor.Equals(monitor) && b.Callback != 0))
                PostMessage(bar.Window, (int)bar.Callback, (IntPtr)ABN_FULLSCREENAPP, (IntPtr)(now ? 1 : 0));
        }
    }

    /// <summary>A program's window covering its whole screen (not the desktop, not HDE's own).</summary>
    private static bool FullScreen(IntPtr window, out NativeMethods.RECT monitor)
    {
        monitor = default;
        if (!NativeMethods.GetWindowRect(window, out var rect)) return false;
        NativeMethods.GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId) return false;
        var name = new System.Text.StringBuilder(32);
        _ = GetClassName(window, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        monitor = MonitorOf(rect);
        return rect.Left <= monitor.Left && rect.Top <= monitor.Top && rect.Right >= monitor.Right && rect.Bottom >= monitor.Bottom;
    }

    private WinEventProc? _foregroundProc;
    private IntPtr _foregroundHook;

    /// <summary>The window in front changing: a full-screen program may have come or gone (on the tray's thread).</summary>
    private void WatchForeground()
    {
        _foregroundProc = (_, _, _, _, _, _, _) => FollowAppBars();
        _foregroundHook = SetWinEventHook(3 /* EVENT_SYSTEM_FOREGROUND */, 3, IntPtr.Zero, _foregroundProc, 0, 0, 0);
    }

    private void StopWatchingForeground()
    {
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        _foregroundHook = IntPtr.Zero;
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    /// <summary>MEMORY_BASIC_INFORMATION (64-bit).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo { public nint Base, AllocationBase; public uint AllocationProtect; public ushort Partition; public nint Size; public uint State, Protect, Type; }

    [DllImport("kernel32.dll", EntryPoint = "GlobalGetAtomNameW", CharSet = CharSet.Unicode)] private static extern uint GlobalGetAtomName(ushort atom, [Out] char[] name, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool DuplicateHandle(IntPtr from, IntPtr handle, IntPtr to, out IntPtr copy, uint access, bool inherit, uint options);
    [DllImport("kernel32.dll")] private static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint high, uint low, nint size);
    [DllImport("kernel32.dll")] private static extern bool UnmapViewOfFile(IntPtr view);
    [DllImport("kernel32.dll", EntryPoint = "K32GetMappedFileNameW", CharSet = CharSet.Unicode)] private static extern uint GetMappedFileName(IntPtr process, IntPtr view, [Out] char[] name, uint size);
    [DllImport("kernel32.dll")] private static extern nint VirtualQuery(IntPtr address, out MemoryInfo info, nint size);
    [DllImport("shlwapi.dll", EntryPoint = "#8")] private static extern IntPtr SHLockShared(IntPtr shared, uint processId);
    [DllImport("shlwapi.dll", EntryPoint = "#9")] private static extern bool SHUnlockShared(IntPtr view);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
}
