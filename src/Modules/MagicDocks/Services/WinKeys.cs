using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MagicDocks.Services;

/// <summary>What a taskbar shortcut asks a dock for.</summary>
internal enum WinKey
{
    /// <summary>Win+1…Win+0: the dock's nth app (<see cref="WinKeys.Pressed"/>'s number).</summary>
    Number,
    /// <summary>Win+T: the keyboard on the dock's apps.</summary>
    Apps,
    /// <summary>Win+B: the keyboard on the dock's notification area.</summary>
    Tray,
}

/// <summary>
/// The taskbar's shortcuts (Win+number, Win+T, Win+B) for the docks while Windows' taskbar is hidden.
/// Explorer owns them, so they can't be registered: a low-level keyboard hook sees them first and
/// keeps them from Explorer. It looks at nothing else: every other key goes on at once, and no key is
/// kept or written anywhere. Windows doesn't show it keys typed into programs run as administrator
/// (unless HUMA is too): there the shortcuts stay Explorer's.
/// <para>
/// The hook runs on its own thread, so a busy HUMA never slows the keyboard down; what it catches is
/// handed to the UI thread.
/// </para>
/// </summary>
internal sealed class WinKeys : IDisposable
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    /// <summary>Sent after a shortcut caught, so Windows doesn't take the Win key's release alone as "open Start".</summary>
    private const ushort VK_DUMMY = 0xFF;

    private readonly Dispatcher _ui;
    private readonly Action<WinKey, int, bool> _pressed;
    private readonly Thread _thread;
    private readonly HookProc _proc; // kept alive: Windows calls it
    private uint _threadId;
    private IntPtr _hook;
    /// <summary>Keys caught on the way down: their release is kept from Explorer too.</summary>
    private readonly HashSet<uint> _caught = new();

    /// <param name="pressed">On the UI thread: what was asked, the number (1 to 10) for Win+number, and whether Shift was down.</param>
    public WinKeys(Dispatcher ui, Action<WinKey, int, bool> pressed)
    {
        _ui = ui;
        _pressed = pressed;
        _proc = OnKey;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "HUMA taskbar keys" };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Whether Windows took the hook.</summary>
    public bool Working => _hook != IntPtr.Zero;

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Error($"The taskbar's shortcuts can't go to the docks (error {Marshal.GetLastWin32Error()})");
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

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
            var msg = (int)message;
            if (key.vkCode != VK_DUMMY && Catch(key.vkCode, msg is WM_KEYDOWN or WM_SYSKEYDOWN, msg is WM_KEYUP or WM_SYSKEYUP)) return 1;
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    /// <summary>True: the key is a shortcut of the docks' (or its release), kept from everyone else.</summary>
    private bool Catch(uint vk, bool down, bool up)
    {
        if (up) return _caught.Remove(vk);
        if (!down) return false;
        if (!Down(VK_LWIN) && !Down(VK_RWIN) || Down(VK_CONTROL) || Down(VK_MENU)) return false;
        var shift = Down(VK_SHIFT);
        (WinKey What, int Number)? asked = vk switch
        {
            >= 0x31 and <= 0x39 => (WinKey.Number, (int)vk - 0x30), // 1…9
            0x30 => (WinKey.Number, 10),                            // 0: the tenth
            'T' when !shift => (WinKey.Apps, 0),
            'B' when !shift => (WinKey.Tray, 0),
            _ => null,
        };
        if (asked is not { } it) return false;
        if (!_caught.Add(vk)) return true; // held down, repeating: once is enough (an app isn't started ten times)
        Dummy();
        _ui.BeginInvoke(() => _pressed(it.What, it.Number, shift));
        return true;
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>
    /// Lets HUMA bring a window to the front right after a shortcut: Windows only lets the program
    /// that got the last input do that, and the shortcut's keys went on (Win's release) after the
    /// hook. An empty mouse input (no move, no button) makes HUMA that program.
    /// </summary>
    public static void AllowForeground()
    {
        var input = new INPUT[1];
        input[0].type = 0; // mouse, all zero
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    private static void Dummy()
    {
        var inputs = new INPUT[2];
        inputs[0].type = inputs[1].type = 1; // keyboard
        inputs[0].ki.wVk = inputs[1].ki.wVk = VK_DUMMY;
        inputs[1].ki.dwFlags = 0x2; // key up
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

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
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
