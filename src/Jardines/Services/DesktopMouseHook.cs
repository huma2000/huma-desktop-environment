using System.Runtime.InteropServices;
using System.Windows.Threading;
using Jardines.Models;
using Jardines.Native;
using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// One low-level mouse hook for the desktop gestures:
/// <list type="bullet">
/// <item>Quick-hide: double-click on empty desktop space (not on an icon), optionally with
/// Ctrl/Shift/Alt. When a modifier is required, the second click is swallowed so other desktop
/// tools (e.g. Directory Opus) don't also react.</item>
/// <item>Draw to create: right-drag on empty desktop space draws a new garden. The right
/// button-down is held back until it's clear whether this is a drag; a plain right-click is
/// replayed, so the desktop context menu still works as usual.</item>
/// <item>Mouse-up on the desktop: tells the garden manager to look at the icons now (an icon
/// was probably just dropped), so it doesn't need to poll often.</item>
/// </list>
/// The hook runs on the UI thread and must return quickly: it only does cheap checks against
/// state the garden manager already tracks and posts everything else to the dispatcher.
/// </summary>
public sealed class DesktopMouseHook : IDisposable
{
    private enum DrawState { None, Pending, Drawing, Cancelled }

    private readonly Dispatcher _dispatcher;
    private readonly GardenManager _manager;
    private readonly LowLevelMouseProc _proc; // keep the delegate alive while hooked
    private readonly DrawOverlayWindow _overlay = new();
    private IntPtr _hook;

    private uint _lastTime;
    private POINT _lastPt;

    private DrawState _draw;
    private POINT _drawStart;
    private POINT _drawNow;
    private bool _overlayScheduled;

    public DesktopMouseHook(Dispatcher dispatcher, GardenManager manager)
    {
        _dispatcher = dispatcher;
        _manager = manager;
        _proc = HookProc;
    }

    public void Install()
    {
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Error($"Installing mouse hook failed: {Marshal.GetLastWin32Error()}");
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            // Injected input includes our own replayed right-click; let it all through untouched.
            if ((info.flags & LLMHF_INJECTED) == 0 && Handle((int)wParam, info))
                return new IntPtr(1); // swallow
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <returns>true if this mouse message should be swallowed.</returns>
    private bool Handle(int msg, MSLLHOOKSTRUCT info)
    {
        switch (msg)
        {
            case WM_LBUTTONDOWN:
                return HandleLeftDown(info);
            case WM_LBUTTONUP:
                if (DesktopShell.IsDesktopAt(info.pt)) _dispatcher.InvokeAsync(_manager.OnDesktopMouseUp);
                return false;
            case WM_RBUTTONDOWN:
                return HandleRightDown(info.pt);
            case WM_MOUSEMOVE:
                if (_draw is DrawState.Pending or DrawState.Drawing) HandleDrawMove(info.pt);
                return false;
            case WM_RBUTTONUP:
                return HandleRightUp(info.pt);
            default:
                return false;
        }
    }

    // ------------------------------------------------------------ quick-hide

    private bool HandleLeftDown(MSLLHOOKSTRUCT info)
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

        var trigger = _manager.Config.QuickHideTrigger;
        if (trigger == QuickHideTrigger.Off || !ModifierMatches(trigger)) return false;
        if (!DesktopShell.IsDesktopAt(info.pt) || _manager.IsIconAt(info.pt)) return false;

        _dispatcher.InvokeAsync(_manager.ToggleQuickHide);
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

    // ------------------------------------------------------------ draw to create

    private bool HandleRightDown(POINT pt)
    {
        _draw = DrawState.None;
        if (!_manager.Config.DrawToCreate || !DesktopShell.IsDesktopAt(pt) || !_manager.CanDrawAt(pt)) return false;

        // Hold the click back: if the mouse moves it's a drawing, otherwise it gets replayed.
        _draw = DrawState.Pending;
        _drawStart = _drawNow = pt;
        return true;
    }

    private void HandleDrawMove(POINT pt)
    {
        _drawNow = pt;
        if (IsKeyDown(VK_ESCAPE))
        {
            _draw = DrawState.Cancelled;
            _dispatcher.InvokeAsync(_overlay.Hide);
            return;
        }

        if (_draw == DrawState.Pending)
        {
            var dx = Math.Abs(pt.X - _drawStart.X);
            var dy = Math.Abs(pt.Y - _drawStart.Y);
            if (dx < 2 * GetSystemMetrics(SM_CXDRAG) && dy < 2 * GetSystemMetrics(SM_CYDRAG)) return;
            _draw = DrawState.Drawing;
        }

        if (_overlayScheduled) return; // coalesce: the overlay catches up with the latest point
        _overlayScheduled = true;
        _dispatcher.InvokeAsync(() =>
        {
            _overlayScheduled = false;
            if (_draw != DrawState.Drawing) return;
            var r = DrawnRect;
            _overlay.Show(r, _manager.Display.FromRect(r).Scale);
        }, DispatcherPriority.Render);
    }

    private bool HandleRightUp(POINT pt)
    {
        var state = _draw;
        _draw = DrawState.None;
        switch (state)
        {
            case DrawState.Pending:
                // It was just a right-click: give it to the desktop after all.
                _dispatcher.InvokeAsync(ReplayRightClick);
                return true;
            case DrawState.Drawing when IsKeyDown(VK_ESCAPE):
                _dispatcher.InvokeAsync(_overlay.Hide);
                return true;
            case DrawState.Drawing:
                _drawNow = pt;
                var r = DrawnRect;
                _dispatcher.InvokeAsync(() =>
                {
                    _overlay.Hide();
                    _manager.CreateGardenFromDrawing(r);
                });
                return true;
            case DrawState.Cancelled:
                return true;
            default:
                return false;
        }
    }

    private RECT DrawnRect => new()
    {
        Left = Math.Min(_drawStart.X, _drawNow.X),
        Top = Math.Min(_drawStart.Y, _drawNow.Y),
        Right = Math.Max(_drawStart.X, _drawNow.X) + 1,
        Bottom = Math.Max(_drawStart.Y, _drawNow.Y) + 1,
    };

    private static void ReplayRightClick()
    {
        var inputs = new[]
        {
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTDOWN } },
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_RIGHTUP } },
        };
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Log.Error($"Replaying the desktop right-click failed: {Marshal.GetLastWin32Error()}");
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _overlay.Destroy();
    }
}
