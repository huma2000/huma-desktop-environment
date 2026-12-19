using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Huma.Core;

/// <summary>What an action does.</summary>
public enum HumaActionKind
{
    /// <summary>Opens a file, folder, web address or shell item ("shell:downloads"), as double-clicking it would.</summary>
    Open,
    /// <summary>Starts a program with arguments, in a working folder.</summary>
    Run,
    /// <summary>Presses keys ("Ctrl+Shift+Esc", "Win+D") in the window in front.</summary>
    Keys,
    /// <summary>One of the modules' commands ("gardens.Search"), see <see cref="HumaActions.Register"/>.</summary>
    Command,
}

/// <summary>
/// Something a button, a menu slice or a shortcut does: the one way every module describes
/// "do this when clicked", saved in settings files as it is.
/// </summary>
public sealed record HumaAction
{
    public HumaActionKind Kind { get; init; }

    /// <summary>Open: the item. Run: the program. Keys: the keys ("Ctrl+Shift+Esc"). Command: its id.</summary>
    public string Target { get; init; } = "";

    /// <summary>Run: the program's arguments. Command: its text, for commands that take one (what to search for).</summary>
    public string? Arguments { get; init; }

    /// <summary>Run: the folder it starts in; null: the program's own.</summary>
    public string? WorkingFolder { get; init; }

    /// <summary>The name shown for it; null: one made from what it does.</summary>
    public string? Title { get; init; }
}

/// <summary>
/// The button an action was run from: its rectangle on the screen (in pixels) and the screen edge it
/// sits on (a dock's), so what the action opens can appear beside it, away from that edge.
/// </summary>
public readonly record struct ActionOrigin(System.Windows.Rect Bounds, System.Windows.Controls.Dock Edge);

/// <summary>Runs actions, and the commands modules offer to them.</summary>
public static class HumaActions
{
    private sealed record Entry(string Id, Func<string> Title, Action<string?> Run, bool TakesText);

    private static readonly List<Entry> Registered = new();

    /// <summary>
    /// Offers a command to every action ("gardens.Search": open Gardens' search). Called by a
    /// module when it starts, on the UI thread; the command runs there too. Registering an id again
    /// replaces it.
    /// </summary>
    public static void Register(string id, Func<string> title, Action run) => Add(new Entry(id, title, _ => run(), false));

    /// <summary>A command that takes a text (an action's <see cref="HumaAction.Arguments"/>; null when none): what to search for, say.</summary>
    public static void Register(string id, Func<string> title, Action<string?> run) => Add(new Entry(id, title, run, true));

