namespace Radial.Models;

/// <summary>A mouse button that, held down, opens the radial menu around the pointer.</summary>
public enum RadialButton
{
    /// <summary>None: only the shortcut or a command opens it.</summary>
    None,
    Middle,
    /// <summary>The first side button ("back").</summary>
    X1,
    /// <summary>The second side button ("forward").</summary>
    X2,
    /// <summary>The right button (a pen's barrel button usually comes as this).</summary>
    Right,
}

/// <summary>A mouse button that, clicked with keys held (<see cref="RadialSettings.ClickKeys"/>), opens the menu.</summary>
public enum RadialClick
{
    None,
    Left,
    Right,
    Middle,
    X1,
    X2,
}

/// <summary>A mouse gesture that opens the radial menu: the pointer moved in a shape, no button held.</summary>
public enum RadialGesture
{
    None,
    /// <summary>A quick circle, either way round.</summary>
    Circle,
    /// <summary>A quick shake from side to side.</summary>
    Shake,
}

/// <summary>A game controller's button that opens the radial menu (an Xbox-style controller, through XInput).</summary>
public enum RadialPadButton
{
    None,
    /// <summary>View (Back), the small button left of the middle.</summary>
    View,
    /// <summary>The left stick pressed in.</summary>
    LeftStick,
    /// <summary>The right stick pressed in.</summary>
    RightStick,
    Y,
}

/// <summary>What a slice is.</summary>
public enum RadialItemKind
{
    /// <summary>Runs its action.</summary>
    Action,
    /// <summary>Opens its own slices in the next ring.</summary>
    Menu,
    /// <summary>The actions run from the menu last, newest first.</summary>
    Recent,
    /// <summary>The actions run from the menu most often.</summary>
    Frequent,
    /// <summary>The last texts copied: choosing one pastes it.</summary>
    Clipboard,
    /// <summary>What can be done to the window the menu opened over.</summary>
    Window,
    /// <summary>The virtual desktops: choosing one takes the window the menu opened over there.</summary>
    Desktops,
}

/// <summary>A slice of the menu.</summary>
public sealed class RadialItem
{
    public RadialItemKind Kind { get; set; }

    /// <summary>Action slices: what choosing it does.</summary>
    public HumaAction? Action { get; set; }

    /// <summary>The name shown; null: the action's own, or the kind's.</summary>
    public string? Title { get; set; }

    /// <summary>Menu slices: their slices.</summary>
    public List<RadialItem>? Items { get; set; }

    public RadialItem Copy() => new()
    {
        Kind = Kind, Action = Action, Title = Title, Items = Items?.Select(i => i.Copy()).ToList(),
    };
}

/// <summary>A menu: the slices of its first ring, and the programs it's for.</summary>
public sealed class RadialMenu
{
    public string Name { get; set; } = "";

    /// <summary>
    /// Shown when one of these programs ("notepad.exe") has the window in front. Empty: the fallback
    /// menu, shown for every other program (the first such menu).
    /// </summary>
    public List<string> Programs { get; set; } = new();

    public List<RadialItem> Items { get; set; } = new();

    /// <summary>What clicking the middle does; null: closes the menu.</summary>
    public HumaAction? Center { get; set; }

    public RadialMenu Copy() => new()
    {
        Name = Name, Programs = new List<string>(Programs), Items = Items.Select(i => i.Copy()).ToList(), Center = Center,
    };
}

/// <summary>How often and when an action was run from the menu (for the Recent and Frequent slices).</summary>
public sealed class RadialUse
{
    public HumaAction Action { get; set; } = new();
    public int Count { get; set; }
    public DateTime Last { get; set; }
}

/// <summary>The radial menu's settings (radial.json).</summary>
public sealed class RadialSettings
{
    /// <summary>Held down, opens the menu. None at first: turning the module on changes nothing until chosen.</summary>
    public RadialButton Button { get; set; }

    /// <summary>A mouse button that, clicked with <see cref="ClickKeys"/> held, opens it at the pointer. None at first.</summary>
    public RadialClick ClickButton { get; set; }

    /// <summary>The keys held for <see cref="ClickButton"/> ("Ctrl", "Ctrl+Alt"); never none, so plain clicks are never taken.</summary>
    public string ClickKeys { get; set; } = "Ctrl";

    /// <summary>The key combinations offered for clicking.</summary>
    public static readonly string[] KeyChoices = { "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift", "Win" };

    /// <summary>A mouse gesture (no button held) that opens it at the pointer. None at first.</summary>
    public RadialGesture Gesture { get; set; }

    /// <summary>
    /// Pen and touch: a press and hold (or a tap with the pen's button), which Windows turns into a
    /// right-click, opens the menu there instead; a tap then chooses. Off at first (it takes that
    /// right-click from every program).
    /// </summary>
    public bool PenTouch { get; set; }

    /// <summary>A game controller's button that opens the menu; a stick then points, A chooses, B goes back. None at first.</summary>
    public RadialPadButton Gamepad { get; set; }

    /// <summary>Something besides the shortcut opens the menu, so the mouse hook is needed.</summary>
    internal bool NeedsHook => Button != RadialButton.None || ClickButton != RadialClick.None || Gesture != RadialGesture.None || PenTouch;

