namespace Spells.Models;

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
    /// <summary>Keys held down (<see cref="SpellSettings.MouseKeys"/>) while the mouse moves.</summary>
    Keys,
    /// <summary>The right button held while drawing; a plain right-click still clicks.</summary>
    Right,
    /// <summary>The middle button (the wheel) held while drawing.</summary>
    Middle,
}

/// <summary>How the trail of a spell being cast looks.</summary>
public enum TrailStyle
{
    /// <summary>A plain line in the accent colour.</summary>
    Line,
    /// <summary>A bright line with a soft glow around it.</summary>
    Glow,
    /// <summary>Only the newest stretch, thick at the pointer and fading behind it.</summary>
    Comet,
    /// <summary>The colours of the rainbow along the path.</summary>
    Rainbow,
    /// <summary>A thin line throwing off sparks that fall and fade.</summary>
    Sparks,
    /// <summary>Bubbles rising from the path and fading.</summary>
    Bubbles,
    /// <summary>Twinkling stars scattered along the path.</summary>
    Stars,
}

/// <summary>A corner or an edge of a screen.</summary>
public enum ScreenSpot { TopLeft, TopRight, BottomLeft, BottomRight, Top, Bottom, Left, Right }

/// <summary>What pushing the pointer into a corner, or holding it at an edge, does (no action: nothing).</summary>
public sealed class SpotBinding
{
    public ScreenSpot Spot { get; set; }
    public HumaAction? Action { get; set; }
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

/// <summary>The module's settings (spells.json).</summary>
public sealed class SpellSettings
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
    /// <summary>How the trail looks.</summary>
    public TrailStyle Trail { get; set; } = TrailStyle.Line;
    public List<MouseBinding> MouseGestures { get; set; } = new();

    /// <summary>The screens' corners and edges, each once (none does anything at first).</summary>
    public List<SpotBinding> Spots { get; set; } = new();
    /// <summary>How long the pointer stays in a corner before it counts (a quick pass doesn't).</summary>
    public int CornerDelayMs { get; set; } = 150;
    /// <summary>How long the pointer is held at an edge before it counts.</summary>
    public int EdgeDelayMs { get; set; } = 600;
    /// <summary>Corners and edges work over a full-screen program too (a game, a video).</summary>
    public bool SpotsInFullScreen { get; set; }

    /// <summary>Fills what an older or a damaged file left out; the first time, the usual gestures.</summary>
    public SpellSettings Normalize()
    {
        TouchpadGestures ??= new();
        MouseGestures ??= new();
        MouseKeys ??= "";
        if (!Enum.IsDefined(Trail)) Trail = TrailStyle.Line;
        Spots ??= new();
        Spots.RemoveAll(b => b is null || !Enum.IsDefined(b.Spot));
        foreach (var spot in Enum.GetValues<ScreenSpot>())
            if (Spots.Count(b => b.Spot == spot) is var n && n == 0) Spots.Add(new SpotBinding { Spot = spot });
            else if (n > 1) Spots.RemoveAll(b => b.Spot == spot && b != Spots.First(f => f.Spot == spot));
        Spots.Sort((a, b) => a.Spot - b.Spot);
        CornerDelayMs = Math.Clamp(CornerDelayMs, 0, 3000);
        EdgeDelayMs = Math.Clamp(EdgeDelayMs, 100, 5000);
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
        (_, TouchMotion.Up) => Command(Services.SpellCommands.Overview),
        (_, TouchMotion.Down) => Command(Services.SpellCommands.ShowDesktop),
        (3, TouchMotion.Left or TouchMotion.Right) => Command(Services.SpellCommands.LastWindow),
        (4, TouchMotion.Left) => Command(Services.SpellCommands.NextDesktop),
        (4, TouchMotion.Right) => Command(Services.SpellCommands.PreviousDesktop),
        (3, TouchMotion.Tap) => Command("start.search"),
        (4, TouchMotion.Tap) => Command(ShellPanels.NotificationsCommand),
        _ => null,
    };

    /// <summary>A few signs to start from.</summary>
    internal static IEnumerable<MouseBinding> DefaultMouse() =>
    [
        new() { Strokes = "U", Action = Command(Services.SpellCommands.Maximize) },
        new() { Strokes = "D", Action = Command(Services.SpellCommands.Minimize) },
        new() { Strokes = "L", Action = Keys("Alt+Left") },
        new() { Strokes = "R", Action = Keys("Alt+Right") },
        new() { Strokes = "UD", Action = Command(Services.SpellCommands.Overview) },
        new() { Strokes = "DU", Action = Command(Services.SpellCommands.ShowDesktop) },
        new() { Strokes = "RL", Action = Command(Services.SpellCommands.LastWindow) },
        new() { Strokes = "DR", Action = Command(Services.SpellCommands.NextDesktop) },
        new() { Strokes = "DL", Action = Command(Services.SpellCommands.PreviousDesktop) },
    ];
}
