using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;
using Jardines.Native;
using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Detects a double-click on empty desktop space (not on an icon) via a low-level mouse hook.
/// The hook callback does only cheap work; the "is this an icon?" UI Automation check runs
/// on a worker thread so system-wide mouse input is never stalled.
/// </summary>
public sealed class DesktopDoubleClickHook : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly LowLevelMouseProc _proc; // keep the delegate alive while hooked
    private IntPtr _hook;
    private uint _lastTime;
    private POINT _lastPt;

    public DesktopDoubleClickHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = HookProc;
    }

    public event Action? DesktopDoubleClicked;

    public void Install()
    {
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Error($"Installing mouse hook failed: {Marshal.GetLastWin32Error()}");
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONDOWN)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            var isDouble = _lastTime != 0
                && unchecked(info.time - _lastTime) <= GetDoubleClickTime()
                && Math.Abs(info.pt.X - _lastPt.X) <= GetSystemMetrics(SM_CXDOUBLECLK) / 2
                && Math.Abs(info.pt.Y - _lastPt.Y) <= GetSystemMetrics(SM_CYDOUBLECLK) / 2;

            if (isDouble)
            {
                _lastTime = 0;
                if (DesktopShell.IsDesktopAt(info.pt))
                {
                    var pt = info.pt;
                    Task.Run(() => Verify(pt));
                }
            }
            else
            {
                _lastTime = info.time;
                _lastPt = info.pt;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void Verify(POINT pt)
    {
        try
        {
            var hwnd = WindowFromPoint(pt);
            if (ClassOf(hwnd) == "SysListView32" && IsWindowVisible(hwnd) && IsOverIcon(pt)) return;
            _dispatcher.InvokeAsync(() => DesktopDoubleClicked?.Invoke());
        }
        catch (Exception ex)
        {
            Log.Error("Quick-hide check failed", ex);
        }
    }

    private static bool IsOverIcon(POINT pt)
    {
        var walker = TreeWalker.ControlViewWalker;
        var el = AutomationElement.FromPoint(new System.Windows.Point(pt.X, pt.Y));
        for (var depth = 0; el is not null && depth < 4; depth++, el = walker.GetParent(el))
        {
            var type = el.Current.ControlType;
            if (type == ControlType.ListItem || type == ControlType.Edit) return true;
            if (type == ControlType.List) return false;
        }
        return false;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}
