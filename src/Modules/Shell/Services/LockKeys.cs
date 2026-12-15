using System.Runtime.InteropServices;
using System.Windows.Interop;
using Shell.Views;

namespace Shell.Services;

/// <summary>
/// Caps Lock and Num Lock shown in the key overlay when pressed (v0.36), as many laptops' own
/// software and Plasma do. The keys are seen through raw input (a message-only window registered for
/// the keyboard, also in the background): no keyboard hook, nothing is held up or taken. Only the
/// press of those two keys is looked at; the overlay says whether the key is now on or off.
/// </summary>
internal static class LockKeys
{
    private const int WM_INPUT = 0x00FF, RIM_TYPEKEYBOARD = 1, RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 0x1, RI_KEY_BREAK = 1;
    public const int VK_CAPITAL = 0x14, VK_NUMLOCK = 0x90;

    private static HwndSource? _window;
    private static readonly HashSet<int> Down = new();

    public static void Start()
    {
        if (_window is not null) return;
        _window = new HwndSource(new HwndSourceParameters("HUMA lock keys") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, Width = 0, Height = 0 });
        _window.AddHook(OnMessage);
        var device = new RAWINPUTDEVICE { UsagePage = 1, Usage = 6 /* keyboard */, Flags = RIDEV_INPUTSINK, Target = _window.Handle };
        if (!RegisterRawInputDevices([device], 1, Marshal.SizeOf<RAWINPUTDEVICE>()))
            Log.Error($"Caps Lock and Num Lock can't be shown (error {Marshal.GetLastWin32Error()})");
    }

    public static void Stop()
    {
        if (_window is null) return;
        var device = new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = RIDEV_REMOVE, Target = IntPtr.Zero };
        RegisterRawInputDevices([device], 1, Marshal.SizeOf<RAWINPUTDEVICE>());
        _window.Dispose();
        _window = null;
        Down.Clear();
    }

    private static IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return IntPtr.Zero;
        var size = 0;
        var header = Marshal.SizeOf<RAWINPUTHEADER>();
        GetRawInputData(lParam, 0x10000003 /* RID_INPUT */, IntPtr.Zero, ref size, header);
        if (size <= 0 || size > 1024) return IntPtr.Zero;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetRawInputData(lParam, 0x10000003, buffer, ref size, header) != size) return IntPtr.Zero;
            var raw = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (raw.Type != RIM_TYPEKEYBOARD) return IntPtr.Zero;
            var keyboard = Marshal.PtrToStructure<RAWKEYBOARD>(buffer + header);
            if (Pressed(Down, keyboard.VKey, (keyboard.Flags & RI_KEY_BREAK) == 0) is { } key)
                // Windows has switched the key's state by the time the press arrives here; read once it has settled.
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => Show(key), System.Windows.Threading.DispatcherPriority.Background);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// The lock key this event presses, if any: its first press only (holding a key repeats the
    /// press, which doesn't switch it again); <paramref name="down"/> tracks which are held.
    /// </summary>
    public static int? Pressed(HashSet<int> down, int vk, bool makes)
    {
        if (vk is not (VK_CAPITAL or VK_NUMLOCK)) return null;
        if (!makes)
        {
            down.Remove(vk);
            return null;
        }
        return down.Add(vk) ? vk : null;
    }

    private static void Show(int vk)
    {
        var on = (GetKeyState(vk) & 1) != 0;
        KeyOverlay.ShowLockKey(vk == VK_CAPITAL, on);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort UsagePage, Usage;
        public int Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public int Type, Size;
        public IntPtr Device, WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode, Flags, Reserved, VKey;
        public uint Message, ExtraInformation;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, int count, int size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(IntPtr input, uint command, IntPtr data, ref int size, int headerSize);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
}
