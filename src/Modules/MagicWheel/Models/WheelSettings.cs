namespace MagicWheel.Models;

/// <summary>A mouse button that, held down, opens the magic wheel around the pointer.</summary>
public enum WheelButton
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

/// <summary>A mouse button that, clicked with keys held (<see cref="WheelSettings.ClickKeys"/>), opens the menu.</summary>
public enum WheelClick
{
    None,
    Left,
    Right,
    Middle,
    X1,
    X2,
}

/// <summary>A mouse gesture that opens the magic wheel: the pointer moved in a shape, no button held.</summary>
public enum WheelGesture
{
    None,
    /// <summary>A quick circle, either way round.</summary>
    Circle,
    /// <summary>A quick shake from side to side.</summary>
    Shake,
}

/// <summary>A game controller's button that opens the magic wheel (an Xbox-style controller, through XInput).</summary>
public enum WheelPadButton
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
public enum WheelItemKind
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
public sealed class WheelItem
{
    public WheelItemKind Kind { get; set; }

    /// <summary>Action slices: what choosing it does.</summary>
    public HumaAction? Action { get; set; }

    /// <summary>The name shown; null: the action's own, or the kind's.</summary>
    public string? Title { get; set; }

    /// <summary>Menu slices: their slices.</summary>
    public List<WheelItem>? Items { get; set; }

    public WheelItem Copy() => new()
    {
        Kind = Kind, Action = Action, Title = Title, Items = Items?.Select(i => i.Copy()).ToList(),
    };
}

/// <summary>A menu: the slices of its first ring, and the programs it's for.</summary>
public sealed class WheelMenu
{
    public string Name { get; set; } = "";

    /// <summary>
    /// Shown when one of these programs ("notepad.exe") has the window in front. Empty: the fallback
    /// menu, shown for every other program (the first such menu).
    /// </summary>
    public List<string> Programs { get; set; } = new();

    public List<WheelItem> Items { get; set; } = new();

    /// <summary>What clicking the middle does; null: closes the menu.</summary>
    public HumaAction? Center { get; set; }

    public WheelMenu Copy() => new()
    {
        Name = Name, Programs = new List<string>(Programs), Items = Items.Select(i => i.Copy()).ToList(), Center = Center,
    };
}

/// <summary>How often and when an action was run from the menu (for the Recent and Frequent slices).</summary>
public sealed class WheelUse
{
    public HumaAction Action { get; set; } = new();
    public int Count { get; set; }
    public DateTime Last { get; set; }
}

/// <summary>The magic wheel's settings (magicwheel.json).</summary>
public sealed class WheelSettings
{
    /// <summary>Held down, opens the menu (a quick click still does what it did). The middle one at first.</summary>
    public WheelButton Button { get; set; } = WheelButton.Middle;

    /// <summary>A mouse button that, clicked with <see cref="ClickKeys"/> held, opens it at the pointer. None at first.</summary>
    public WheelClick ClickButton { get; set; }

    /// <summary>The keys held for <see cref="ClickButton"/> ("Ctrl", "Ctrl+Alt"); never none, so plain clicks are never taken.</summary>
    public string ClickKeys { get; set; } = "Ctrl";

    /// <summary>The key combinations offered for clicking.</summary>
    public static readonly string[] KeyChoices = { "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift", "Win" };

    /// <summary>A mouse gesture (no button held) that opens it at the pointer. None at first.</summary>
    public WheelGesture Gesture { get; set; }

    /// <summary>
    /// Pen and touch: a press and hold (or a tap with the pen's button), which Windows turns into a
    /// right-click, opens the menu there instead; a tap then chooses. On at first (it takes that
    /// right-click from every program).
    /// </summary>
    public bool PenTouch { get; set; } = true;

    /// <summary>A game controller's button that opens the menu; a stick then points, A chooses, B goes back. None at first.</summary>
    public WheelPadButton Gamepad { get; set; }

    /// <summary>Something besides the shortcut opens the menu, so the mouse hook is needed.</summary>
    internal bool NeedsHook => Button != WheelButton.None || ClickButton != WheelClick.None || Gesture != WheelGesture.None || PenTouch;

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
    public List<WheelMenu> Menus { get; set; } = new();

    /// <summary>Actions run from the menu, for Recent and Frequent (only actions, nothing typed or copied).</summary>
    public List<WheelUse> Uses { get; set; } = new();

    /// <summary>The clipboard ring is kept (in memory only: copied text is never written to disk).</summary>
    public bool ClipboardRing { get; set; } = true;

    public const int MinSize = 180, MaxSize = 480;

    /// <summary>Kept within what works.</summary>
    public WheelSettings Normalize()
    {
        HoldMilliseconds = Math.Clamp(HoldMilliseconds, 80, 1000);
        Size = Math.Clamp(Size, MinSize, MaxSize);
        Rings = Math.Clamp(Rings, 1, 4);
        IconSize = Math.Clamp(IconSize, 16, 48);
        Opacity = Math.Clamp(Opacity, 40, 100);
        if (!Enum.IsDefined(Button)) Button = WheelButton.None;
        if (!Enum.IsDefined(ClickButton)) ClickButton = WheelClick.None;
        if (!Enum.IsDefined(Gesture)) Gesture = WheelGesture.None;
        if (!Enum.IsDefined(Gamepad)) Gamepad = WheelPadButton.None;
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
    public WheelMenu MenuFor(string? program)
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
        if (use is null) Uses.Add(use = new WheelUse { Action = action });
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
    public static WheelMenu Menu() => new()
    {
        Name = "",
        Items =
        {
            Keys("Ctrl+C", "WheelCopy"),
            Keys("Ctrl+V", "WheelPaste"),
            new WheelItem { Kind = WheelItemKind.Clipboard },
            new WheelItem { Kind = WheelItemKind.Window },
            new WheelItem { Kind = WheelItemKind.Desktops },
            Keys("Ctrl+Z", "WheelUndo"),
            Keys("Ctrl+X", "WheelCut"),
            new WheelItem { Kind = WheelItemKind.Recent },
            new WheelItem { Kind = WheelItemKind.Action, Action = new HumaAction { Kind = HumaActionKind.Open, Target = "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" }, Title = Loc.Get("WheelThisPc") },
        },
    };

    private static WheelItem Keys(string keys, string title) =>
        new() { Kind = WheelItemKind.Action, Action = new HumaAction { Kind = HumaActionKind.Keys, Target = keys }, Title = Loc.Get(title) };
}
