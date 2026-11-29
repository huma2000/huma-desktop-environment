using Jardines.Native;
using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Tells the garden manager when Explorer's desktop icon list changes (icons added, removed,
/// moved, renamed, re-sorted), using the accessibility events the list raises. That lets
/// Jardines look at the icons when something happened instead of reading them all every
/// fraction of a second. The hook is out-of-context (nothing is loaded into Explorer) and
/// limited to Explorer's process; events arrive on the UI thread.
/// </summary>
public sealed class DesktopChangeMonitor : IDisposable
{
    private readonly WinEventProc _proc; // keep the delegate alive while hooked
    private readonly Action _changed;
    private IntPtr _hook;
    private IntPtr _listView;

    public DesktopChangeMonitor(Action changed)
    {
        _changed = changed;
        _proc = OnEvent;
    }

    /// <summary>Hooks the current desktop icon list (again, if Explorer restarted). Cheap when nothing changed.</summary>
    public void EnsureAttached()
    {
        var lv = DesktopShell.FindListView();
        if (lv == _listView && (_hook != IntPtr.Zero || lv == IntPtr.Zero)) return;

        Detach();
        _listView = lv;
        if (lv == IntPtr.Zero || GetWindowThreadProcessId(lv, out var pid) == 0) return;

        _hook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_NAMECHANGE, IntPtr.Zero, _proc, pid, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) Log.Error("Could not subscribe to desktop change events; falling back to polling.");
    }

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == _listView && hwnd != IntPtr.Zero) _changed();
    }

    private void Detach()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    public void Dispose()
    {
        Detach();
        _listView = IntPtr.Zero;
    }
}
