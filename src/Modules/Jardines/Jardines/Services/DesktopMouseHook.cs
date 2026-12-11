using System.Runtime.InteropServices;
using System.Windows.Threading;
using Jardines.Models;
using Jardines.Native;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// One low-level mouse hook for the gestures on empty desktop space. Which button, click or
/// double-click, and which keys must be held all come from <see cref="ShortcutSettings"/>:
/// <list type="bullet">
/// <item>Quick-hide: a click or double-click shows/hides all gardens and icons. When the gesture
/// isn't a plain left double-click, its clicks are swallowed so other desktop tools (e.g.
/// Directory Opus) don't also react.</item>
/// <item>Draw a garden: dragging with the chosen button draws one. The button-down is held back
/// until it's clear whether this is a drag; a plain click is replayed, so the desktop's own
/// click (e.g. its context menu) still works as usual. The cancel key stops a drawing.</item>
/// <item>Wheel: over a scrolling garden it scrolls it; over empty desktop it switches pages.</item>
/// <item>Mouse-up on the desktop: tells the garden manager to look at the icons now (an icon
/// was probably just dropped), so it doesn't need to poll often.</item>
/// </list>
/// Every mouse event on the system waits for this hook, so it runs on its own thread with a
/// bare message loop: a busy or blocked UI thread can't slow the mouse down (or get the hook
/// dropped by Windows for timing out). The hook reads only the immutable
/// <see cref="DesktopHitTest"/> the garden manager publishes (and the settings, which it only
/// reads) and posts actions to the UI thread.
/// </summary>
public sealed class DesktopMouseHook : IDisposable
{
    private enum DrawState { None, Pending, Drawing, Cancelled }

    /// <summary>Posted to the hook thread: replay the held-back click (wParam: the button).</summary>
    private const uint WM_REPLAY_CLICK = 0x8000 + 1; // WM_APP + 1
    private const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    private const int ButtonCount = 5;

    private readonly Dispatcher _ui;
    private readonly GardenManager _manager;
    private readonly LowLevelMouseProc _proc; // keep the delegate alive while hooked
    private readonly DrawOverlayWindow _overlay = new(); // UI thread only
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    // Hook thread only.
    private readonly uint[] _lastDownTime = new uint[ButtonCount];
    private readonly POINT[] _lastDownPt = new POINT[ButtonCount];
    /// <summary>The last left press on a desktop icon (for counting the icons opened by double-click).</summary>
    private uint _iconDownTime;
    private POINT _iconDownPt;
    /// <summary>Buttons whose down was swallowed, so their up is swallowed too.</summary>
    private readonly bool[] _swallowUp = new bool[ButtonCount];
    private DrawState _draw;
    private MouseButtonChoice _drawButton;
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

