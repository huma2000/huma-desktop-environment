using System.Windows.Threading;
using Gestures.Models;
using Gestures.Services;

namespace Gestures.Tests;

public class StrokeRecognizerTests
{
    private static string? Draw(params (double X, double Y)[] corners)
    {
        var strokes = new StrokeRecognizer();
        for (var i = 0; i < corners.Length; i++)
        {
            if (i == 0)
            {
                strokes.Add(corners[0].X, corners[0].Y);
                continue;
            }
            // The path between corners in small steps, as the mouse reports it.
            var (fx, fy) = corners[i - 1];
            var (tx, ty) = corners[i];
            for (var t = 1; t <= 20; t++) strokes.Add(fx + (tx - fx) * t / 20, fy + (ty - fy) * t / 20);
        }
        return strokes.Strokes;
    }

    [Fact]
    public void A_straight_line_is_one_stroke() => Assert.Equal("D", Draw((100, 100), (104, 300)));

    [Fact]
    public void Corners_make_strokes_in_order()
    {
        Assert.Equal("DR", Draw((100, 100), (100, 300), (300, 300)));
        Assert.Equal("UD", Draw((100, 300), (100, 100), (100, 300)));
        Assert.Equal("RDL", Draw((0, 0), (200, 0), (200, 200), (0, 200)));
    }

    [Fact]
    public void A_wobble_on_the_way_is_left_out() =>
        Assert.Equal("R", Draw((0, 0), (150, 0), (150, 12), (300, 12)));

    [Fact]
    public void Too_small_a_move_is_no_stroke() => Assert.Equal("", Draw((0, 0), (10, 4)));

    [Fact]
    public void Too_many_strokes_is_no_sign() =>
        Assert.Null(Draw((0, 0), (100, 0), (100, 100), (0, 100), (0, 200), (100, 200), (100, 300), (0, 300), (0, 400)));

    [Fact]
    public void The_screen_scale_makes_the_sign_bigger()
    {
        var strokes = new StrokeRecognizer(scale: 3);
        for (var x = 0; x <= 60; x += 5) strokes.Add(x, 0); // 60 px: a stroke at 100 %, too small at 300 %
        Assert.Equal("", strokes.Strokes);
    }

    [Fact]
    public void Arrows() => Assert.Equal("↓→↑←", StrokeRecognizer.Arrows("DRUL"));
}

public class TouchpadRecognizerTests
{
    private static TouchpadRecognizer.Contact[] Fingers(int count, double x, double y) =>
        Enumerable.Range(0, count).Select(i => new TouchpadRecognizer.Contact(i, x + i * 0.1, y)).ToArray();

    /// <summary>The fingers land at (x, y), move by (dx, dy) in steps, and lift: every gesture seen.</summary>
    private static List<(int, TouchMotion)> Swipe(int count, double dx, double dy, int stepMs = 10, int steps = 10)
    {
        var recognizer = new TouchpadRecognizer();
        var seen = new List<(int, TouchMotion)>();
        long ms = 1000;
        void Frame(TouchpadRecognizer.Contact[] contacts)
        {
            if (recognizer.Frame(contacts, ms) is { } g) seen.Add(g);
            ms += stepMs;
        }
        Frame(Fingers(count, 0.3, 0.5));
        for (var i = 1; i <= steps; i++) Frame(Fingers(count, 0.3 + dx * i / steps, 0.5 + dy * i / steps));
        Frame([]);
        return seen;
    }

    [Fact]
    public void Three_fingers_up() => Assert.Equal([(3, TouchMotion.Up)], Swipe(3, 0, -0.3));

    [Fact]
    public void Four_fingers_left_and_right()
    {
        Assert.Equal([(4, TouchMotion.Left)], Swipe(4, -0.3, 0.02));
        Assert.Equal([(4, TouchMotion.Right)], Swipe(4, 0.3, -0.02));
    }

    [Fact]
    public void Once_per_touch_however_far() => Assert.Single(Swipe(3, 0, 0.6, steps: 30));

    [Fact]
    public void Two_fingers_are_scrolling_not_a_gesture() => Assert.Empty(Swipe(2, 0, -0.4));

