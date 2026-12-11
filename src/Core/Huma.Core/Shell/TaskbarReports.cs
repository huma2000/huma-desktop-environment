using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>How a window's progress looks (the taskbar's TBPFLAG values).</summary>
public enum TaskbarProgressState { None = 0, Indeterminate = 1, Normal = 2, Error = 4, Paused = 8 }

/// <summary>A window's progress: how it looks and how far it is (0 to 1).</summary>
public sealed record TaskbarProgress(TaskbarProgressState State, double Value);

/// <summary>
/// What programs tell the taskbar about their windows: progress (a download, a copy) and badges
/// (the small icon over a button). Programs send it to the window Explorer names in its taskbar's
/// "TaskbandHWND" property; HUMA puts its own window there, keeps what it reads and passes every
/// message on to Explorer, whose taskbar keeps working as before.
/// <para>
/// A program reads the property when it gets ready to talk to the taskbar and keeps the answer, so
/// only what it gets ready from now on comes here. When HUMA stops it puts Explorer's window back;
/// if HUMA was stopped abruptly, the next start finds Explorer's window again.
/// </para>
/// </summary>
public sealed class TaskbarReports : IDisposable
{
    private const int WM_USER = 0x400;
    private const int SetProgressValue = WM_USER + 64, SetProgressState = WM_USER + 65, SetOverlayIcon = WM_USER + 79;
    /// <summary>The messages ITaskbarList sends (WM_USER+50 to +99): all passed on to Explorer.</summary>
    private const int FirstMessage = WM_USER + 50, LastMessage = WM_USER + 99;
    private const string Property = "TaskbandHWND";
    private const uint SMTO_ABORTIFHUNG = 0x2, MSGFLT_ALLOW = 1;

    private static TaskbarReports? _current;
    private HwndSource? _window;
    private IntPtr _tray, _explorer;
    private readonly uint _taskbarCreated;
    private readonly Dictionary<IntPtr, TaskbarProgress> _progress = new();
    private readonly Dictionary<IntPtr, ImageSource> _badges = new();
    private System.Windows.Threading.DispatcherTimer? _retake;
    private long _lastError = -60_000;

    /// <summary>A window's progress or badge changed (raised on the UI thread).</summary>
    public event Action<IntPtr>? Changed;

