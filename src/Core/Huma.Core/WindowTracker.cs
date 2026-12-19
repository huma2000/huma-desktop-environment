using System.Runtime.InteropServices;
using System.Text;
using Huma.Core.Native;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core;

/// <summary>A program window as the taskbar would show it.</summary>
/// <param name="Handle">The window.</param>
/// <param name="Title">Its title.</param>
/// <param name="ProcessId">The process it belongs to.</param>
/// <param name="ProgramPath">That process's program file, if Windows lets HUMA read it.</param>
/// <param name="Monitor">The monitor it's on (mostly), as an HMONITOR.</param>
/// <param name="Desktop">The virtual desktop it's on; null if Windows doesn't say.</param>
/// <param name="Minimized">Whether it's minimized.</param>
/// <param name="AppId">The app ID it gives itself or its packaged app's (AppUserModelID); null if none.</param>
/// <param name="Attention">It flashed to ask for attention, and hasn't been brought to the front since.</param>
public sealed record TrackedWindow(IntPtr Handle, string Title, int ProcessId, string? ProgramPath, IntPtr Monitor,
    Guid? Desktop, bool Minimized, string? AppId = null, bool Attention = false)
{
    /// <summary>What the taskbar groups it by: its app ID, or else its program.</summary>
    public string Group => AppId ?? ProgramPath?.ToLowerInvariant() ?? $"process:{ProcessId}";
}

