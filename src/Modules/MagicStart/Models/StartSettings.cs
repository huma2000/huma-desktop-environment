namespace MagicStart.Models;

/// <summary>How the apps are ordered.</summary>
public enum StartOrder
{
    /// <summary>By name: an "All" heading, then a heading per letter.</summary>
    Alphabetical,
    /// <summary>The user's own order, arranged by dragging; new apps at the end.</summary>
    UserDefined,
}

/// <summary>How the apps are shown.</summary>
public enum StartView
{
    /// <summary>One app per row: its icon and name.</summary>
    List,
    /// <summary>Icons in rows that fill the width, names under them.</summary>
    Grid,
}

/// <summary>How Start opens.</summary>
public enum StartStyle
{
    /// <summary>As the theme's decor has it: a cascading menu with the BeOS and Classic decors, the full Start otherwise.</summary>
    Automatic,

    /// <summary>The full Start: apps, search, account and power.</summary>
    Full,

    /// <summary>A cascading menu, as the Deskbar's leaf menu.</summary>
    Cascading,
}

/// <summary>Where Start opens, next to its button (a dock's start button), away from the dock's edge.</summary>
public enum StartPlace
{
    /// <summary>Centred on the button.</summary>
    Center,
    /// <summary>To the button's left: their right sides line up (on a side dock, upwards).</summary>
    Left,
    /// <summary>To the button's right: their left sides line up (on a side dock, downwards).</summary>
    Right,
}

/// <summary>The Start menu's settings (start.json).</summary>
public sealed class StartSettings
{
    public StartOrder Order { get; set; } = StartOrder.Alphabetical;

    public StartView View { get; set; } = StartView.List;

    public StartStyle Style { get; set; }

    public StartPlace Place { get; set; } = StartPlace.Center;

    /// <summary>The Windows key pressed on its own opens HUMA's Start (otherwise Windows' own).</summary>
    public bool WindowsKey { get; set; } = true;

    /// <summary>Win+X (and a right-click on a dock's start button) opens HUMA's Win+X menu (otherwise Windows' own).</summary>
    public bool WinXMenu { get; set; } = true;

    /// <summary>A shortcut that opens it as well ("Ctrl+Alt+S"); null: none.</summary>
    public string? Hotkey { get; set; }

    /// <summary>
    /// Its search also shows the Command Palette's extensions' commands (PowerToys', and any
    /// installed), asked through HUMA's palette bridge; what's typed is passed to their fallback
    /// commands, as the palette itself does.
    /// </summary>
    public bool PaletteExtensions { get; set; } = true;

    /// <summary>Kept ready while closed (opens faster, takes some memory) instead of made each time.</summary>
    public bool KeepReady { get; set; }

    /// <summary>Its size, in percent of the usual one.</summary>
    public int SizePercent { get; set; } = 100;

    /// <summary>The user-defined order: apps by ID, folders as "folder:Name". What isn't here goes at the end.</summary>
    public List<string> UserOrder { get; set; } = new();

    /// <summary>The apps installed when it last looked (to tell new ones).</summary>
    public List<string> Known { get; set; } = new();

    /// <summary>Apps installed since, marked New until opened (or moved).</summary>
    public List<string> NewApps { get; set; } = new();

    /// <summary>How often each app was opened from Start (by ID): searches put the most opened first.</summary>
    public Dictionary<string, int> Launches { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
