using System.Windows.Input;

namespace Huma.Core;

/// <summary>
/// A keyboard shortcut that works everywhere, as a module offers it to HUMA's Shortcuts page.
/// </summary>
/// <param name="Id">Unique across modules ("gardens.Peek", "magicstart.open"…).</param>
/// <param name="Group">The module's name, as the page heads its shortcuts.</param>
/// <param name="Title">What it does.</param>
/// <param name="Get">The keys now ("Win+Alt+Space"); null or empty: none.</param>
/// <param name="Set">Changes the keys (null: none): the module saves and registers them.</param>
/// <param name="Working">False when it's set but Windows didn't give it (another program has it).</param>
/// <param name="Pause">Lets go of the module's shortcuts while one is being typed in, and takes them back.</param>
public sealed record HumaShortcut(string Id, Func<string> Group, Func<string> Title, Func<string?> Get, Action<string?> Set,
    Func<bool> Working, Action<bool> Pause);

/// <summary>
/// Every module's shortcuts that work everywhere, in one place: HUMA's Shortcuts page lists and
/// edits them, and anything that sets one can ask whether another already has the same keys.
/// </summary>
public static class HumaShortcuts
{
    private static readonly List<HumaShortcut> List = new();

    /// <summary>A module's shortcut (registering the same id again replaces it).</summary>
    public static void Register(HumaShortcut shortcut)
    {
        lock (List)
        {
            List.RemoveAll(s => s.Id == shortcut.Id);
            List.Add(shortcut);
        }
    }

    /// <summary>Takes away the shortcuts whose id starts with <paramref name="prefix"/> (a module stopping).</summary>
    public static void Unregister(string prefix)
    {
        lock (List) List.RemoveAll(s => s.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<HumaShortcut> All
    {
        get { lock (List) return List.ToList(); }
    }

    /// <summary>
    /// Another shortcut (not <paramref name="id"/>) with the same keys as <paramref name="keys"/>, if
    /// any: another of HUMA's first, then one of PowerToys' (its group "PowerToys", its title the module).
    /// </summary>
    public static HumaShortcut? Clash(string id, string? keys)
    {
        if (Normalize(keys) is not { } wanted) return null;
        if (All.FirstOrDefault(s => s.Id != id && Normalize(s.Get()) == wanted) is { } ours) return ours;
        return PowerToysShortcuts.Clash(keys) is { } module
            ? new HumaShortcut("powertoys:" + module, () => "PowerToys", () => module, () => keys, _ => { }, () => true, _ => { })
            : null;
    }

    /// <summary>Lets go of every module's shortcuts (while one is typed in), or takes them back.</summary>
    public static void PauseAll(bool pause)
    {
        foreach (var s in All)
        {
            try { s.Pause(pause); }
            catch (Exception ex) { Log.Error($"Pausing the shortcut {s.Id} failed", ex); }
        }
    }

    /// <summary>
    /// The same keys written one way ("Alt+Win+SPACE" and "Win+Alt+Space" are the same): the keys held
    /// in a fixed order, then the key's own name. Null when it isn't a key combination.
    /// </summary>
    public static string? Normalize(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys)) return null;
        bool ctrl = false, alt = false, shift = false, win = false;
        Key? key = null;
        foreach (var part in keys.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                case "win" or "windows": win = true; break;
                default:
                    if (key is not null) return null;
                    if (part.Length == 1 && char.IsDigit(part[0])) key = Key.D0 + (part[0] - '0');
                    else if (Enum.TryParse<Key>(part, ignoreCase: true, out var k) && k != Key.None) key = k;
                    else return null;
                    break;
            }
        }
        if (key is null) return null;
        return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + (win ? "Win+" : "") + (int)key.Value;
    }

    /// <summary>
    /// Keys that may be a shortcut everywhere: with Ctrl, Alt or Win, or a function key (a plain key
    /// would be taken from every program).
    /// </summary>
    public static bool AllowedEverywhere(ModifierKeys held, Key key) =>
        (held & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0 || key is >= Key.F1 and <= Key.F24;
}
