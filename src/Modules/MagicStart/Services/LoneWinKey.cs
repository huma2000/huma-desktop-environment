using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MagicStart.Services;

/// <summary>
/// The Windows key pressed and let go on its own, for HUMA's Start. Windows opens its own Start
/// when the key goes up with nothing pressed meanwhile; just before that, this sends a key that
/// does nothing (as the docks' taskbar shortcuts do), so Windows takes it for a shortcut and
/// doesn't. Win+key shortcuts aren't touched (any other key pressed while Windows' is down makes
/// it a shortcut, which goes on to Windows as always), except Win+X while HUMA's Win+X menu is on:
/// that one is kept from Windows and opens HUMA's. No key is kept or written anywhere.
/// <para>
/// A low-level keyboard hook on its own thread, so a busy HUMA never slows the keyboard down; the
/// press is handed to the UI thread. Windows doesn't show it keys typed into programs run as
/// administrator (unless HUMA is too): there the key opens Windows' Start.
/// </para>
/// </summary>
internal sealed class LoneWinKey : IDisposable
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const ushort VK_DUMMY = 0xFF;

    private readonly Dispatcher _ui;
    private readonly Action _pressed;
    private readonly Thread _thread;
    private readonly HookProc _proc; // kept alive: Windows calls it
    private uint _threadId;
    private IntPtr _hook;
    /// <summary>The Windows key is down and nothing else was pressed since.</summary>
    private bool _alone;

    public LoneWinKey(Dispatcher ui, Action pressed)
    {
        _ui = ui;
        _pressed = pressed;
        _proc = OnKey;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "HUMA Start key" };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Whether Windows took the hook.</summary>
    public bool Working => _hook != IntPtr.Zero;

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Error($"The Windows key can't open HUMA's Start (error {Marshal.GetLastWin32Error()})");
        ready.Set();
        if (_hook == IntPtr.Zero) return;
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    /// <summary>The Windows key alone opens HUMA's Start (otherwise it's left to Windows).</summary>
    public volatile bool Lone = true;

    /// <summary>Win+X opens HUMA's Win+X menu (otherwise Windows' own).</summary>
    public volatile bool WinX;

    /// <summary>On the UI thread: Win+X pressed.</summary>
    public Action? WinXPressed { get; init; }

    /// <summary>X went down with Win: its release is kept from Windows too.</summary>
    private bool _xCaught;

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var vk = (uint)Marshal.ReadInt32(data);
            var msg = (int)message;
            if (vk != VK_DUMMY && Follow(vk, msg is WM_KEYDOWN or WM_SYSKEYDOWN, msg is WM_KEYUP or WM_SYSKEYUP)) return 1;
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    /// <summary>True: the key is kept from everyone else (Win+X, when HUMA's menu takes it).</summary>
    private bool Follow(uint vk, bool down, bool up)
    {
        var win = vk is VK_LWIN or VK_RWIN;
        if (down)
        {
            if (win)
            {
                // Held down, the key repeats: still alone. The other Windows key while one is down: not alone.
                if (!_alone && !OtherWinDown(vk)) _alone = true;
                return false;
            }
            _alone = false; // a shortcut (Win+E…) or a key on its own
            if (vk != 'X' || !WinX || WinXPressed is null || !WinDown() || Down(VK_CONTROL) || Down(VK_MENU) || Down(VK_SHIFT)) return false;
            if (_xCaught) return true; // held down, repeating: once is enough
            _xCaught = true;
            Dummy(); // Windows takes the Win key's release for a shortcut's, not for "open Start"
            _ui.BeginInvoke(WinXPressed);
            return true;
        }
        if (up && vk == 'X' && _xCaught)
        {
            _xCaught = false;
            return true;
        }
        if (!up || !win || !_alone) return false;
        _alone = false;
        if (!Lone) return false;
        Dummy(); // before the key's release goes on: Windows takes it for a shortcut
        _ui.BeginInvoke(_pressed);
        return false;
    }

    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;

    private static bool Down(int vk) => (GetAsyncKeyState((uint)vk) & 0x8000) != 0;

    private static bool WinDown() => Down(VK_LWIN) || Down(VK_RWIN);

    private static bool OtherWinDown(uint vk) => (GetAsyncKeyState(vk == VK_LWIN ? (uint)VK_RWIN : VK_LWIN) & 0x8000) != 0;

    private static void Dummy()
    {
        var inputs = new INPUT[2];
        inputs[0].type = inputs[1].type = 1; // keyboard
        inputs[0].ki.wVk = inputs[1].ki.wVk = VK_DUMMY;
        inputs[1].ki.dwFlags = 0x2; // key up
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Lets HUMA bring its Start to the front right after the key: Windows only lets the program
    /// that got the last input do that, and the key's release went on after the hook. An empty mouse
    /// input (no move, no button) makes HUMA that program.
    /// </summary>
    public static void AllowForeground()
    {
        var input = new INPUT[1];
        input[0].type = 0; // mouse, all zero
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>An INPUT with its union as large as its largest member (a mouse input), so its size is right.</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public KEYBDINPUT ki;
        [FieldOffset(8)] private MOUSEINPUT _mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(uint vk);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