    /// <summary>The rings blurred behind (what's under them shows through, frosted).</summary>
    public bool Blur { get; set; }

    /// <summary>A shortcut that opens it at the pointer ("Ctrl+Alt+Space"); null: none.</summary>
    public string? Hotkey { get; set; }

    /// <summary>How long the button is held (milliseconds) before the menu shows; a shorter click is a normal click.</summary>
    public int HoldMilliseconds { get; set; } = 220;

    /// <summary>The first ring's diameter, in device-independent pixels.</summary>
    public int Size { get; set; } = 280;

    /// <summary>How many rings can be open at once (a submenu's ring outside its slice's).</summary>
    public int Rings { get; set; } = 3;

    /// <summary>The slices' icon size.</summary>
    public int IconSize { get; set; } = 24;

    /// <summary>Opacity of the rings, in percent.</summary>
    public int Opacity { get; set; } = 94;

    /// <summary>Slices show their names under their icons.</summary>
    public bool Labels { get; set; } = true;

    /// <summary>The menus: the fallback (no programs) and those for particular programs.</summary>
    public List<RadialMenu> Menus { get; set; } = new();

    /// <summary>Actions run from the menu, for Recent and Frequent (only actions, nothing typed or copied).</summary>
    public List<RadialUse> Uses { get; set; } = new();

    /// <summary>The clipboard ring is kept (in memory only: copied text is never written to disk).</summary>
    public bool ClipboardRing { get; set; } = true;

    public const int MinSize = 180, MaxSize = 480;

    /// <summary>Kept within what works.</summary>
    public RadialSettings Normalize()
    {
        HoldMilliseconds = Math.Clamp(HoldMilliseconds, 80, 1000);
        Size = Math.Clamp(Size, MinSize, MaxSize);
        Rings = Math.Clamp(Rings, 1, 4);
        IconSize = Math.Clamp(IconSize, 16, 48);
        Opacity = Math.Clamp(Opacity, 40, 100);
        if (!Enum.IsDefined(Button)) Button = RadialButton.None;
        if (!Enum.IsDefined(ClickButton)) ClickButton = RadialClick.None;
        if (!Enum.IsDefined(Gesture)) Gesture = RadialGesture.None;
        if (!Enum.IsDefined(Gamepad)) Gamepad = RadialPadButton.None;
        if (!KeyChoices.Contains(ClickKeys)) ClickKeys = "Ctrl";
        Menus ??= new();
        Uses ??= new();
        foreach (var menu in Menus)
        {
            menu.Programs ??= new();
            menu.Items ??= new();
            menu.Name ??= "";
        }
        if (!Menus.Any(m => m.Programs.Count == 0)) Menus.Insert(0, Defaults.Menu());
        return this;
    }

    /// <summary>The menu for a program ("notepad.exe"; null: unknown): its own, or the fallback.</summary>
    public RadialMenu MenuFor(string? program)
    {
        if (program is not null)
            foreach (var menu in Menus)
                if (menu.Programs.Any(p => string.Equals(p, program, StringComparison.OrdinalIgnoreCase)))
                    return menu;
        return Menus.FirstOrDefault(m => m.Programs.Count == 0) ?? Defaults.Menu();
    }

    /// <summary>Notes an action run from the menu; the oldest little-used ones are let go past 100.</summary>
    public void Used(HumaAction action, DateTime now)
    {
        var use = Uses.Find(u => u.Action == action);
        if (use is null) Uses.Add(use = new RadialUse { Action = action });
        use.Count++;
        use.Last = now;
        if (Uses.Count > 100)
            Uses.Remove(Uses.OrderBy(u => u.Count).ThenBy(u => u.Last).First());
    }

    public IEnumerable<HumaAction> Recent(int count) => Uses.OrderByDescending(u => u.Last).Take(count).Select(u => u.Action);

    public IEnumerable<HumaAction> Frequent(int count) => Uses.OrderByDescending(u => u.Count).ThenByDescending(u => u.Last).Take(count).Select(u => u.Action);
}

/// <summary>The menu a new user starts with.</summary>
public static class Defaults
{
    public static RadialMenu Menu() => new()
    {
        Name = "",
        Items =
        {
            Keys("Ctrl+C", "RadialCopy"),
            Keys("Ctrl+V", "RadialPaste"),
            new RadialItem { Kind = RadialItemKind.Clipboard },
            new RadialItem { Kind = RadialItemKind.Window },
            new RadialItem { Kind = RadialItemKind.Desktops },
            Keys("Ctrl+Z", "RadialUndo"),
            Keys("Ctrl+X", "RadialCut"),
            new RadialItem { Kind = RadialItemKind.Recent },
            new RadialItem { Kind = RadialItemKind.Action, Action = new HumaAction { Kind = HumaActionKind.Open, Target = "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" }, Title = Loc.Get("RadialThisPc") },
        },
    };

    private static RadialItem Keys(string keys, string title) =>
        new() { Kind = RadialItemKind.Action, Action = new HumaAction { Kind = HumaActionKind.Keys, Target = keys }, Title = Loc.Get(title) };
}
