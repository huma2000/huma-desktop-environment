using System.Windows.Input;
using Jardines.Models;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Shortcuts as text: keys like "Win+Alt+Space", "Alt+Enter" or "Escape", and modifier sets like
/// "Ctrl+Shift". Used everywhere Jardines reacts to the keyboard or to keys held with the mouse,
/// so every one of them comes from the settings.
/// </summary>
public static class Gestures
{
    [Flags]
    public enum Mods
    {
        None = 0,
        Ctrl = 1,
        Alt = 2,
        Shift = 4,
        Win = 8,
    }

    /// <summary>Parses "Ctrl+Alt" (also accepts a full shortcut and ignores its key).</summary>
    public static Mods ParseModifiers(string? text)
    {
        var mods = Mods.None;
        if (string.IsNullOrWhiteSpace(text)) return mods;
        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            mods |= part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => Mods.Ctrl,
                "alt" => Mods.Alt,
                "shift" => Mods.Shift,
                "win" or "windows" => Mods.Win,
                _ => Mods.None,
            };
        }
        return mods;
    }

    public static string FormatModifiers(Mods mods)
    {
        var parts = new List<string>();
        if (mods.HasFlag(Mods.Ctrl)) parts.Add("Ctrl");
        if (mods.HasFlag(Mods.Win)) parts.Add("Win");
        if (mods.HasFlag(Mods.Alt)) parts.Add("Alt");
        if (mods.HasFlag(Mods.Shift)) parts.Add("Shift");
        return string.Join("+", parts);
    }

    /// <summary>Parses "Win+Alt+Space": the modifiers and the (single) key.</summary>
    public static bool TryParseKey(string? text, out Mods mods, out Key key)
    {
        mods = Mods.None;
        key = Key.None;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        foreach (var part in parts[..^1])
        {
            var m = ParseModifiers(part);
            if (m == Mods.None) return false;
            mods |= m;
        }
        var keyText = parts[^1];
        if (keyText.Length == 1 && char.IsDigit(keyText[0])) keyText = "D" + keyText;
        if (keyText.Equals("Esc", StringComparison.OrdinalIgnoreCase)) keyText = "Escape";
        return Enum.TryParse(keyText, ignoreCase: true, out key) && key != Key.None;
    }

    /// <summary>Two shortcuts are the same keys, however they are written ("Ctrl+Space", "control + space").</summary>
    public static bool SameShortcut(string? a, string? b) =>
        TryParseKey(a, out var modsA, out var keyA) && TryParseKey(b, out var modsB, out var keyB) && modsA == modsB && keyA == keyB;

    /// <summary>The virtual-key code of a shortcut's key (0 if there's none).</summary>
    public static uint VirtualKey(string? text) =>
        TryParseKey(text, out _, out var key) ? (uint)KeyInterop.VirtualKeyFromKey(key) : 0;

    /// <summary>Modifier flags for RegisterHotKey.</summary>
    public static uint HotkeyModifiers(Mods mods) =>
        (mods.HasFlag(Mods.Alt) ? 0x1u : 0) | (mods.HasFlag(Mods.Ctrl) ? 0x2u : 0) |
        (mods.HasFlag(Mods.Shift) ? 0x4u : 0) | (mods.HasFlag(Mods.Win) ? 0x8u : 0);

    /// <summary>Modifiers held right now (works from any thread, e.g. the mouse hook).</summary>
    public static Mods Held() =>
        (IsKeyDown(VK_CONTROL) ? Mods.Ctrl : Mods.None) |
        (IsKeyDown(VK_MENU) ? Mods.Alt : Mods.None) |
        (IsKeyDown(VK_SHIFT) ? Mods.Shift : Mods.None) |
        (IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN) ? Mods.Win : Mods.None);

    /// <summary>Exactly these modifiers are held (for gestures: Ctrl+double-click isn't Ctrl+Shift+double-click).</summary>
    public static bool HeldExactly(string? modifiers) => Held() == ParseModifiers(modifiers);

    /// <summary>
    /// All of these modifiers are held (others may be too). False when none are configured: an
    /// empty "hold this key to…" setting means the feature is off.
    /// </summary>
    public static bool HeldAll(string? modifiers)
    {
        var wanted = ParseModifiers(modifiers);
        return wanted != Mods.None && (Held() & wanted) == wanted;
    }

    /// <summary>Does this key press (in one of Jardines' own windows) match the shortcut?</summary>
    public static bool Matches(string? shortcut, KeyEventArgs e)
    {
        if (!TryParseKey(shortcut, out var mods, out var key)) return false;
        var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
        if (pressed == Key.ImeProcessed) pressed = e.ImeProcessedKey;
        return pressed == key && Held() == mods;
    }

    /// <summary>Text for a key press in a shortcut box, or null while only modifiers are down.</summary>
    public static string? Format(Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.System or Key.None) return null;
        var name = key is >= Key.D0 and <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString();
        var mods = FormatModifiers(Held());
        return mods.Length > 0 ? mods + "+" + name : name;
    }

    /// <summary>"Ctrl + double-click with the left button" style description of a mouse gesture.</summary>
    public static string Describe(MouseGestureSetting g, bool drag)
    {
        if (!g.Enabled) return Loc.Get("GestureOff");
        var button = Loc.Get("MouseButton" + g.Button);
        var action = drag ? Loc.Format("GestureDrag", button) : Loc.Format(g.Click == ClickKind.Click ? "GestureClick" : "GestureDoubleClick", button);
        var mods = FormatModifiers(ParseModifiers(g.Modifiers));
        return mods.Length > 0 ? $"{mods} + {action}" : action;
    }
}
