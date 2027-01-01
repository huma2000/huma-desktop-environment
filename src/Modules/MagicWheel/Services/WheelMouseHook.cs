using System.Runtime.InteropServices;
using System.Windows.Threading;
using MagicWheel.Models;
using static Huma.Core.Native.NativeMethods;

namespace MagicWheel.Services;

/// <summary>
/// The low-level mouse hook for the magic wheel, everywhere on the screen. Holding the chosen
/// button opens the menu: its press is held back, and if it's let go soon and without moving it was
/// a plain click, replayed so the program under the pointer gets it as always (tagged, so the hook lets it through). While the menu is
/// open every click is the menu's (and kept from the programs under it).
/// Every mouse event waits for this hook, so it runs on its own thread with a bare message loop and
/// only posts to the UI thread: a busy UI thread never slows the mouse down.
/// </summary>
internal sealed class WheelMouseHook : IDisposable
{
    private const uint WM_REPLAY_CLICK = 0x8000 + 2; // WM_APP + 2

    /// <summary>Marks the clicks this hook gives back, so it lets them through. Other injected input (pens and tablets, remote desktop) is handled as any.</summary>
    private static readonly IntPtr ReplayTag = new(0x48554D41); // "HUMA"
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

        /// <summary>The button chosen for clicking was clicked with its keys held: the menu opens there, for clicking.</summary>
        void ClickOpened(POINT pt);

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
    private volatile WheelButton _button;
    private volatile int _holdMs;
    private volatile bool _open;
    private volatile WheelClick _click;
    private volatile int _clickKeys;
    private volatile bool _penTouch;

    /// <summary>
    /// Whether a mouse message was made by Windows from a pen or a touch (its extra information
    /// carries Windows' signature, 0xFF5157xx), as a press and hold or the pen's button becomes a
    /// right-click.
    /// </summary>
    internal static bool FromPenOrTouch(IntPtr extra) => (unchecked((uint)extra.ToInt64()) & 0xFFFFFF00) == 0xFF515700;

    // Hook thread only (set through Configure before it matters).
    private readonly GestureRecognizer _gesture = new();

    // Hook thread only.
    private bool _pending;
    private POINT _start;
    private uint _downTime;
    private bool _moved;
    private readonly bool[] _swallowUp = new bool[5];
    private bool _moveQueued;
    private POINT _lastMove;
    private readonly object _moveLock = new();

    public WheelMouseHook(Dispatcher ui, IListener listener)
    {
        _ui = ui;
        _listener = listener;
        _proc = HookProc;
    }

    /// <summary>The button held to open the menu and for how long; the button clicked with keys held.</summary>
    public void Configure(WheelButton button, int holdMs, WheelClick click, string clickKeys, WheelGesture gesture, bool penTouch = false)
    {
        _penTouch = penTouch;
        lock (_gesture)
        {
            _gesture.Watching = gesture;
            _gesture.Reset();
        }
        _button = button;
        _holdMs = holdMs;
        _clickKeys = KeysOf(clickKeys);
        _click = _clickKeys == 0 ? WheelClick.None : click; // a plain click is never taken
    }

    private const int Ctrl = 1, Alt = 2, Shift = 4, Win = 8;

    /// <summary>"Ctrl+Alt" as the keys' bits.</summary>
    internal static int KeysOf(string text)
    {
        var keys = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            keys |= part.ToLowerInvariant() switch { "ctrl" => Ctrl, "alt" => Alt, "shift" => Shift, "win" => Win, _ => 0 };
        return keys;
    }

    /// <summary>The keys held now, exactly.</summary>
    private static int KeysHeld() =>
        (IsKeyDown(0x11) ? Ctrl : 0) | (IsKeyDown(0x12) ? Alt : 0) | (IsKeyDown(0x10) ? Shift : 0) | (IsKeyDown(0x5B) || IsKeyDown(0x5C) ? Win : 0);

    private static WheelClick ClickOf(WheelButton button) => button switch
    {
        WheelButton.None => WheelClick.Left,
        WheelButton.Right => WheelClick.Right,
        WheelButton.Middle => WheelClick.Middle,
        WheelButton.X1 => WheelClick.X1,
        _ => WheelClick.X2,
    };

    /// <summary>The menu is on screen: clicks are its own.</summary>
    public bool Open
    {
        get => _open;
        set
        {
            _open = value;
            Interlocked.Exchange(ref _unanswered, 0);
        }
    }