    [Fact]
    public void A_quick_touch_without_moving_is_a_tap()
    {
        Assert.Equal([(3, TouchMotion.Tap)], Swipe(3, 0, 0, steps: 5));
        Assert.Empty(Swipe(3, 0, 0, stepMs: 100, steps: 5)); // held too long
    }

    [Fact]
    public void A_finger_landing_late_still_counts()
    {
        var recognizer = new TouchpadRecognizer();
        Assert.Null(recognizer.Frame(Fingers(3, 0.3, 0.5), 0));
        Assert.Null(recognizer.Frame(Fingers(4, 0.3, 0.5), 40));
        Assert.Equal((4, TouchMotion.Down), recognizer.Frame(Fingers(4, 0.3, 0.7), 80));
    }

    [Fact]
    public void Five_fingers_count_as_four() => Assert.Equal([(4, TouchMotion.Up)], Swipe(5, 0, -0.3));
}

public class GestureSettingsTests
{
    [Fact]
    public void Every_touchpad_gesture_is_there_once_with_windows_like_defaults()
    {
        var settings = new GestureSettings().Normalize();
        Assert.Equal(10, settings.TouchpadGestures.Count);
        Assert.Equal(GestureCommands.Overview, settings.TouchpadGestures.Single(b => b.Fingers == 3 && b.Motion == TouchMotion.Up).Action?.Target);
        Assert.Equal(GestureCommands.NextDesktop, settings.TouchpadGestures.Single(b => b.Fingers == 4 && b.Motion == TouchMotion.Left).Action?.Target);
        Assert.Equal(TouchpadUse.AsShell, settings.Touchpad);
        Assert.False(settings.MouseOn);
        Assert.Equal("Ctrl+Alt", settings.MouseKeys);
    }

    [Fact]
    public void The_usual_signs_are_put_in_once()
    {
        var settings = new GestureSettings().Normalize();
        Assert.NotEmpty(settings.MouseGestures);
        settings.MouseGestures.Clear();
        Assert.Empty(settings.Normalize().MouseGestures);
    }

    [Theory]
    [InlineData("DR", true)]
    [InlineData("UDUDUD", true)]
    [InlineData("UDUDUDU", false)]
    [InlineData("DD", false)]
    [InlineData("DX", false)]
    [InlineData("", false)]
    public void Strokes_valid(string strokes, bool valid) => Assert.Equal(valid, GestureSettings.StrokesValid(strokes));

    [Fact]
    public void Broken_signs_and_finger_counts_are_dropped()
    {
        var settings = new GestureSettings
        {
            Seeded = true,
            MouseGestures = { new MouseBinding { Strokes = "DD" }, new MouseBinding { Strokes = "L" } },
            TouchpadGestures = { new TouchpadBinding { Fingers = 2, Motion = TouchMotion.Up } },
        }.Normalize();
        Assert.Equal("L", Assert.Single(settings.MouseGestures).Strokes);
        Assert.DoesNotContain(settings.TouchpadGestures, b => b.Fingers == 2);
    }

    [Theory]
    [InlineData("Ctrl+Alt", 3)]
    [InlineData("win", 8)]
    [InlineData("Ctrl+Shift+Win", 13)]
    [InlineData("", 0)]
    [InlineData("Ctrl+Q", 0)]
    public void Keys_of(string text, int bits) => Assert.Equal(bits, MouseGestureHook.KeysOf(text));
}

