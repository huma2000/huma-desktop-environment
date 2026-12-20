using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Huma.Core;

/// <summary>
/// A keyboard shortcut that works from anywhere ("Ctrl+Alt+S"), registered with Windows. One
/// that another program already uses can't be registered: <see cref="Working"/> says so.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    /// <summary>
    /// The window Windows tells of the shortcuts: one for all of a thread's (in practice the UI
    /// thread's), message-only and kept. One for each shortcut cost 5 ms and its memory every time.
    /// </summary>
    [ThreadStatic] private static HwndSource? _window;
    /// <summary>The thread's shortcuts that Windows took, by the number they were registered with.</summary>
    [ThreadStatic] private static Dictionary<int, Action>? _taken;
    private static int _lastId;

    private readonly IntPtr _hwnd;
    private readonly int _id;
    private bool _disposed;

    /// <summary>Registers <paramref name="text"/> for <paramref name="what"/> (its name in the log); check <see cref="Working"/>.</summary>
    public GlobalHotkey(string text, Action pressed, string what)
    {
        if (Parse(text) is not { } keys) return;
        if (_window is null || _window.IsDisposed)
        {
            _window = new HwndSource(new HwndSourceParameters("HUMA hotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            _window.AddHook(Hook);
            _taken = new Dictionary<int, Action>();
        }
        _hwnd = _window.Handle;
        _id = NextId();
        Working = RegisterHotKey(_hwnd, _id, keys.Modifiers | MOD_NOREPEAT, keys.Key);
        if (Working) _taken![_id] = pressed;
        else Log.Error($"The shortcut {text} for {what} is taken by another program");
    }

    /// <summary>A number no shortcut of this thread has (Windows wants them from 1 to 0xBFFF).</summary>
    private static int NextId()
    {
        int id;
        do id = (Interlocked.Increment(ref _lastId) & 0x7FFFFFFF) % 0xBFFF + 1;
        while (_taken!.ContainsKey(id));
        return id;
    }

    /// <summary>Whether Windows took it (no other program has it).</summary>
    public bool Working { get; }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Not there: pressed right before it was given back.
        if (msg == WM_HOTKEY && _taken?.TryGetValue(wParam.ToInt32(), out var pressed) == true)
        {
            handled = true;
            pressed();
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// "Ctrl+Alt+S" as Windows wants it: the keys held and the key. Null if it isn't a shortcut: no
    /// key, or no Ctrl, Alt or Win to go with it (a letter alone would be taken from every program);
    /// a function key may be alone.
    /// </summary>
    public static (uint Modifiers, uint Key)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        uint modifiers = 0, key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= MOD_CONTROL; break;
                case "alt": modifiers |= MOD_ALT; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                case "win" or "windows": modifiers |= MOD_WIN; break;
                default:
                    if (key != 0 || ParseKey(part) is not { } k) return null;
                    key = (uint)KeyInterop.VirtualKeyFromKey(k);
                    break;
            }
        }
        const uint VK_F1 = 0x70, VK_F24 = 0x87;
        return key != 0 && ((modifiers & (MOD_CONTROL | MOD_ALT | MOD_WIN)) != 0 || key is >= VK_F1 and <= VK_F24) ? (modifiers, key) : null;
    }

    private static Key? ParseKey(string text)
    {
        if (text.Length == 1 && char.IsDigit(text[0])) return Key.D0 + (text[0] - '0');
        return Enum.TryParse<Key>(text, ignoreCase: true, out var key) && key != Key.None ? key : null;
    }

    /// <summary>The shortcut pressed, as text ("Ctrl+Alt+S"); null while only Ctrl, Alt, Shift or Win are down.</summary>
    public static string? Format(ModifierKeys modifiers, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.System or Key.None) return null;
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key is >= Key.D0 and <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString());
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        if (!Working || _disposed) return;
        _disposed = true;
        UnregisterHotKey(_hwnd, _id);
        _taken?.Remove(_id);
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