    /// <summary>When a click posted to HDE's thread while the menu was open was posted, if it hasn't been taken yet (0: none).</summary>
    private long _unanswered;

    public void Install()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Error($"Installing the magic wheel's mouse hook failed: {Marshal.GetLastWin32Error()}");
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REPLAY_CLICK)
                {
                    Replay((WheelButton)msg.wParam.ToInt32());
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
            Name = "HUMA magic wheel mouse hook",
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
                // The click given back goes through untouched. (Pen and tablet drivers inject their input too: that counts.)
                var replayed = (info.flags & LLMHF_INJECTED) != 0 && info.dwExtraInfo == ReplayTag;
                if (!replayed && Handle((int)wParam, info)) return new IntPtr(1);
            }
            catch (Exception ex)
            {
                Log.Error("Magic wheel mouse hook error", ex); // never into the input system
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static (WheelButton Button, bool Down)? ButtonOf(int msg, MSLLHOOKSTRUCT info)
    {
        var x = (info.mouseData >> 16) == 2 ? WheelButton.X2 : WheelButton.X1;
        return msg switch
        {
            WM_LBUTTONDOWN => (WheelButton.None, true), // the left button: None stands for it here
            WM_LBUTTONUP => (WheelButton.None, false),
            WM_RBUTTONDOWN => (WheelButton.Right, true),
            WM_RBUTTONUP => (WheelButton.Right, false),
            WM_MBUTTONDOWN => (WheelButton.Middle, true),
            WM_MBUTTONUP => (WheelButton.Middle, false),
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
            if (_pending && !_moved && Far(info.pt)) _moved = true;
            if (_pending || _open) QueueMove(info.pt);
            else if (_gesture.Watching != WheelGesture.None && !IsKeyDown(0x01) && !IsKeyDown(0x02) && !IsKeyDown(0x04))
            {
                // A gesture is only the pointer's path with no button down: a drag is never one.
                bool found;
                lock (_gesture) found = _gesture.Add(info.pt.X, info.pt.Y, info.time);
                if (found) Post(() => _listener.ClickOpened(info.pt));
            }
            return false;
        }
        if (ButtonOf(msg, info) is not { } press) return false;
        var (button, down) = press;
        var b = (int)button;
        var trigger = button != WheelButton.None && button == _button;

        if (down)
        {
            _swallowUp[b] = false;
            // Another button while holding: ignored. (The same one again: its release was never seen, as
            // when the screen locked; this press starts over. Windows never saw the held-back press, so
            // the button's state can't tell.)
            if (_pending && !trigger) return _swallowUp[b] = true;
            if (_open)
            {
                // Every click is the menu's while it's open, and only HDE's thread closes it: if that thread
                // hasn't taken a click for a second and a half, it's stuck, and clicks are the user's again.
                var waiting = Interlocked.Read(ref _unanswered);
                if (waiting != 0 && Environment.TickCount64 - waiting > 1500)
                {
                    _open = false;
                    return false;
                }
                if (waiting == 0) Interlocked.Exchange(ref _unanswered, Environment.TickCount64);
                Post(() =>
                {
                    Interlocked.Exchange(ref _unanswered, 0);
                    _listener.Clicked(info.pt, button == WheelButton.None);
                });
                return _swallowUp[b] = true;
            }
            if (_penTouch && button == WheelButton.Right && FromPenOrTouch(info.dwExtraInfo))
            {
                // A pen's or a finger's press and hold (or the pen's button): the menu opens there, for tapping.
                Post(() => _listener.ClickOpened(info.pt));
                return _swallowUp[b] = true;
            }
            if (_click != WheelClick.None && ClickOf(button) == _click && KeysHeld() == _clickKeys)
            {
                // Clicked with its keys held: the menu opens here; the click (and its release) are the menu's.
                Post(() => _listener.ClickOpened(info.pt));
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

    private static void Replay(WheelButton button)
    {
        var (down, up, data) = button switch
        {
            WheelButton.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP, 0u),
            WheelButton.Middle => (0x0020u, 0x0040u, 0u),
            WheelButton.X1 => (0x0080u, 0x0100u, 1u),
            _ => (0x0080u, 0x0100u, 2u),
        };
        var inputs = new[]
        {
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = down, mouseData = data, dwExtraInfo = ReplayTag } },
            new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = up, mouseData = data, dwExtraInfo = ReplayTag } },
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
