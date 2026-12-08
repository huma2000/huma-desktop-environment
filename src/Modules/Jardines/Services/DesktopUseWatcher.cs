using System.Windows.Threading;
using Jardines.Native;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Tells when the desktop comes into use and goes out of use. It's in use while it has the focus
/// (from a click on it, or Win+D, until another window is clicked) or while one of Jardines' own
/// windows has it (a garden, a menu, the settings). Driven by Windows' "foreground changed" event,
/// so it costs nothing while nothing changes.
/// </summary>
internal sealed class DesktopUseWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private readonly WinEventProc _proc; // kept alive while hooked
    private readonly DispatcherTimer _settle;
    private readonly Action<bool> _changed;
    private IntPtr _hook;
    private bool? _inUse;

    /// <param name="changed">Called on the UI thread with the new state, a moment after it changes (Alt+Tab passes through many windows).</param>
    public DesktopUseWatcher(Action<bool> changed)
    {
        _changed = changed;
        _proc = (_, _, _, _, _, _, _) => Settle();
        _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Check();
        };
    }

    public bool IsWatching => _hook != IntPtr.Zero;

    /// <summary>Starts or stops watching. Starting reports the current state at once.</summary>
    public void Watch(bool on)
    {
        if (on == IsWatching) return;
        if (!on)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
            _settle.Stop();
            _inUse = null;
            return;
        }
        // Out of context: the callback comes through this (UI) thread's message loop.
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (_hook == IntPtr.Zero) Log.Error("Could not watch which window has the focus.");
        Check();
    }

    /// <summary>Reports the state again, even if it hasn't changed (e.g. after peeking ended).</summary>
    public void Recheck()
    {
        if (!IsWatching) return;
        _inUse = null;
        Check();
    }

    public static bool IsInUse(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return false;
        if (DesktopShell.IsDesktopWindow(foreground)) return true;
        GetWindowThreadProcessId(foreground, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    private void Settle()
    {
        _settle.Stop();
        _settle.Start();
    }

    private void Check()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return; // between windows (Alt+Tab, a window closing): wait for the next one
        var inUse = IsInUse(foreground);
        if (inUse == _inUse) return;
        _inUse = inUse;
        _changed(inUse);
    }

    public void Dispose() => Watch(false);
}
