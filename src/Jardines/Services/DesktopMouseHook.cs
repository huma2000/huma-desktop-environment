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
/// Every mouse event on the system waits for this hook, so it runs on its own thread with a
/// bare message loop: a busy or blocked UI thread can't slow the mouse down (or get the hook
/// dropped by Windows for timing out). The hook reads only the immutable
/// <see cref="DesktopHitTest"/> the garden manager publishes and posts actions to the UI thread.
/// </summary>
public sealed class DesktopMouseHook : IDisposable
{
    private enum DrawState { None, Pending, Drawing, Cancelled }

    /// <summary>Posted to the hook thread: replay the held-back right-click.</summary>
    private const uint WM_REPLAY_RIGHT_CLICK = 0x8000 + 1; // WM_APP + 1

    private readonly Dispatcher _ui;
    private readonly GardenManager _manager;
    private readonly LowLevelMouseProc _proc; // keep the delegate alive while hooked
    private readonly DrawOverlayWindow _overlay = new(); // UI thread only
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    // Hook thread only.
    private uint _lastTime;
    private POINT _lastPt;
    private DrawState _draw;
    private POINT _drawStart;
    private POINT _drawNow;

    // Shared between the hook thread and the UI thread.
    private readonly object _overlayLock = new();
    private RECT? _overlayRect;
    private bool _overlayScheduled;

    public DesktopMouseHook(Dispatcher ui, GardenManager manager)
    {
        _ui = ui;
        _manager = manager;
        _proc = HookProc;
    }

    public void Install()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Error($"Installing mouse hook failed: {Marshal.GetLastWin32Error()}");
            ready.Set();

            // Low-level hooks are called through the installing thread's message loop.
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REPLAY_RIGHT_CLICK)
                {
                    ReplayRightClick();
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        })
        {
            IsBackground = true,
            Name = "Jardines mouse hook",
        };
        _thread.Start();
        ready.Wait();
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                // Injected input includes our own replayed right-click; let it all through untouched.
                if ((info.flags & LLMHF_INJECTED) == 0 && Handle((int)wParam, info))
                    return new IntPtr(1); // swallow
            }
            catch (Exception ex)
            {
                Log.Error("Mouse hook error", ex); // never let an exception escape into the input system
            }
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
                if (DesktopShell.IsDesktopAt(info.pt)) _ui.InvokeAsync(_manager.OnDesktopMouseUp);
                return false;
            case WM_RBUTTONDOWN:
                return HandleRightDown(info.pt);
            case WM_MOUSEMOVE:
                if (_draw is DrawState.Pending or DrawState.Drawing) HandleDrawMove(info.pt);
                return false;
            case WM_RBUTTONUP:
                return HandleRightUp(info.pt);
            case WM_MOUSEWHEEL:
                return HandleWheel(info);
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
        if (!DesktopShell.IsDesktopAt(info.pt) || _manager.HitTest.IsIconAt(info.pt)) return false;

        _ui.InvokeAsync(_manager.ToggleQuickHide);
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

    // ------------------------------------------------------------ scrolling gardens

    /// <summary>
    /// The body of a standard garden is click-through, so the wheel would go to the desktop (which
    /// ignores it). Over a scrolling garden's body, it scrolls the garden instead.
    /// </summary>
    private bool HandleWheel(MSLLHOOKSTRUCT info)
    {
        if (_manager.HitTest.ScrollableAt(info.pt) is not { } garden || !DesktopShell.IsDesktopAt(info.pt)) return false;
        var delta = (short)(info.mouseData >> 16); // positive: wheel turned away from the user (scroll up)
        if (delta == 0) return false;
        _ui.InvokeAsync(() => _manager.ScrollWheel(garden, delta));
        return true;
    }

    // ------------------------------------------------------------ draw to create

    private bool HandleRightDown(POINT pt)
    {
        _draw = DrawState.None;
        if (!_manager.Config.DrawToCreate || !DesktopShell.IsDesktopAt(pt) || !_manager.HitTest.CanDrawAt(pt)) return false;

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
            HideOverlay();
            return;
        }

        if (_draw == DrawState.Pending)
        {
            var dx = Math.Abs(pt.X - _drawStart.X);
            var dy = Math.Abs(pt.Y - _drawStart.Y);
            if (dx < 2 * GetSystemMetrics(SM_CXDRAG) && dy < 2 * GetSystemMetrics(SM_CYDRAG)) return;
            _draw = DrawState.Drawing;
        }

        lock (_overlayLock)
        {
            _overlayRect = DrawnRect;
            if (_overlayScheduled) return; // coalesce: the overlay catches up with the latest rectangle
            _overlayScheduled = true;
        }
        _ui.InvokeAsync(() =>
        {
            RECT? r;
            lock (_overlayLock)
            {
                r = _overlayRect;
                _overlayScheduled = false;
            }
            if (r is { } rect) _overlay.Show(rect, _manager.Display.FromRect(rect).Scale);
        }, DispatcherPriority.Render);
    }

    private bool HandleRightUp(POINT pt)
    {
        var state = _draw;
        _draw = DrawState.None;
        switch (state)
        {
            case DrawState.Pending:
                // It was just a right-click: give it to the desktop after all, once this hook call returns.
                PostThreadMessage(_threadId, WM_REPLAY_RIGHT_CLICK, IntPtr.Zero, IntPtr.Zero);
                return true;
            case DrawState.Drawing when IsKeyDown(VK_ESCAPE):
                HideOverlay();
                return true;
            case DrawState.Drawing:
                _drawNow = pt;
                var r = DrawnRect;
                HideOverlay();
                _ui.InvokeAsync(() => _manager.CreateGardenFromDrawing(r));
                return true;
            case DrawState.Cancelled:
                return true;
            default:
                return false;
        }
    }

    private void HideOverlay()
    {
        lock (_overlayLock) _overlayRect = null; // a queued update then does nothing
        _ui.InvokeAsync(_overlay.Hide);
    }

    private RECT DrawnRect => new()
    {
        Left = Math.Min(_drawStart.X, _drawNow.X),
        Top = Math.Min(_drawStart.Y, _drawNow.Y),
        Right = Math.Max(_drawStart.X, _drawNow.X) + 1,
        Bottom = Math.Max(_drawStart.Y, _drawNow.Y) + 1,
    };

    /// <summary>Sends the held-back right-click; it comes back through the hook flagged as injected.</summary>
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
        if (_thread is not null)
        {
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(TimeSpan.FromSeconds(2));
            _thread = null;
        }
        _overlay.Destroy();
    }
}