    private static void Add(Entry entry)
    {
        Registered.RemoveAll(e => e.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
        Registered.Add(entry);
    }

    /// <summary>The command takes a text (see <see cref="Register(string, Func{string}, Action{string?})"/>).</summary>
    public static bool TakesText(string id) => Find(id)?.TakesText == true;

    /// <summary>Takes a module's commands back (it stopped): every id starting with <paramref name="prefix"/>.</summary>
    public static void Unregister(string prefix) =>
        Registered.RemoveAll(e => e.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The commands on offer, with their names in the interface language.</summary>
    public static IReadOnlyList<(string Id, string Title)> Commands => Registered.Select(e => (e.Id, e.Title())).ToList();

    /// <summary>The name shown for an action.</summary>
    public static string Describe(HumaAction action)
    {
        if (!string.IsNullOrWhiteSpace(action.Title)) return action.Title;
        return action.Kind switch
        {
            HumaActionKind.Command => Find(action.Target)?.Title()
                ?? (action.Target == ShellPanels.NotificationsCommand ? Loc.Get("HumaNoteCenter") : action.Target), // a touchpad tap's at first, also while the shell module isn't running
            HumaActionKind.Keys => action.Target,
            _ => Path.GetFileNameWithoutExtension(action.Target.TrimEnd('\\')) is { Length: > 0 } name ? name : action.Target,
        };
    }

    /// <summary>Does it. False (and logged) if it couldn't: a file that's gone, a command whose module is off…</summary>
    public static bool Run(HumaAction action) => Run(action, false);

    /// <summary>
    /// Runs it; <paramref name="elevated"/>: a program or item opened as administrator (Windows asks
    /// first). Keys and commands run as always.
    /// </summary>
    public static bool Run(HumaAction action, bool elevated)
    {
        try
        {
            switch (action.Kind)
            {
                case HumaActionKind.Open:
                    if (elevated) Launch.OpenElevated(action.Target);
                    else Launch.Open(action.Target);
                    return true;
                case HumaActionKind.Run:
                    using (Process.Start(new ProcessStartInfo(action.Target, action.Arguments ?? "")
                    {
                        UseShellExecute = true,
                        Verb = elevated ? "runas" : "",
                        WorkingDirectory = action.WorkingFolder ?? Path.GetDirectoryName(action.Target) ?? "",
                    })) { }
                    return true;
                case HumaActionKind.Keys:
                    if (ParseKeys(action.Target) is not { } keys) throw new FormatException($"Unknown keys: {action.Target}");
                    return Press(keys);
                case HumaActionKind.Command:
                    if (Find(action.Target) is not { } command) throw new InvalidOperationException($"No command {action.Target}");
                    command.Run(string.IsNullOrWhiteSpace(action.Arguments) ? null : action.Arguments);
                    return true;
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (elevated && ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: the user said no when Windows asked.
        }
        catch (Exception ex)
        {
            Log.Error($"The action {action.Kind} \"{action.Target}\" failed", ex);
        }
        return false;
    }

    /// <summary>Whether a module offers the command now (its module is on and started).</summary>
    public static bool Offers(string id) => Find(id) is not null;

    /// <summary>Runs a command with no text, if its module offers it now; false if not.</summary>
    public static bool RunCommand(string id)
    {
        if (Find(id) is not { } command) return false;
        command.Run(null);
        return true;
    }

    /// <summary>
    /// While a command runs: the button that ran it (a dock's), so what it opens can appear next to it. Null: run by a key, or from nowhere in particular.
    /// </summary>
    public static ActionOrigin? Origin { get; private set; }

    /// <summary>Runs it as clicked on a button at <paramref name="origin"/> (see <see cref="Origin"/>).</summary>
    public static bool Run(HumaAction action, ActionOrigin origin)
    {
        Origin = origin;
        try { return Run(action); }
        finally { Origin = null; }
    }

    /// <summary>
    /// Where a button that runs the command is on the screen, if a module shows one (the docks
    /// answer for their start buttons), the one on the screen the user works on first. Null: none shown.
    /// </summary>
    public static Func<string, ActionOrigin?>? FindButton { get; set; }

    private static Entry? Find(string id) => Registered.Find(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------ keys

    private static readonly Dictionary<string, ushort> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = 0x11, ["Control"] = 0x11, ["Shift"] = 0x10, ["Alt"] = 0x12, ["Win"] = 0x5B, ["Windows"] = 0x5B,
        ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Space"] = 0x20,
        ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Ins"] = 0x2D,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PgUp"] = 0x21, ["PageDown"] = 0x22, ["PgDn"] = 0x22,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["PrintScreen"] = 0x2C, ["Apps"] = 0x5D,
        ["VolumeMute"] = 0xAD, ["VolumeDown"] = 0xAE, ["VolumeUp"] = 0xAF,
        ["MediaNext"] = 0xB0, ["MediaPrevious"] = 0xB1, ["MediaStop"] = 0xB2, ["MediaPlayPause"] = 0xB3,
    };

    /// <summary>Keys that need the "extended" flag to be told apart from the number pad's.</summary>
    private static readonly HashSet<ushort> Extended = new() { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5D };

    /// <summary>"Ctrl+Shift+Esc" as virtual-key codes, in the order to press them; null if a name isn't known.</summary>
    internal static IReadOnlyList<ushort>? ParseKeys(string text)
    {
        var keys = new List<ushort>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Names.TryGetValue(part, out var named)) keys.Add(named);
            else if (part.Length == 1 && char.ToUpperInvariant(part[0]) is var c and (>= 'A' and <= 'Z' or >= '0' and <= '9')) keys.Add(c);
            else if (part.Length is 2 or 3 && (part[0] is 'F' or 'f') && int.TryParse(part[1..], out var f) && f is >= 1 and <= 24)
                keys.Add((ushort)(0x70 + f - 1));
            else return null;
        }
        return keys.Count > 0 ? keys : null;
    }

    /// <summary>Presses the keys in order and lets go of them in reverse.</summary>
    private static bool Press(IReadOnlyList<ushort> keys)
    {
        var inputs = new Input[keys.Count * 2];
        for (var i = 0; i < keys.Count; i++)
        {
            var flags = Extended.Contains(keys[i]) ? KEYEVENTF_EXTENDEDKEY : 0u;
            inputs[i] = Key(keys[i], flags);
            inputs[inputs.Length - 1 - i] = Key(keys[i], flags | KEYEVENTF_KEYUP);
        }
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    private static Input Key(ushort vk, uint flags) =>
        new() { Type = INPUT_KEYBOARD, Union = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = vk, Flags = flags } } };

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x1;
    private const uint KEYEVENTF_KEYUP = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    /// <summary>The union's largest member (the mouse's) sets INPUT's size, which SendInput checks.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInputSize
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInputSize Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