    public TaskbarReports()
    {
        _window = new HwndSource(new HwndSourceParameters("HUMA taskbar reports")
        {
            WindowStyle = unchecked((int)0x80000000), // a popup, never shown
            ExtendedWindowStyle = (int)WS_EX_TOOLWINDOW,
            Width = 0, Height = 0,
        });
        _window.AddHook(OnMessage);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        if (Elevation.IsElevated)
        {
            // Windows keeps messages from lower integrity out. HUMA elevated lets ordinary programs
            // tell it, as they tell Explorer; not elevated, nothing needs letting in, and sandboxed
            // (low-integrity) programs stay out instead of reaching Explorer through HUMA.
            for (var msg = FirstMessage; msg <= LastMessage; msg++) ChangeWindowMessageFilterEx(_window.Handle, (uint)msg, MSGFLT_ALLOW, IntPtr.Zero);
            if (_taskbarCreated != 0) ChangeWindowMessageFilterEx(_window.Handle, _taskbarCreated, MSGFLT_ALLOW, IntPtr.Zero);
        }
        Take();
        if (_current is null)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => _current?.GiveBack();
            AppDomain.CurrentDomain.UnhandledException += (_, _) => _current?.GiveBack();
        }
        _current = this;
    }

    /// <summary>Whether programs' messages come here now (false: there's no Explorer taskbar to pass them on to).</summary>
    public bool Receiving => _window is not null && _tray != IntPtr.Zero && GetProp(_tray, Property) == _window.Handle;

    /// <summary>The window's progress; null if it shows none.</summary>
    public TaskbarProgress? Progress(IntPtr window) =>
        _progress.TryGetValue(window, out var progress) && progress.State != TaskbarProgressState.None ? progress : null;

    /// <summary>The window's badge; null if it has none.</summary>
    public ImageSource? Badge(IntPtr window) => _badges.GetValueOrDefault(window);

    /// <summary>Puts HUMA's window in the taskbar's property, remembering Explorer's to pass messages on to.</summary>
    private void Take()
    {
        if (_window is null) return;
        _tray = TrayService.ExplorerTray(); // not HUMA's own window of that class
        if (_tray == IntPtr.Zero)
        {
            // No Explorer (HDE as the shell, v0.32): HDE's own tray window is the taskbar programs
            // find, so the property goes there and the reports stop here. Its window starts after
            // this one, and says so with TaskbarCreated, which brings this back.
            var own = FindWindow("Shell_TrayWnd", null);
            if (own == IntPtr.Zero || !Ours(own)) return;
            _tray = own;
            _explorer = IntPtr.Zero;
            if (GetProp(_tray, Property) != _window.Handle && !SetProp(_tray, Property, _window.Handle))
                Log.Error("Windows didn't let HUMA receive programs' progress and badges");
            return;
        }
        var current = GetProp(_tray, Property);
        if (current == _window.Handle) return;
        // A window gone (HUMA stopped abruptly before) isn't Explorer's: its own is found instead.
        _explorer = current != IntPtr.Zero && IsWindow(current) && !Ours(current) ? current : FindChild(_tray, "MSTaskSwWClass", 4);
        if (_explorer == IntPtr.Zero)
        {
            Log.Error("Explorer's taskbar wasn't found: programs' progress and badges can't be shown");
            return;
        }
        if (!SetProp(_tray, Property, _window.Handle)) Log.Error("Windows didn't let HUMA receive programs' progress and badges");
    }

    /// <summary>Explorer's window back in its property (if HUMA's is still there).</summary>
    private void GiveBack()
    {
        if (_window is null || _tray == IntPtr.Zero || !IsWindow(_tray)) return;
        if (GetProp(_tray, Property) == _window.Handle && _explorer != IntPtr.Zero && IsWindow(_explorer))
            SetProp(_tray, Property, _explorer);
    }

    private static bool Ours(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid == Environment.ProcessId;
    }

    /// <summary>A window of <paramref name="cls"/> among <paramref name="parent"/>'s, up to <paramref name="depth"/> levels down.</summary>
    private static IntPtr FindChild(IntPtr parent, string cls, int depth)
    {
        var direct = FindWindowEx(parent, IntPtr.Zero, cls, null);
        if (direct != IntPtr.Zero || depth <= 1) return direct;
        for (var child = FindWindowEx(parent, IntPtr.Zero, null, null); child != IntPtr.Zero; child = FindWindowEx(parent, child, null, null))
            if (FindChild(child, cls, depth - 1) is var found && found != IntPtr.Zero) return found;
        return IntPtr.Zero;
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
        {
            // Explorer started again: a new taskbar, with its own property, once it's ready.
            // One look however many arrive (anyone can send it).
            if (_retake is null)
            {
                _retake = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _retake.Tick += (_, _) =>
                {
                    _retake.Stop();
                    // Still HUMA's: on Explorer's taskbar, or on HUMA's own while there's no Explorer.
                    var explorer = TrayService.ExplorerTray();
                    if (Receiving && IsWindow(_tray) && (Ours(_tray) ? explorer == IntPtr.Zero : explorer == _tray)) return;
                    _explorer = IntPtr.Zero;
                    Take();
                };
            }
            if (!_retake.IsEnabled) _retake.Start();
            return IntPtr.Zero;
        }
        if (msg < FirstMessage || msg > LastMessage) return IntPtr.Zero;
        handled = true;
        try
        {
            Read(msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            // Once a minute at most: any program can send these.
            if (Environment.TickCount64 - _lastError > 60_000)
            {
                _lastError = Environment.TickCount64;
                Log.Error("Reading a program's message to the taskbar failed", ex);
            }
        }
        // Explorer gets it as it was meant: sent (the program waits for the answer) or posted.
        if (_explorer == IntPtr.Zero || !IsWindow(_explorer)) return IntPtr.Zero;
        if (InSendMessage())
        {
            SendMessageTimeout(_explorer, (uint)msg, wParam, lParam, SMTO_ABORTIFHUNG, 1000, out var result);
            return result;
        }
        PostMessage(_explorer, msg, wParam, lParam);
        return IntPtr.Zero;
    }

    private void Read(int msg, IntPtr wParam, IntPtr lParam)
    {
        var window = wParam;
        // About a window that's there (as Explorer, which shows reports only on its buttons).
        if (msg is SetProgressState or SetProgressValue or SetOverlayIcon && !IsWindow(window)) return;
        switch (msg)
        {
            case SetProgressState:
                var state = (TaskbarProgressState)(int)lParam;
                if (!Enum.IsDefined(state)) return;
                if (state == TaskbarProgressState.None) _progress.Remove(window);
                else _progress[window] = new TaskbarProgress(state, _progress.GetValueOrDefault(window)?.Value ?? 0);
                break;
            case SetProgressValue:
                // How far, out of 65535. Setting a value shows Normal progress unless another state was set.
                var value = Math.Clamp((long)lParam / 65535.0, 0, 1);
                var was = _progress.GetValueOrDefault(window);
                _progress[window] = new TaskbarProgress(was is null || was.State == TaskbarProgressState.Indeterminate ? TaskbarProgressState.Normal : was.State, value);
                break;
            case SetOverlayIcon:
                // The program may free its icon once this returns: a copy is made now.
                if (lParam == IntPtr.Zero) _badges.Remove(window);
                else
                {
                    // Badges are drawn small: 64 pixels is plenty at any scale.
                    if (IconImages.FromHandle(lParam, 64) is not { } image) return;
                    _badges[window] = image;
                }
                break;
            default:
                return;
        }
        Forget();
        Changed?.Invoke(window);
    }

    /// <summary>Drops what closed windows left.</summary>
    private void Forget()
    {
        if (_progress.Count + _badges.Count < 32) return;
        foreach (var gone in _progress.Keys.Where(w => !IsWindow(w)).ToList()) _progress.Remove(gone);
        foreach (var gone in _badges.Keys.Where(w => !IsWindow(w)).ToList()) _badges.Remove(gone);
    }

    public void Dispose()
    {
        _retake?.Stop();
        GiveBack();
        if (_current == this) _current = null;
        if (_window is null) return;
        _window.RemoveHook(OnMessage);
        _window.Dispose();
        _window = null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr h, string name, IntPtr value);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr info);
}
