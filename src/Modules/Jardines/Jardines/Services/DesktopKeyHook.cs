using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using Jardines.Native;
using Jardines.Views;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// The few keys Jardines needs while the desktop itself has the keyboard (gardens never take it):
/// <list type="bullet">
/// <item>The quick look key (Space by default) previews the selected item: in a garden that draws
/// its items, or on the desktop. While peeking, it works for an item clicked in a garden.</item>
/// <item>Typing a letter or digit opens the search with it, if that option is on.</item>
/// <item>Esc closes the quick look window even when the preview inside it has the keyboard.</item>
/// </list>
/// Every other key, and every key while another window is in front, passes untouched. Renaming an
/// icon on the desktop (its edit box has the keyboard) is left alone too. Like the mouse hook, it
/// runs on a thread of its own so typing never waits for a busy UI thread.
/// </summary>
public sealed class DesktopKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    private const int VK_ESCAPE = 0x1B, VK_SHIFT_KEY = 0x10, VK_CAPITAL = 0x14, VK_SPACE = 0x20;

    private readonly Dispatcher _ui;
    private readonly GardenManager _manager;
    private readonly LowLevelMouseProc _proc; // same signature as a keyboard hook procedure; kept alive while hooked
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    // Hook thread only: the quick look shortcut, parsed once per change.
    private string? _quickLookText;
    private uint _quickLookKey;
    private Gestures.Mods _quickLookMods;

    public DesktopKeyHook(Dispatcher ui, GardenManager manager)
    {
        _ui = ui;
        _manager = manager;
        _proc = HookProc;
    }

    public void Install()
    {
        PowerToys.WarmPeekKeys(); // read before the first key press needs it
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Error($"Installing the keyboard hook failed: {Marshal.GetLastWin32Error()}");
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        })
        {
            IsBackground = true,
            Name = "Jardines keyboard hook",
        };
        _thread.Start();
        ready.Wait();
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            try
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if (Handle(info)) return new IntPtr(1); // swallow
            }
            catch (Exception ex)
            {
                Log.Error("Keyboard hook error", ex); // never let an exception escape into the input system
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private bool Handle(KBDLLHOOKSTRUCT key)
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;

        // The quick look window: Esc closes it wherever its keyboard is (a preview may have it).
        if (QuickLookWindow.OpenHandle is var preview && preview != IntPtr.Zero && foreground == preview)
        {
            if (key.vkCode != VK_ESCAPE) return false;
            _ui.InvokeAsync(QuickLookWindow.CloseOpen);
            return true;
        }

        var onDesktop = DesktopShell.IsDesktopWindow(foreground) && !RenamingIn(foreground);
        var shortcuts = _manager.Config.Shortcuts;
        if ((onDesktop || (_manager.HitTest.Peeking && _manager.QuickLookArmed)) && IsQuickLookKey(shortcuts.QuickLook, key.vkCode))
        {
            // PowerToys Peek previews the desktop's selection itself with its own keys: leave those to it.
            if (onDesktop && !_manager.GardenItemSelected && _manager.Config.QuickLookWith == Models.QuickLookWith.PowerToysPeek && PeekTakes(key.vkCode))
                return false;
            _ui.InvokeAsync(_manager.QuickLookAtSelection);
            return true;
        }

        // HDE's own desktop: its items by keyboard (Explorer's hidden icons must not get these keys).
        if (onDesktop && _manager.LooseDesktopNow is { } loose)
        {
            var held = Gestures.Held();
            var typed = (held & (Gestures.Mods.Ctrl | Gestures.Mods.Alt | Gestures.Mods.Win)) == 0 ? CharOf(key, foreground) : null;
            if (LooseDesktop.Takes(key.vkCode, held, loose.HasSelection, typed, shortcuts.TypeToSearch))
            {
                var vk = key.vkCode;
                _ui.InvokeAsync(() => loose.Key(vk, held, typed));
                return true;
            }
        }

        if (onDesktop && shortcuts.TypeToSearch && (Gestures.Held() & (Gestures.Mods.Ctrl | Gestures.Mods.Alt | Gestures.Mods.Win)) == 0
            && CharOf(key, foreground) is { } c && char.IsLetterOrDigit(c))
        {
            var text = c.ToString();
            _ui.InvokeAsync(() => SearchWindow.Open(_manager, text));
            return true;
        }
        return false;
    }

    private bool IsQuickLookKey(string? shortcut, uint vk)
    {
        if (!ReferenceEquals(shortcut, _quickLookText))
        {
            _quickLookText = shortcut;
            _quickLookKey = 0;
            if (Gestures.TryParseKey(shortcut, out var mods, out var parsed))
            {
                _quickLookKey = (uint)KeyInterop.VirtualKeyFromKey(parsed);
                _quickLookMods = mods;
            }
        }
        return _quickLookKey != 0 && vk == _quickLookKey && Gestures.Held() == _quickLookMods;
    }

    /// <summary>PowerToys Peek is on and reacts to this key on the desktop (its shortcut, or Space with "Space to activate").</summary>
    private static bool PeekTakes(uint vk)
    {
        if (PowerToys.CachedPeekKeys() is not { } peek) return false; // no disk reads here: the hook must be quick
        var held = Gestures.Held();
        if (vk == VK_SPACE && held == Gestures.Mods.None && peek.SpaceToActivate) return true;
        return Gestures.TryParseKey(peek.Shortcut, out var mods, out var parsed) && vk == (uint)KeyInterop.VirtualKeyFromKey(parsed) && held == mods;
    }

    /// <summary>An edit box has the keyboard in that window: an icon is being renamed.</summary>
    private static bool RenamingIn(IntPtr window)
    {
        var thread = GetWindowThreadProcessId(window, out _);
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(thread, ref info) && info.hwndFocus != IntPtr.Zero && ClassOf(info.hwndFocus) == "Edit";
    }

    /// <summary>The character the key types in that window's keyboard layout (Shift and Caps Lock included), if any.</summary>
    private static char? CharOf(KBDLLHOOKSTRUCT key, IntPtr window)
    {
        var state = new byte[256];
        if (IsKeyDown(VK_SHIFT_KEY)) state[VK_SHIFT_KEY] = 0x80;
        if ((GetKeyState(VK_CAPITAL) & 1) != 0) state[VK_CAPITAL] = 1;
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(window, out _));
        var buffer = new StringBuilder(4);
        // Flag 4: don't change the keyboard state (dead keys keep working in the app that gets the key).
        var n = ToUnicodeEx(key.vkCode, key.scanCode, state, buffer, buffer.Capacity, 4, layout);
        return n == 1 ? buffer[0] : null;
    }

    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buffer, int size, uint flags, IntPtr layout);
}
