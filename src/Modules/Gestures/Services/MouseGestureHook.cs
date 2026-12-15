using System.Runtime.InteropServices;
using System.Windows.Threading;
using Gestures.Models;
using static Huma.Core.Native.NativeMethods;

namespace Gestures.Services;

/// <summary>
/// Mouse gestures: a sign drawn with the mouse while the chosen keys are held (or the right or
/// middle button). With keys, moving the mouse while exactly those keys are down draws; letting go
/// of one of them ends the sign. Any other key or a click on the way calls it off (Ctrl+click and
/// the like work as always). Before the keys' release goes on, a key that does nothing is sent, so
/// Windows doesn't take a lone Alt for the menu or a lone Windows key for Start. With a button, its
/// press is held back; let go without drawing, the click is given back to the program under the
/// pointer (tagged, so this hook lets it through).
/// <para>
/// Low-level hooks on a thread of their own with a bare message loop: every mouse move and key waits
/// for them, so they only post to the UI thread. Nothing typed is kept or written: only whether the
/// gesture's keys are down.
/// </para>
/// </summary>
internal sealed class MouseGestureHook : IDisposable
{
    /// <summary>What the hook tells the module (on the UI thread).</summary>
    public interface IListener
    {
        /// <summary>A sign is being drawn, from <paramref name="start"/>.</summary>
        void Began(POINT start);

        /// <summary>The pointer moved on, the strokes so far (null: too many to be a sign).</summary>
        void Moved(POINT pt, string? strokes);

        /// <summary>The sign is finished.</summary>
        void Ended(string? strokes);

        /// <summary>It was called off (a click or another key on the way).</summary>
        void Cancelled();
    }

    private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const int WM_LBUTTONDOWN = 0x0201, WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B;
    private const uint WM_REPLAY_CLICK = 0x8000 + 3; // WM_APP + 3
    private const ushort VK_NOTHING = 0xE8; // unassigned: a key between the press and the release, doing nothing

    /// <summary>Marks the clicks this hook gives back.</summary>
    private static readonly IntPtr ReplayTag = new(0x48554D47); // "HUMG"

    private const int Ctrl = 1, Alt = 2, Shift = 4, Win = 8;

    private readonly Dispatcher _ui;
    private readonly IListener _listener;
    private readonly LowLevelMouseProc _mouseProc, _keyProc;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _mouseHook, _keyHook;

    // Set from the UI thread, read by the hook thread.
    private volatile MouseTrigger _trigger;
    private volatile int _keys;
    private volatile bool _on;
    private double _scale = 1;

    private enum State { Idle, Armed, Drawing, Blocked }

    // Hook thread only.
    private State _state;
    private POINT _start;
    private StrokeRecognizer _strokes = new();
    private bool _swallowUp;
    private bool _moveQueued;
    private POINT _lastMove;
    private string? _lastStrokes;
    private readonly object _moveLock = new();

    public MouseGestureHook(Dispatcher ui, IListener listener)
    {
        _ui = ui;
        _listener = listener;
        _mouseProc = OnMouse;
        _keyProc = OnKey;
    }

    /// <summary>Whether Windows took the hooks.</summary>
    public bool Working => _mouseHook != IntPtr.Zero && _keyHook != IntPtr.Zero;

    /// <summary>What starts a sign (<paramref name="on"/> false: nothing does); <paramref name="scale"/>: the screen's, for the sign's size.</summary>
    public void Configure(bool on, MouseTrigger trigger, string keys, double scale)
    {
        _scale = scale;
        _trigger = trigger;
        _keys = KeysOf(keys);
        _on = on && (trigger != MouseTrigger.Keys || _keys != 0);
    }