    private ShortcutSettings Shortcuts => _manager.Config.Shortcuts;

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
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REPLAY_CLICK)
                {
                    ReplayClick((MouseButtonChoice)msg.wParam.ToInt32());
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
                // Injected input includes our own replayed clicks; let it all through untouched. A button
                // released over the desktop is still noted (remote desktop and automation tools inject
                // clicks too): it may have dropped icons, and it makes the desktop's selection current.
                if ((info.flags & LLMHF_INJECTED) != 0)
                {
                    if ((int)wParam is WM_LBUTTONUP or WM_RBUTTONUP && DesktopShell.IsDesktopAt(info.pt))
                        _ui.InvokeAsync(_manager.OnDesktopMouseUp);
                }
                else if (Handle((int)wParam, info))
                {
                    return new IntPtr(1); // swallow
                }
            }
            catch (Exception ex)
            {
                Log.Error("Mouse hook error", ex); // never let an exception escape into the input system
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Which button a button message is about, and whether it's a press.</summary>
    private static (MouseButtonChoice Button, bool Down)? ButtonOf(int msg, MSLLHOOKSTRUCT info)
    {
        var x = (info.mouseData >> 16) == 2 ? MouseButtonChoice.X2 : MouseButtonChoice.X1;
        return msg switch
        {
            WM_LBUTTONDOWN => (MouseButtonChoice.Left, true),
            WM_LBUTTONUP => (MouseButtonChoice.Left, false),
            WM_RBUTTONDOWN => (MouseButtonChoice.Right, true),
            WM_RBUTTONUP => (MouseButtonChoice.Right, false),
            WM_MBUTTONDOWN => (MouseButtonChoice.Middle, true),
            WM_MBUTTONUP => (MouseButtonChoice.Middle, false),
            WM_XBUTTONDOWN => (x, true),
            WM_XBUTTONUP => (x, false),
            _ => null,
        };
    }

    /// <returns>true if this mouse message should be swallowed.</returns>
    private bool Handle(int msg, MSLLHOOKSTRUCT info)
    {
        switch (msg)
        {
            case WM_MOUSEMOVE:
                if (_draw != DrawState.None && !ButtonStillDown(_drawButton)) AbandonDrawing();
                if (_draw is DrawState.Pending or DrawState.Drawing) HandleDrawMove(info.pt);
                if (_box != BoxState.None) MoveBox(info.pt);
                return false;
            case WM_MOUSEWHEEL:
                return HandleWheel(info, horizontal: false);
            case WM_MOUSEHWHEEL:
                return HandleWheel(info, horizontal: true);
        }

        if (ButtonOf(msg, info) is not { } press) return false;
        var (button, down) = press;
        var b = (int)button;

        if (down)
        {
            // While gardens peek above all windows, a click anywhere else can put them back.
            if (_manager.HitTest.Peeking && Shortcuts.ClickOutsideEndsPeek && !_manager.HitTest.IsInGarden(info.pt))
                _ui.InvokeAsync(() => _manager.SetPeek(false));

            _swallowUp[b] = false;
            if (button == MouseButtonChoice.Left) TrackIconDoubleClick(info);
            var swallow = HandleDrawDown(button, info.pt) || HandleQuickHide(button, info);
            _swallowUp[b] = swallow;
            if (!swallow && button == MouseButtonChoice.Left) StartBox(info.pt);
            return swallow;
        }
        if (button == MouseButtonChoice.Left && _box != BoxState.None) EndBox(info.pt);

        // Releasing a button over the desktop may have dropped icons (left drag, or right drag + "Move here").
        if (button is MouseButtonChoice.Left or MouseButtonChoice.Right && DesktopShell.IsDesktopAt(info.pt))
            _ui.InvokeAsync(_manager.OnDesktopMouseUp);
        if (_draw != DrawState.None && button == _drawButton) return HandleDrawUp(info.pt);
        var swallowUp = _swallowUp[b];
        _swallowUp[b] = false;
        return swallowUp;
    }

    // ---------------------------------------------------------------- box selection (HDE's own desktop)

    private enum BoxState { None, Pending, Active }

    // Hook thread only.
    private BoxState _box;
    private POINT _boxStart;
    private bool _boxAdd;

    // Shared with the UI thread: the latest box, posted once at a time.
    private readonly object _boxLock = new();
    private (POINT From, POINT To, bool Add, bool Done)? _boxNext;
    private bool _boxScheduled;

    /// <summary>A left press on empty desktop while HDE draws it may start a selection rectangle. The press goes on to the desktop.</summary>
    private void StartBox(POINT pt)
    {
        _box = BoxState.None;
        if (_manager.LooseDesktopNow is null || !IsEmptyDesktop(pt)) return;
        _box = BoxState.Pending;
        _boxStart = pt;
        _boxAdd = Gestures.Held() == Gestures.Mods.Ctrl;
    }

    private void MoveBox(POINT pt)
    {
        if (!ButtonStillDown(MouseButtonChoice.Left))
        {
            EndBox(pt);
            return;
        }
        if (_box == BoxState.Pending &&
            (Math.Abs(pt.X - _boxStart.X) >= GetSystemMetrics(SM_CXDRAG) || Math.Abs(pt.Y - _boxStart.Y) >= GetSystemMetrics(SM_CYDRAG)))
            _box = BoxState.Active;
        if (_box == BoxState.Active) PostBox(pt, done: false);
    }

    private void EndBox(POINT pt)
    {
        if (_box == BoxState.Active) PostBox(pt, done: true);
        _box = BoxState.None;
    }

    private void PostBox(POINT to, bool done)
    {
        lock (_boxLock)
        {
            _boxNext = (_boxStart, to, _boxAdd, done);
            if (_boxScheduled) return;
            _boxScheduled = true;
        }
        _ui.InvokeAsync(() =>
        {
            (POINT From, POINT To, bool Add, bool Done)? next;
            lock (_boxLock)
            {
                next = _boxNext;
                _boxNext = null;
                _boxScheduled = false;
            }
            if (next is { } b) _manager.BoxSelect(b.From, b.To, b.Add, b.Done);
        }, DispatcherPriority.Input);
    }

    /// <summary>Empty desktop space: the desktop itself, no icon and no garden under the point.</summary>
    private bool IsEmptyDesktop(POINT pt) =>
        DesktopShell.IsDesktopAt(pt) && !_manager.HitTest.IsIconAt(pt) && !_manager.HitTest.IsInGarden(pt);

    /// <summary>
    /// A double-click on a real desktop icon opens it (Explorer does that); Jardines only counts it,
    /// for "sort by times opened".
    /// </summary>
    private void TrackIconDoubleClick(MSLLHOOKSTRUCT info)
    {
        if (!_manager.HitTest.IsIconAt(info.pt) || !DesktopShell.IsDesktopAt(info.pt))
        {
            _iconDownTime = 0;
            return;
        }
        var isDouble = _iconDownTime != 0
            && unchecked(info.time - _iconDownTime) <= GetDoubleClickTime()
            && Math.Abs(info.pt.X - _iconDownPt.X) <= GetSystemMetrics(SM_CXDOUBLECLK) / 2
            && Math.Abs(info.pt.Y - _iconDownPt.Y) <= GetSystemMetrics(SM_CYDOUBLECLK) / 2;
        if (!isDouble)
        {
            _iconDownTime = info.time;
            _iconDownPt = info.pt;
            return;
        }
        _iconDownTime = 0;
        var pt = info.pt;
        _ui.InvokeAsync(() => _manager.OnDesktopIconDoubleClick(pt));
    }

    // ------------------------------------------------------------ quick-hide

    private bool HandleQuickHide(MouseButtonChoice button, MSLLHOOKSTRUCT info)
    {
        var g = Shortcuts.QuickHide;
        var b = (int)button;

        bool isDouble;
        if (g.Click == ClickKind.DoubleClick)
        {
            isDouble = _lastDownTime[b] != 0
                && unchecked(info.time - _lastDownTime[b]) <= GetDoubleClickTime()
                && Math.Abs(info.pt.X - _lastDownPt[b].X) <= GetSystemMetrics(SM_CXDOUBLECLK) / 2
                && Math.Abs(info.pt.Y - _lastDownPt[b].Y) <= GetSystemMetrics(SM_CYDOUBLECLK) / 2;
            if (!isDouble)
            {
                _lastDownTime[b] = info.time;
                _lastDownPt[b] = info.pt;
                return false;
            }
            _lastDownTime[b] = 0;
        }

        if (!g.Enabled || button != g.Button || !Gestures.HeldExactly(g.Modifiers)) return false;
        // The desktop under a quick-hidden desktop has no icons to hit; otherwise only empty space counts.
        if (!DesktopShell.IsDesktopAt(info.pt) || _manager.HitTest.IsIconAt(info.pt)) return false;

        _ui.InvokeAsync(_manager.ToggleQuickHide);
        // A plain left double-click is also Explorer's; anything else is ours alone.
        return !(button == MouseButtonChoice.Left && g.Click == ClickKind.DoubleClick && Gestures.ParseModifiers(g.Modifiers) == Gestures.Mods.None);
    }

    // ------------------------------------------------------------ draw a garden

    private bool HandleDrawDown(MouseButtonChoice button, POINT pt)
    {
        var g = Shortcuts.DrawGarden;
        if (_draw != DrawState.None) return false;
        if (!g.Enabled || button != g.Button || !Gestures.HeldExactly(g.Modifiers) || !_manager.HitTest.CanDrawAt(pt) || !IsEmptyDesktop(pt))
            return false;

        // Hold the click back: if the mouse moves it's a drawing, otherwise it gets replayed.
        _draw = DrawState.Pending;
        _drawButton = button;
        _drawStart = _drawNow = pt;
        return true;
    }

    private bool CancelKeyDown()
    {
        var vk = Gestures.VirtualKey(Shortcuts.DrawCancel);
        return vk != 0 && IsKeyDown((int)vk);
    }

    private void HandleDrawMove(POINT pt)
    {
        _drawNow = pt;
        if (CancelKeyDown())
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

    private bool HandleDrawUp(POINT pt)
    {
        var state = _draw;
        _draw = DrawState.None;
        switch (state)
        {
            case DrawState.Pending:
                // It was just a click: give it to the desktop after all, once this hook call returns.
                PostThreadMessage(_threadId, WM_REPLAY_CLICK, (IntPtr)(int)_drawButton, IntPtr.Zero);
                return true;
            case DrawState.Drawing when CancelKeyDown():
                HideOverlay();
                return true;
            case DrawState.Drawing:
                _drawNow = pt;
                var r = DrawnRect;
                HideOverlay();
                _ui.InvokeAsync(() => _manager.CreateGardenFromDrawing(r));
                return true;
            default: // cancelled
                return true;
        }
    }

    /// <summary>
    /// The drawing button's release was never seen (another hook swallowed it, the screen locked,
    /// a UAC prompt switched desktops): stop drawing, so later clicks aren't held back.
    /// </summary>
    private void AbandonDrawing()
    {
        var wasDrawing = _draw == DrawState.Drawing;
        _draw = DrawState.None;
        _swallowUp[(int)_drawButton] = false;
        if (wasDrawing) HideOverlay();
    }

    /// <summary>Is this (logical) button physically held right now? Handles swapped left/right buttons.</summary>
    private static bool ButtonStillDown(MouseButtonChoice button)
    {
        var swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
        var vk = button switch
        {
            MouseButtonChoice.Left => swapped ? VK_RBUTTON : VK_LBUTTON,
            MouseButtonChoice.Right => swapped ? VK_LBUTTON : VK_RBUTTON,
            MouseButtonChoice.Middle => 0x04,
            MouseButtonChoice.X1 => 0x05,
            _ => 0x06,
        };
        return IsKeyDown(vk);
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

    /// <summary>Sends the held-back click; it comes back through the hook flagged as injected.</summary>
    private static void ReplayClick(MouseButtonChoice button)
    {
        var (down, up, data) = button switch
        {
            MouseButtonChoice.Left => (0x0002u, 0x0004u, 0u),
            MouseButtonChoice.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP, 0u),
            MouseButtonChoice.Middle => (0x0020u, 0x0040u, 0u),
            MouseButtonChoice.X1 => (0x0080u, 0x0100u, 1u),
            _ => (0x0080u, 0x0100u, 2u),
        };
        var inputs = new[]
        {
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = down, mouseData = data } },
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = up, mouseData = data } },
        };
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Log.Error($"Replaying the desktop click failed: {Marshal.GetLastWin32Error()}");
    }

    // ------------------------------------------------------------ wheel

    /// <summary>
    /// The desktop ignores the mouse wheel, so Jardines gives it two jobs there. Over a scrolling
    /// garden's (click-through) body it scrolls the garden; over empty desktop space it switches
    /// desktop pages (a sideways touchpad swipe arrives as a horizontal wheel), if the keys the
    /// settings ask for are held.
    /// </summary>
    private bool HandleWheel(MSLLHOOKSTRUCT info, bool horizontal)
    {
        var delta = (short)(info.mouseData >> 16); // vertical: positive = away from the user; horizontal: positive = right
        if (delta == 0 || !DesktopShell.IsDesktopAt(info.pt)) return false;
        var hit = _manager.HitTest;

        // Ctrl + wheel is Explorer's: it changes the desktop icon size (over a garden's icons too).
        if (!horizontal && !Gestures.HeldExactly("Ctrl") && hit.ScrollableAt(info.pt) is { } garden)
        {
            _ui.InvokeAsync(() => _manager.ScrollWheel(garden, delta));
            return true;
        }

        var config = _manager.Config;
        if (config.WheelSwitchesPages && config.Pages.Count > 1 && Gestures.HeldExactly(Shortcuts.PageWheelModifiers) &&
            !hit.IsInGarden(info.pt) && !hit.IsIconAt(info.pt))
        {
            _ui.InvokeAsync(() => _manager.PageWheel(delta, horizontal));
            return true;
        }
        return false;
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