public sealed class GestureStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "huma-gestures-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void Settings_come_back_as_saved()
    {
        var store = new GestureStore(_folder);
        var settings = store.Load();
        settings.MouseOn = true;
        settings.MouseKeys = "Ctrl+Win";
        settings.Touchpad = TouchpadUse.Always;
        settings.MouseGestures.Clear();
        settings.MouseGestures.Add(new MouseBinding { Strokes = "LU", Action = new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+W" } });
        store.Save(settings);

        var again = store.Load();
        Assert.True(again.MouseOn);
        Assert.Equal("Ctrl+Win", again.MouseKeys);
        Assert.Equal(TouchpadUse.Always, again.Touchpad);
        var sign = Assert.Single(again.MouseGestures); // emptied and one added: the usual ones don't come back
        Assert.Equal("LU", sign.Strokes);
        Assert.Equal("Ctrl+W", sign.Action?.Target);
    }

    [Fact]
    public void A_damaged_file_is_kept_aside()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "gestures.json"), "{ not json");
        var settings = new GestureStore(_folder).Load();
        Assert.Equal(10, settings.TouchpadGestures.Count);
        Assert.Single(Directory.GetFiles(_folder, "gestures.broken *.json"));
    }

    [Fact]
    public void Touchpad_gestures_wait_for_the_shell_unless_always()
    {
        var controller = new GestureController(new GestureStore(_folder), Dispatcher.CurrentDispatcher);
        Assert.Null(controller.ActionFor(3, TouchMotion.Up, explorerThere: true));
        Assert.NotNull(controller.ActionFor(3, TouchMotion.Up, explorerThere: false));
        controller.Settings.Touchpad = TouchpadUse.Always;
        Assert.NotNull(controller.ActionFor(3, TouchMotion.Up, explorerThere: true));
        controller.Settings.Touchpad = TouchpadUse.Off;
        Assert.Null(controller.ActionFor(3, TouchMotion.Up, explorerThere: false));
        Assert.Equal(GestureCommands.Maximize, controller.ActionFor("U")?.Target);
        Assert.Null(controller.ActionFor(""));
        Assert.Null(controller.ActionFor((string?)null));
    }
}

public class ScreenSpotsTests
{
    private static readonly (int, int, int, int) Screen = (0, 0, 1920, 1080);
    private static readonly (bool, bool, bool, bool) Open = (true, true, true, true);

    [Theory]
    [InlineData(0, 0, ScreenSpot.TopLeft)]
    [InlineData(1919, 0, ScreenSpot.TopRight)]
    [InlineData(1, 1079, ScreenSpot.BottomLeft)]
    [InlineData(1919, 1079, ScreenSpot.BottomRight)]
    [InlineData(900, 0, ScreenSpot.Top)]
    [InlineData(900, 1079, ScreenSpot.Bottom)]
    [InlineData(0, 500, ScreenSpot.Left)]
    [InlineData(1919, 500, ScreenSpot.Right)]
    public void Corners_and_edges(int x, int y, ScreenSpot spot) => Assert.Equal(spot, ScreenSpots.At(x, y, Screen, Open));

    [Fact]
    public void Near_a_corner_is_neither_and_inside_is_nothing()
    {
        Assert.Null(ScreenSpots.At(20, 0, Screen, Open)); // on the top edge, too near the corner to be the edge
        Assert.Null(ScreenSpots.At(500, 500, Screen, Open));
    }

    [Fact]
    public void Only_where_the_pointer_stops()
    {
        var screenToTheRight = (true, true, false, true);
        Assert.Null(ScreenSpots.At(1919, 500, Screen, screenToTheRight));
        Assert.Equal(ScreenSpot.Top, ScreenSpots.At(1900 - 100, 0, Screen, screenToTheRight));
        Assert.Null(ScreenSpots.At(1919, 0, Screen, screenToTheRight)); // no top-right corner there
    }

    [Fact]
    public void Corners_wait_less_than_edges()
    {
        var settings = new GestureSettings().Normalize();
        Assert.True(ScreenSpots.Due(ScreenSpot.TopLeft, 0, 150, settings));
        Assert.False(ScreenSpots.Due(ScreenSpot.Top, 0, 150, settings));
        Assert.True(ScreenSpots.Due(ScreenSpot.Top, 0, 600, settings));
    }

    [Fact]
    public void Every_corner_and_edge_once_doing_nothing_at_first()
    {
        var settings = new GestureSettings { Spots = { new SpotBinding { Spot = ScreenSpot.Top }, new SpotBinding { Spot = ScreenSpot.Top } } }.Normalize();
        Assert.Equal(8, settings.Spots.Count);
        Assert.All(settings.Spots, b => Assert.Null(b.Action));
        Assert.Equal(Enum.GetValues<ScreenSpot>(), settings.Spots.Select(b => b.Spot));
    }
}
