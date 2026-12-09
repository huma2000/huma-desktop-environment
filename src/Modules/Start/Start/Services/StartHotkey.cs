using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Start.Services;

/// <summary>
/// A keyboard shortcut that opens Start from anywhere ("Ctrl+Alt+S"), registered with Windows. One
/// that another program already uses can't be registered: <see cref="Working"/> says so.
/// </summary>
internal sealed class StartHotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312, Id = 0x5354; // "ST"
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    private readonly HwndSource _window;
    private readonly Action _pressed;

    /// <summary>Registers <paramref name="text"/>; check <see cref="Working"/>.</summary>
    public StartHotkey(string text, Action pressed)
    {
        _pressed = pressed;
        // A message-only window: never shown, only told of the shortcut.
        _window = new HwndSource(new HwndSourceParameters("HUMA Start hotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(Hook);
        if (Parse(text) is { } keys)
        {
            Working = RegisterHotKey(_window.Handle, Id, keys.Modifiers | MOD_NOREPEAT, keys.Key);
            if (!Working) Log.Error($"The shortcut {text} for Start is taken by another program");
        }
    }

    /// <summary>Whether Windows took it (no other program has it).</summary>
    public bool Working { get; }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == Id)
        {
            handled = true;
            _pressed();
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// "Ctrl+Alt+S" as Windows wants it: the keys held and the key. Null if it isn't a shortcut: no
    /// key, or no Ctrl, Alt or Win to go with it (a letter alone would be taken from every program).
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
        return key != 0 && (modifiers & (MOD_CONTROL | MOD_ALT | MOD_WIN)) != 0 ? (modifiers, key) : null;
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
        UnregisterHotKey(_window.Handle, Id);
        _window.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