    /// <summary>"Ctrl+Alt" as the keys' bits; 0 if empty or a name isn't one of Ctrl, Alt, Shift and Win.</summary>
    internal static int KeysOf(string text)
    {
        var keys = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var bit = part.ToLowerInvariant() switch { "ctrl" or "control" => Ctrl, "alt" => Alt, "shift" => Shift, "win" or "windows" => Win, _ => 0 };
            if (bit == 0) return 0;
            keys |= bit;
        }
        return keys;
    }

    private static int KeysHeld() =>
        (IsKeyDown(0x11) ? Ctrl : 0) | (IsKeyDown(0x12) ? Alt : 0) | (IsKeyDown(0x10) ? Shift : 0) | (IsKeyDown(0x5B) || IsKeyDown(0x5C) ? Win : 0);

    /// <summary>The modifier bit of a key (0: not a modifier).</summary>
    private static int BitOf(uint vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => Shift,
        0x11 or 0xA2 or 0xA3 => Ctrl,
        0x12 or 0xA4 or 0xA5 => Alt,
        0x5B or 0x5C => Win,
        _ => 0,
    };

    public void Install()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(null), 0);
            _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, GetModuleHandle(null), 0);
            if (!Working) Log.Error($"Installing the mouse gestures' hooks failed: {Marshal.GetLastWin32Error()}");
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REPLAY_CLICK)
                {
                    Replay((MouseTrigger)msg.wParam.ToInt32());
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
            _mouseHook = _keyHook = IntPtr.Zero;
        })
        {
            IsBackground = true,
            Name = "HUMA mouse gestures hook",
        };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    public void Dispose()
    {
        if (_thread is null) return;
        _on = false;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    // ------------------------------------------------------------ the mouse

    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data);
                var replayed = (info.flags & LLMHF_INJECTED) != 0 && info.dwExtraInfo == ReplayTag;
                if (!replayed && Mouse((int)message, info)) return new IntPtr(1);
            }
            catch (Exception ex)
            {
                Log.Error("The mouse gestures' hook failed", ex);
                _state = State.Idle;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    /// <summary>True: the message is the gesture's, kept from the programs.</summary>
    private bool Mouse(int msg, MSLLHOOKSTRUCT info)
    {
        if (!_on)
        {
            if (_state != State.Idle) Cancel(State.Idle);
            return false;
        }
        var trigger = _trigger;
        var (down, up) = trigger switch
        {
            MouseTrigger.Right => (WM_RBUTTONDOWN, WM_RBUTTONUP),
            MouseTrigger.Middle => (WM_MBUTTONDOWN, WM_MBUTTONUP),
            _ => (-1, -1),
        };
        if (msg == WM_MOUSEMOVE)
        {
            if (trigger == MouseTrigger.Keys)
            {
                var held = KeysHeld();
                if (_state == State.Blocked && held != _keys) _state = State.Idle;
                else if (_state == State.Idle && held == _keys) Arm(info.pt);
                else if (_state is State.Armed or State.Drawing && held != _keys)
                {
                    Finish(); // the keys went up where the keyboard hook didn't see it (a window run as administrator)
                    return false;
                }
            }
            if (_state is State.Armed or State.Drawing) Track(info.pt);
            return false;
        }
        if (msg == up && _swallowUp)
        {
            _swallowUp = false;
            return true;
        }
        if (msg == down && _state == State.Idle && !FromPenOrTouch(info.dwExtraInfo))
        {
            Arm(info.pt);
            return true;
        }
        if (msg == up && _state is State.Armed or State.Drawing)
        {
            if (_state == State.Armed) PostThreadMessage(_threadId, WM_REPLAY_CLICK, (IntPtr)(int)trigger, IntPtr.Zero); // a plain click after all
            Finish();
            return true;
        }
        if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN && _state is State.Armed or State.Drawing)
        {
            // A click on the way: no sign. A held button's press goes on after all (its release follows as usual).
            if (trigger != MouseTrigger.Keys)
            {
                if (_state == State.Armed) PostThreadMessage(_threadId, WM_REPLAY_CLICK, (IntPtr)(-1 - (int)trigger), IntPtr.Zero);
                else _swallowUp = true;
                Cancel(State.Idle);
            }
            else Cancel(State.Blocked);
        }
        return false;
    }

    /// <summary>Windows' signature on mouse messages it made from a pen or a touch.</summary>
    private static bool FromPenOrTouch(IntPtr extra) => (unchecked((uint)extra.ToInt64()) & 0xFFFFFF00) == 0xFF515700;

    private void Arm(POINT pt)
    {
        _state = State.Armed;
        _start = pt;
        _strokes = new StrokeRecognizer(_scale);
        _strokes.Add(pt.X, pt.Y);
    }

    private void Track(POINT pt)
    {
        _strokes.Add(pt.X, pt.Y);
        if (_state == State.Armed)
        {
            if (_strokes.Extent < 10 * _scale) return;
            _state = State.Drawing;
            var start = _start;
            Post(() => _listener.Began(start));
        }
        lock (_moveLock)
        {
            _lastMove = pt;
            _lastStrokes = _strokes.Strokes;
            if (_moveQueued) return;
            _moveQueued = true;
        }
        Post(() =>
        {
            POINT at;
            string? strokes;
            lock (_moveLock)
            {
                at = _lastMove;
                strokes = _lastStrokes;
                _moveQueued = false;
            }
            _listener.Moved(at, strokes);
        });
    }

    /// <summary>The sign is done: what it was goes to the module (if anything was drawn).</summary>
    private void Finish()
    {
        var drawn = _state == State.Drawing;
        _state = State.Idle;
        if (!drawn) return;
        var strokes = _strokes.Strokes;
        Post(() => _listener.Ended(strokes));
    }

    private void Cancel(State next)
    {
        var drawn = _state == State.Drawing;
        _state = next;
        if (drawn) Post(_listener.Cancelled);
    }

    // ------------------------------------------------------------ the keys

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            try
            {
                var vk = (uint)Marshal.ReadInt32(data);
                var flags = (uint)Marshal.ReadInt32(data, 8);
                var msg = (int)message;
                if ((flags & 0x10 /* injected */) == 0) Key(vk, msg is WM_KEYDOWN or WM_SYSKEYDOWN, msg is WM_KEYUP or WM_SYSKEYUP);
            }
            catch (Exception ex)
            {
                Log.Error("The mouse gestures' key hook failed", ex);
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private void Key(uint vk, bool down, bool up)
    {
        if (!_on || _trigger != MouseTrigger.Keys) return;
        var bit = BitOf(vk);
        if (down)
        {
            // Another key (or a modifier that isn't the gesture's): a shortcut, not a sign. Held keys repeat: those are fine.
            if (_state is State.Armed or State.Drawing && (bit & _keys) == 0) Cancel(State.Blocked);
            return;
        }
        if (!up || (bit & _keys) == 0) return;
        if (_state == State.Blocked)
        {
            _state = State.Idle;
            return;
        }
        if (_state == State.Drawing) Nothing(); // before the release goes on: no menu, no Start
        Finish();
    }

    /// <summary>Presses and lets go of a key that does nothing.</summary>
    private static void Nothing()
    {
        var inputs = new[]
        {
            new KeyInput { Type = 1, Key = new KeyboardInput { VirtualKey = VK_NOTHING } },
            new KeyInput { Type = 1, Key = new KeyboardInput { VirtualKey = VK_NOTHING, Flags = 0x2 /* KEYEVENTF_KEYUP */ } },
        };
        SendKeys((uint)inputs.Length, inputs, Marshal.SizeOf<KeyInput>());
    }

    /// <summary>Gives the held-back click back: wParam the trigger (a press only: −1 − the trigger).</summary>
    private static void Replay(MouseTrigger trigger)
    {
        var pressOnly = (int)trigger < 0;
        if (pressOnly) trigger = (MouseTrigger)(-1 - (int)trigger);
        var (down, up) = trigger == MouseTrigger.Middle ? (0x0020u, 0x0040u) : (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP);
        var inputs = new List<INPUT> { new() { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = down, dwExtraInfo = ReplayTag } } };
        if (!pressOnly) inputs.Add(new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = up, dwExtraInfo = ReplayTag } });
        if (SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>()) != inputs.Count)
            Log.Error($"Giving the click back failed: {Marshal.GetLastWin32Error()}");
    }

    private void Post(Action action) => _ui.InvokeAsync(action, DispatcherPriority.Input);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public IntPtr ExtraInfo;
    }

    /// <summary>INPUT for a key, padded to the size of the mouse's (the union's largest), which SendInput checks.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public uint Type;
        public KeyboardInput Key;
        public long Padding;
    }

    [DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
    private static extern uint SendKeys(uint count, KeyInput[] inputs, int size);
}