/// <summary>
/// The program windows that are open (the ones a taskbar lists: on any virtual desktop, minimized
/// or not), kept up to date from Windows' accessibility events, plus which one is in front. For
/// docks, window lists and the like. Create it on a thread that runs a message loop (the UI thread):
/// its events come on that thread. Nothing is polled; it costs nothing while windows don't change.
/// </summary>
/// <remarks>
/// Moving a window to another monitor is seen when the user lets go of it, and whenever the window
/// is minimized, restored or brought to the front. Moved by other means (Win+Shift+arrow, snapping by
/// keys, another program), it's seen at once while <see cref="FollowScreens"/> is on, and otherwise at the
/// next of those or with <see cref="Refresh"/>. Moves are listened to on the listed windows' threads
/// only: from every program they'd come with an event for each movement of the mouse pointer too.
/// </remarks>
public sealed class WindowTracker : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_CLOAKED = 0x8017;
    private const uint EVENT_OBJECT_UNCLOAKED = 0x8018;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const int OBJID_WINDOW = 0;
    private const uint GA_ROOT = 2;
    private const uint GW_OWNER = 4;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int DWMWA_CLOAKED = 14;
    /// <summary>Cloaked by the shell: on another virtual desktop (or a suspended store app).</summary>
    internal const int DWM_CLOAKED_SHELL = 0x2;
    private const int GWL_STYLE = -16;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private readonly Dictionary<IntPtr, TrackedWindow> _windows = new();
    private readonly Dictionary<int, string?> _programs = new();
    /// <summary>Windows' app IDs, read again when they're shown or come to the front (apps may set them late).</summary>
    private readonly Dictionary<IntPtr, string?> _appIds = new();
    private readonly List<IntPtr> _hooks = new();
    private readonly WinEventProc _proc; // kept: Windows calls it for as long as the hooks exist
    private readonly IVirtualDesktopManager? _desktops;
    /// <summary>Windows that flashed for attention (from the shell hook), until they come to the front.</summary>
    private readonly HashSet<IntPtr> _attention = new();
    private System.Windows.Interop.HwndSource? _shellHook;
    private int _shellHookMessage;
    private const int HSHELL_FLASH = 0x8006, HSHELL_WINDOWDESTROYED = 2, HSHELL_REDRAW = 6;

    public WindowTracker()
    {
        _proc = OnEvent;
        try { _desktops = (IVirtualDesktopManager)new VirtualDesktopManager(); }
        catch (Exception ex) { Log.Error("Virtual desktops aren't available to the window list", ex); }

        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        // Destroy, show and hide (not create: a window that becomes visible also says it's shown).
        // Titles come from the shell's redraw notice (HookShell), sent only for windows a taskbar
        // lists: every program's name changes (browsers' pages, editors) would otherwise each be a
        // call into HDE's UI thread.
        Hook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);
        HookShell();
        Refresh();
        Foreground = GetForegroundWindow();
    }

    /// <summary>
    /// Windows tell the shell (the taskbar) when they flash for attention or change their title; HDE
    /// listens too, with a hidden window of its own registered for the shell's messages.
    /// </summary>
    private void HookShell()
    {
        try
        {
            _shellHook = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("HUMA shell hook")
            {
                WindowStyle = unchecked((int)0x80000000), // a popup, never shown
                ExtendedWindowStyle = (int)WS_EX_TOOLWINDOW,
                Width = 0, Height = 0,
            });
            _shellHookMessage = (int)RegisterWindowMessage("SHELLHOOK");
            _shellHook.AddHook(OnShellMessage);
            if (!RegisterShellHookWindow(_shellHook.Handle)) Log.Error("Windows didn't let HUMA follow windows asking for attention");
        }
        catch (Exception ex)
        {
            Log.Error("Following windows that ask for attention isn't possible", ex);
        }
    }

    private IntPtr OnShellMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != _shellHookMessage || _shellHookMessage == 0) return IntPtr.Zero;
        try
        {
            if ((int)wParam == HSHELL_FLASH && lParam != Foreground && _attention.Add(lParam)) Update(lParam);
            else if ((int)wParam == HSHELL_WINDOWDESTROYED) _attention.Remove(lParam);
            else if ((int)wParam == HSHELL_REDRAW) Update(lParam); // its title changed
        }
        catch (Exception ex)
        {
            Log.Error("A window asking for attention couldn't be followed", ex);
        }
        return IntPtr.Zero;
    }

    private bool _followScreens;
    /// <summary>The listed windows' threads whose moves are listened to, and each one's hook.</summary>
    private readonly Dictionary<uint, IntPtr> _moves = new();

    /// <summary>Which monitor a window is on (the tests have more monitors than the PC).</summary>
    internal Func<IntPtr, IntPtr> MonitorOf { get; set; } = hwnd => MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

    /// <summary>Every window is followed from one screen to another however it's moved. Only worth it with several screens.</summary>
    public bool FollowScreens
    {
        get => _followScreens;
        set
        {
            if (_followScreens == value) return;
            _followScreens = value;
            if (value) foreach (var window in _windows.Keys) FollowMoves(window);
            else ForgetMoves(_moves.Keys.ToList());
        }
    }

    /// <summary>How many threads' moves are listened to.</summary>
    internal int MovesFollowed => _moves.Count;

    /// <summary>Listens to the moves of a window's thread (once, however many windows it has).</summary>
    private void FollowMoves(IntPtr hwnd)
    {
        var thread = GetWindowThreadProcessId(hwnd, out var process);
        if (thread == 0 || _moves.ContainsKey(thread)) return;
        var hook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, process, thread, WINEVENT_OUTOFCONTEXT);
        if (hook != IntPtr.Zero) _moves[thread] = hook;
    }

    private void ForgetMoves(IReadOnlyList<uint> threads)
    {
        foreach (var thread in threads)
            if (_moves.Remove(thread, out var hook)) UnhookWinEvent(hook);
    }

    /// <summary>The program windows open now.</summary>
    public IReadOnlyCollection<TrackedWindow> Windows => _windows.Values;

    /// <summary>The window in front (any window, also one that isn't listed).</summary>
    public IntPtr Foreground { get; private set; }

    /// <summary>A window opened, or became one a taskbar lists.</summary>
    public event Action<TrackedWindow>? Added;

    /// <summary>A window's title, monitor, virtual desktop or minimized state changed.</summary>
    public event Action<TrackedWindow>? Changed;

    /// <summary>A window closed, or isn't one a taskbar lists any more.</summary>
    public event Action<TrackedWindow>? Removed;

    /// <summary>Another window came to the front.</summary>
    public event Action<IntPtr>? ForegroundChanged;

    /// <summary>Looks at every window again (after a change of monitors, say).</summary>
    public void Refresh()
    {
        var seen = new HashSet<IntPtr>();
        EnumWindows((hwnd, _) => { seen.Add(hwnd); Update(hwnd); return true; }, IntPtr.Zero);
        foreach (var gone in _windows.Keys.Where(h => !seen.Contains(h)).ToList()) Remove(gone);
    }

    private void Hook(uint from, uint to)
    {
        var hook = SetWinEventHook(from, to, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (hook == IntPtr.Zero) Log.Error($"Following windows (events {from:X}-{to:X}) isn't possible");
        else _hooks.Add(hook);
    }

    private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;
        try
        {
            switch (type)
            {
                case EVENT_OBJECT_DESTROY:
                    Remove(hwnd);
                    break;
                case EVENT_OBJECT_LOCATIONCHANGE:
                    // Many of these while it's dragged: only another screen matters.
                    if (_windows.TryGetValue(hwnd, out var moved) && MonitorOf(hwnd) != moved.Monitor) Update(hwnd);
                    break;
                case EVENT_SYSTEM_FOREGROUND:
                    _appIds.Remove(hwnd);
                    _attention.Remove(hwnd); // seen
                    Foreground = hwnd;
                    Update(hwnd);
                    ForegroundChanged?.Invoke(hwnd);
                    break;
                default:
                    // Child windows send most of these events: only top-level ones are looked at.
                    if (GetAncestor(hwnd, GA_ROOT) != hwnd) break;
                    if (type == EVENT_OBJECT_SHOW) _appIds.Remove(hwnd);
                    Update(hwnd);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Following a window failed", ex);
        }
    }

    private void Update(IntPtr hwnd)
    {
        var listed = Describe(hwnd);
        var known = _windows.TryGetValue(hwnd, out var before);
        if (listed is null)
        {
            _appIds.Remove(hwnd);
            if (known) Remove(hwnd);
            return;
        }
        _windows[hwnd] = listed;
        if (!known && _followScreens) FollowMoves(hwnd);
        if (!known) Added?.Invoke(listed);
        else if (listed != before) Changed?.Invoke(listed);
    }

    private void Remove(IntPtr hwnd)
    {
        _appIds.Remove(hwnd);
        _attention.Remove(hwnd);
        if (!_windows.Remove(hwnd, out var gone)) return;
        if (!_windows.Values.Any(w => w.ProcessId == gone.ProcessId)) _programs.Remove(gone.ProcessId);
        if (_followScreens)
        {
            // The threads that still have a listed window are kept.
            var used = _windows.Keys.Select(h => GetWindowThreadProcessId(h, out _)).ToHashSet();
            ForgetMoves(_moves.Keys.Where(t => !used.Contains(t)).ToList());
        }
        Removed?.Invoke(gone);
    }

    /// <summary>The window as listed, or null if a taskbar wouldn't list it.</summary>
    private TrackedWindow? Describe(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd)) return null;
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        var owned = GetWindow(hwnd, GW_OWNER) != IntPtr.Zero;
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int));
        Guid? desktop = null;
        bool? onCurrent = null;
        if (_desktops is not null)
        {
            if (_desktops.GetWindowDesktopId(hwnd, out var id) == 0 && id != Guid.Empty) desktop = id;
            if (_desktops.IsWindowOnCurrentVirtualDesktop(hwnd, out var current) == 0) onCurrent = current;
        }
        if (!IsListed(ex, owned, cloaked, onCurrent)) return null;
        // Store apps' inner windows (and notifications, the Start menu…): their frame window is the one listed.
        if (ClassOf(hwnd) == "Windows.UI.Core.CoreWindow") return null;

        GetWindowThreadProcessId(hwnd, out var pid);
        var length = GetWindowTextLength(hwnd);
        var title = new StringBuilder(length + 1);
        if (length > 0) GetWindowText(hwnd, title, title.Capacity);
        if (!_appIds.TryGetValue(hwnd, out var appId)) _appIds[hwnd] = appId = WindowApps.AppId(hwnd, (int)pid);
        return new TrackedWindow(hwnd, title.ToString(), (int)pid, Program((int)pid),
            MonitorOf(hwnd), desktop, IsIconic(hwnd), appId, _attention.Contains(hwnd));
    }

    /// <summary>
    /// The taskbar's rule for a visible top-level window: tool windows, windows that never take the
    /// focus and owned windows (dialogs) aren't listed unless they ask to be (WS_EX_APPWINDOW).
    /// Cloaked windows aren't listed, except those the shell hides because they're on another
    /// virtual desktop. <paramref name="onCurrentDesktop"/>: null if Windows doesn't say.
    /// </summary>
    internal static bool IsListed(long exStyle, bool owned, int cloaked, bool? onCurrentDesktop)
    {
        if (cloaked != 0 && !(cloaked == DWM_CLOAKED_SHELL && onCurrentDesktop == false)) return false;
        if ((exStyle & WS_EX_APPWINDOW) != 0) return true;
        return (exStyle & WS_EX_TOOLWINDOW) == 0 && (exStyle & WS_EX_NOACTIVATE) == 0 && !owned;
    }

    /// <summary>The program file of a process, read once per process.</summary>
    private string? Program(int pid)
    {
        if (_programs.TryGetValue(pid, out var known)) return known;
        string? path = null;
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (process != IntPtr.Zero)
        {
            var text = new StringBuilder(1024);
            var size = text.Capacity;
            if (QueryFullProcessImageName(process, 0, text, ref size)) path = text.ToString();
            CloseHandle(process);
        }
        return _programs[pid] = path;
    }

    public void Dispose()
    {
        foreach (var hook in _hooks) UnhookWinEvent(hook);
        _hooks.Clear();
        FollowScreens = false;
        if (_shellHook is not null)
        {
            DeregisterShellHookWindow(_shellHook.Handle);
            _shellHook.Dispose();
            _shellHook = null;
        }
        if (_desktops is not null) Marshal.ReleaseComObject(_desktops);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManager { }

    /// <summary>Windows' documented virtual desktop interface (shobjidl_core.h).</summary>
    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool onCurrent);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid desktop);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid desktop);
    }
}
