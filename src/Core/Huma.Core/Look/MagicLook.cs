namespace Huma.Core;

/// <summary>What shows a magic look: HDE's own window, or PowerToys Peek.</summary>
public enum MagicLookWith { Hde, PowerToysPeek }

/// <summary>Magic look's settings, kept with HDE's own (huma.json): it belongs to HDE, whatever module's items it shows.</summary>
public sealed class MagicLookSettings
{
    /// <summary>HDE's own window, or PowerToys Peek (if installed and on; HDE's own otherwise).</summary>
    public MagicLookWith With { get; set; } = MagicLookWith.Hde;

    /// <summary>The key that shows the selected item, with the desktop focused or while peeking. "" for none.</summary>
    public string Key { get; set; } = "Space";

    public MagicLookSettings Copy() => new() { With = With, Key = Key };

    /// <summary>Values from a file edited by hand, brought back to ones that mean something.</summary>
    public MagicLookSettings Normalize()
    {
        if (!Enum.IsDefined(With)) With = MagicLookWith.Hde;
        Key ??= "Space";
        return this;
    }
}

/// <summary>
/// Magic look: HDE's preview of a file or folder without opening it (<see cref="MagicLookWindow"/>).
/// The host gives it its settings before the modules start; a module with items to look at calls
/// <see cref="MagicLookWindow.Show"/>.
/// </summary>
public static class MagicLook
{
    private static volatile MagicLookSettings _settings = new();

    /// <summary>As they are now (also read by the keyboard hook's thread).</summary>
    public static MagicLookSettings Settings { get => _settings; set => _settings = value; }
}
