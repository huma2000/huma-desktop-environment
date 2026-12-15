namespace Gestures.Models;

/// <summary>When HDE answers the touchpad's three- and four-finger gestures.</summary>
public enum TouchpadUse
{
    /// <summary>Only with HDE as the shell: beside Explorer, Windows does them itself.</summary>
    AsShell,
    /// <summary>Always (Windows' own should then be set to "Nothing", or both act).</summary>
    Always,
    Off,
}

/// <summary>What the fingers did.</summary>
public enum TouchMotion { Up, Down, Left, Right, Tap }

/// <summary>What starts a mouse gesture.</summary>
public enum MouseTrigger
{
    /// <summary>Keys held down (<see cref="GestureSettings.MouseKeys"/>) while the mouse moves.</summary>
    Keys,
    /// <summary>The right button held while drawing; a plain right-click still clicks.</summary>
    Right,
    /// <summary>The middle button (the wheel) held while drawing.</summary>
    Middle,
}

/// <summary>A touchpad gesture and what it does (no action: nothing).</summary>
public sealed class TouchpadBinding
{
    public int Fingers { get; set; } = 3;
    public TouchMotion Motion { get; set; }
    public HumaAction? Action { get; set; }
}

/// <summary>A sign drawn with the mouse ("DR": down, then right) and what it does.</summary>
public sealed class MouseBinding
{
    /// <summary>The strokes in order: U, D, L and R.</summary>
    public string Strokes { get; set; } = "";
    public HumaAction? Action { get; set; }
}

/// <summary>The module's settings (gestures.json).</summary>
public sealed class GestureSettings
{
    public TouchpadUse Touchpad { get; set; } = TouchpadUse.AsShell;
    public List<TouchpadBinding> TouchpadGestures { get; set; } = new();

    /// <summary>Mouse gestures are off until turned on.</summary>
    public bool MouseOn { get; set; }
    public MouseTrigger MouseTrigger { get; set; } = MouseTrigger.Keys;
    /// <summary>The keys held while drawing (<see cref="MouseTrigger.Keys"/>): Ctrl, Alt, Shift and Win.</summary>
    public string MouseKeys { get; set; } = "Ctrl+Alt";
    /// <summary>The sign is drawn on the screen while it's made, with what it will do.</summary>
    public bool ShowTrail { get; set; } = true;
    public List<MouseBinding> MouseGestures { get; set; } = new();

    /// <summary>Fills what an older or a damaged file left out; the first time, the usual gestures.</summary>
    public GestureSettings Normalize()
    {
        TouchpadGestures ??= new();
        MouseGestures ??= new();
        MouseKeys ??= "";
        TouchpadGestures.RemoveAll(b => b is null || b.Fingers is not (3 or 4));
        MouseGestures.RemoveAll(b => b is null || !StrokesValid(b.Strokes));
        foreach (var fingers in new[] { 3, 4 })
            foreach (var motion in Enum.GetValues<TouchMotion>())
                if (!TouchpadGestures.Any(b => b.Fingers == fingers && b.Motion == motion))
                    TouchpadGestures.Add(new TouchpadBinding { Fingers = fingers, Motion = motion, Action = DefaultTouch(fingers, motion) });
        TouchpadGestures.Sort((a, b) => a.Fingers != b.Fingers ? a.Fingers - b.Fingers : a.Motion - b.Motion);
        if (!Seeded)
        {
            Seeded = true;
            if (MouseGestures.Count == 0) MouseGestures.AddRange(DefaultMouse());
        }
        return this;
    }

    /// <summary>Set once the first signs were put in, so a list emptied by the user stays empty.</summary>
    public bool Seeded { get; set; }

    /// <summary>Strokes made only of U, D, L and R, never the same twice in a row, at most <see cref="Services.StrokeRecognizer.MaxStrokes"/>.</summary>
    public static bool StrokesValid(string? strokes)
    {
        if (string.IsNullOrEmpty(strokes) || strokes.Length > Services.StrokeRecognizer.MaxStrokes) return false;
        for (var i = 0; i < strokes.Length; i++)
            if (strokes[i] is not ('U' or 'D' or 'L' or 'R') || (i > 0 && strokes[i] == strokes[i - 1])) return false;
        return true;
    }

    internal static HumaAction Command(string id) => new() { Kind = HumaActionKind.Command, Target = id };
    internal static HumaAction Keys(string keys) => new() { Kind = HumaActionKind.Keys, Target = keys };

    /// <summary>As Windows has them: three fingers for windows, four for desktops; taps for search and notifications.</summary>
    internal static HumaAction? DefaultTouch(int fingers, TouchMotion motion) => (fingers, motion) switch
    {
        (_, TouchMotion.Up) => Command(Services.GestureCommands.Overview),
        (_, TouchMotion.Down) => Command(Services.GestureCommands.ShowDesktop),
        (3, TouchMotion.Left or TouchMotion.Right) => Command(Services.GestureCommands.LastWindow),
        (4, TouchMotion.Left) => Command(Services.GestureCommands.NextDesktop),
        (4, TouchMotion.Right) => Command(Services.GestureCommands.PreviousDesktop),
        (3, TouchMotion.Tap) => Command("start.search"),
        (4, TouchMotion.Tap) => Command(ShellPanels.NotificationsCommand),
        _ => null,
    };

    /// <summary>A few signs to start from.</summary>
    internal static IEnumerable<MouseBinding> DefaultMouse() =>
    [
        new() { Strokes = "U", Action = Command(Services.GestureCommands.Maximize) },
        new() { Strokes = "D", Action = Command(Services.GestureCommands.Minimize) },
        new() { Strokes = "L", Action = Keys("Alt+Left") },
        new() { Strokes = "R", Action = Keys("Alt+Right") },
        new() { Strokes = "UD", Action = Command(Services.GestureCommands.Overview) },
        new() { Strokes = "DU", Action = Command(Services.GestureCommands.ShowDesktop) },
        new() { Strokes = "RL", Action = Command(Services.GestureCommands.LastWindow) },
        new() { Strokes = "DR", Action = Command(Services.GestureCommands.NextDesktop) },
        new() { Strokes = "DL", Action = Command(Services.GestureCommands.PreviousDesktop) },
    ];
}
