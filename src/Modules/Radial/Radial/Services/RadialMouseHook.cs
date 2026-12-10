using System.Runtime.InteropServices;
using System.Windows.Threading;
using Radial.Models;
using static Huma.Core.Native.NativeMethods;

namespace Radial.Services;

/// <summary>
/// The low-level mouse hook for the radial menu, everywhere on the screen. Holding the chosen
/// button opens the menu: its press is held back, and if it's let go soon and without moving it was
/// a plain click, replayed so the program under the pointer gets it as always. While the menu is
/// open every click is the menu's (and kept from the programs under it).
/// Every mouse event waits for this hook, so it runs on its own thread with a bare message loop and
/// only posts to the UI thread: a busy UI thread never slows the mouse down.
/// </summary>
internal sealed class RadialMouseHook : IDisposable
{
    private const uint WM_REPLAY_CLICK = 0x8000 + 2; // WM_APP + 2
    private const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;

    /// <summary>What the hook tells the menu (on the UI thread).</summary>
    public interface IListener
    {
        /// <summary>The button went down (held back): the menu may open where it was pressed.</summary>
        void Pressed(POINT pt);

        /// <summary>The pointer moved while the button is held or the menu is open.</summary>
        void Moved(POINT pt);

        /// <summary>The button was let go after holding it or moving (not a plain click).</summary>
        void Released(POINT pt);

        /// <summary>A plain click after all: it was given back to the program under the pointer.</summary>
        void Cancelled();

        /// <summary>A button went down while the menu is open (<paramref name="left"/>: the left one, as the menu's click).</summary>
        void Clicked(POINT pt, bool left);
    }

    private readonly Dispatcher _ui;
    private readonly IListener _listener;
    private readonly LowLevelMouseProc _proc;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    // Set from the UI thread, read by the hook thread.
    private volatile RadialButton _button;
    private volatile int _holdMs;
    private volatile bool _open;

    // Hook thread only.
    private bool _pending;
    private POINT _start;
    private uint _downTime;
    private bool _moved;
    private readonly bool[] _swallowUp = new bool[5];
    private bool _moveQueued;
    private POINT _lastMove;
    private readonly object _moveLock = new();

    public RadialMouseHook(Dispatcher ui, IListener listener)
    {
        _ui = ui;
        _listener = listener;
        _proc = HookProc;
    }

    /// <summary>The button that opens the menu and how long it's held.</summary>
    public void Configure(RadialButton button, int holdMs)
    {
        _button = button;
        _holdMs = holdMs;
    }

    /// <summary>The menu is on screen: clicks are its own.</summary>
    public bool Open
    {
        get => _open;
        set => _open = value;
    }

    public void Install()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Error($"Installing the radial menu's mouse hook failed: {Marshal.GetLastWin32Error()}");
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REPLAY_CLICK)
                {
                    Replay((RadialButton)msg.wParam.ToInt32());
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
            Name = "HUMA radial menu mouse hook",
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
                // Injected input (the replayed click, automation tools) goes through untouched.
                if ((info.flags & LLMHF_INJECTED) == 0 && Handle((int)wParam, info)) return new IntPtr(1);
            }
            catch (Exception ex)
            {
                Log.Error("Radial menu mouse hook error", ex); // never into the input system
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static (RadialButton Button, bool Down)? ButtonOf(int msg, MSLLHOOKSTRUCT info)
    {
        var x = (info.mouseData >> 16) == 2 ? RadialButton.X2 : RadialButton.X1;
        return msg switch
        {
            WM_LBUTTONDOWN => (RadialButton.None, true), // the left button: None stands for it here
            WM_LBUTTONUP => (RadialButton.None, false),
            WM_RBUTTONDOWN => (RadialButton.Right, true),
            WM_RBUTTONUP => (RadialButton.Right, false),
            WM_MBUTTONDOWN => (RadialButton.Middle, true),
            WM_MBUTTONUP => (RadialButton.Middle, false),
            WM_XBUTTONDOWN => (x, true),
            WM_XBUTTONUP => (x, false),
            _ => null,
        };
    }

    /// <returns>true: swallowed.</returns>
    private bool Handle(int msg, MSLLHOOKSTRUCT info)
    {
        if (msg == WM_MOUSEMOVE)
        {
            if (_pending && !Held(_button))
            {
                // Its release was never seen (another hook took it, the screen locked): let go.
                _pending = false;
                Post(() => _listener.Released(info.pt));
                return false;
            }
            if (_pending && !_moved && Far(info.pt)) _moved = true;
            if (_pending || _open) QueueMove(info.pt);
            return false;
        }
        if (ButtonOf(msg, info) is not { } press) return false;
        var (button, down) = press;
        var b = (int)button;
        var trigger = button != RadialButton.None && button == _button;

        if (down)
        {
            _swallowUp[b] = false;
            if (_pending) return _swallowUp[b] = true; // another button while holding: ignored
            if (_open)
            {
                Post(() => _listener.Clicked(info.pt, button == RadialButton.None));
                return _swallowUp[b] = true;
            }
            if (!trigger) return false;
            _pending = true;
            _moved = false;
            _start = info.pt;
            _downTime = info.time;
            Post(() => _listener.Pressed(info.pt));
            return _swallowUp[b] = true;
        }

        if (trigger && _pending)
        {
            _pending = false;
            _swallowUp[b] = false;
            var quick = unchecked(info.time - _downTime) < _holdMs && !_moved;
            if (quick && !_open)
            {
                // A plain click: given back, once this hook call returns.
                PostThreadMessage(_threadId, WM_REPLAY_CLICK, (IntPtr)(int)button, IntPtr.Zero);
                Post(_listener.Cancelled);
            }
            else Post(() => _listener.Released(info.pt));
            return true;
        }
        var swallow = _swallowUp[b];
        _swallowUp[b] = false;
        return swallow;
    }

    private bool Far(POINT pt) =>
        Math.Abs(pt.X - _start.X) > 2 * GetSystemMetrics(SM_CXDRAG) || Math.Abs(pt.Y - _start.Y) > 2 * GetSystemMetrics(SM_CYDRAG);

    /// <summary>Moves are coalesced: the UI thread gets the latest point, once per turn.</summary>
    private void QueueMove(POINT pt)
    {
        lock (_moveLock)
        {
            _lastMove = pt;
            if (_moveQueued) return;
            _moveQueued = true;
        }
        _ui.InvokeAsync(() =>
        {
            POINT p;
            lock (_moveLock)
            {
                p = _lastMove;
                _moveQueued = false;
            }
            _listener.Moved(p);
        }, DispatcherPriority.Input);
    }

    private void Post(Action action) => _ui.InvokeAsync(action, DispatcherPriority.Input);

    private static bool Held(RadialButton button)
    {
        var swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
        var vk = button switch
        {
            RadialButton.Right => swapped ? VK_LBUTTON : VK_RBUTTON,
            RadialButton.Middle => 0x04,
            RadialButton.X1 => 0x05,
            RadialButton.X2 => 0x06,
            _ => 0,
        };
        return vk != 0 && IsKeyDown(vk);
    }

    private static void Replay(RadialButton button)
    {
        var (down, up, data) = button switch
        {
            RadialButton.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP, 0u),
            RadialButton.Middle => (0x0020u, 0x0040u, 0u),
            RadialButton.X1 => (0x0080u, 0x0100u, 1u),
            _ => (0x0080u, 0x0100u, 2u),
        };
        var inputs = new[]
        {
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = down, mouseData = data } },
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = up, mouseData = data } },
        };
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Log.Error($"Giving the click back failed: {Marshal.GetLastWin32Error()}");
    }

    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }
}
