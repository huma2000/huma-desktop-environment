using System.Runtime.InteropServices;
using System.Windows.Threading;
using Jardines.Models;
using Jardines.Native;
using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Detects a double-click on empty desktop space (not on an icon) via a low-level mouse hook,
/// optionally requiring Ctrl/Shift/Alt. When a modifier is required and the gesture matches,
/// the second click is swallowed so other desktop tools (e.g. Directory Opus) don't also react.
/// Everything in the callback is cheap and in-process: icon hit-testing uses the positions the
/// garden manager already tracks.
/// </summary>
public sealed class DesktopDoubleClickHook : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<QuickHideTrigger> _trigger;
    private readonly Func<POINT, bool> _isIconAt;
    private readonly LowLevelMouseProc _proc; // keep the delegate alive while hooked
    private IntPtr _hook;
    private uint _lastTime;
    private POINT _lastPt;

    public DesktopDoubleClickHook(Dispatcher dispatcher, Func<QuickHideTrigger> trigger, Func<POINT, bool> isIconAt)
    {
        _dispatcher = dispatcher;
        _trigger = trigger;
        _isIconAt = isIconAt;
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
        if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONDOWN && HandleClick(Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam)))
            return new IntPtr(1); // swallow
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <returns>true if this click should be swallowed.</returns>
    private bool HandleClick(MSLLHOOKSTRUCT info)
    {
        var isDouble = _lastTime != 0
            && unchecked(info.time - _lastTime) <= GetDoubleClickTime()
            && Math.Abs(info.pt.X - _lastPt.X) <= GetSystemMetrics(SM_CXDOUBLECLK) / 2
            && Math.Abs(info.pt.Y - _lastPt.Y) <= GetSystemMetrics(SM_CYDOUBLECLK) / 2;

        if (!isDouble)
        {
            _lastTime = info.time;
            _lastPt = info.pt;
            return false;
        }
        _lastTime = 0;

        var trigger = _trigger();
        if (trigger == QuickHideTrigger.Off || !ModifierMatches(trigger)) return false;
        if (!DesktopShell.IsDesktopAt(info.pt) || _isIconAt(info.pt)) return false;

        _dispatcher.InvokeAsync(() => DesktopDoubleClicked?.Invoke());
        return trigger != QuickHideTrigger.DoubleClick;
    }

    private static bool ModifierMatches(QuickHideTrigger t) => t switch
    {
        QuickHideTrigger.DoubleClick => true,
        QuickHideTrigger.CtrlDoubleClick => IsKeyDown(VK_CONTROL),
        QuickHideTrigger.ShiftDoubleClick => IsKeyDown(VK_SHIFT),
        QuickHideTrigger.AltDoubleClick => IsKeyDown(VK_MENU),
        _ => false,
    };

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}
