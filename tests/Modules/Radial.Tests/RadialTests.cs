using Radial.Models;
using Radial.Services;

namespace Radial.Tests;

/// <summary>Where the slices are: which one a point is on.</summary>
public class RadialGeometryTests
{
    [Theory]
    [InlineData(0, -10, 0)] // straight up
    [InlineData(10, 0, 90)] // right
    [InlineData(0, 10, 180)] // down
    [InlineData(-10, 0, 270)] // left
    public void Angles_start_straight_up_and_go_clockwise(double dx, double dy, double angle) =>
        Assert.Equal(angle, RadialGeometry.Angle(dx, dy), 6);

    [Fact]
    public void The_first_slice_is_centred_straight_up_and_the_rest_follow_clockwise()
    {
        var ring = RadialGeometry.FirstRing(8);
        Assert.Equal(0, ring.IndexAt(0));
        Assert.Equal(0, ring.IndexAt(350));
        Assert.Equal(0, ring.IndexAt(22));
        Assert.Equal(1, ring.IndexAt(23));
        Assert.Equal(2, ring.IndexAt(90));
        Assert.Equal(4, ring.IndexAt(180));
        Assert.Equal(7, ring.IndexAt(315));
        Assert.Equal(90, ring.CenterOf(2), 6);
    }

    [Fact]
    public void One_slice_takes_the_whole_ring_and_none_takes_nothing()
    {
        Assert.Equal(0, RadialGeometry.FirstRing(1).IndexAt(123));
        Assert.Null(RadialGeometry.FirstRing(0).IndexAt(0));
    }

    [Fact]
    public void A_submenus_ring_is_centred_on_its_slice_and_only_covers_its_own_slices()
    {
        var first = RadialGeometry.FirstRing(8); // 45° slices
        var child = RadialGeometry.ChildRing(first, 2, 3); // around 90°: 67.5 to 202.5... centred: 22.5 to 157.5
        Assert.Equal(45, child.Sweep, 6);
        Assert.Equal(90, child.CenterOf(1), 6);
        Assert.Equal(0, child.IndexAt(50));
        Assert.Equal(2, child.IndexAt(150));
        Assert.Null(child.IndexAt(270)); // the other side: no slice there
    }

    [Fact]
    public void A_long_submenu_never_goes_past_the_whole_circle_nor_gets_too_narrow()
    {
        var first = RadialGeometry.FirstRing(16); // 22.5° slices
        Assert.Equal(RadialGeometry.MinChildSweep, RadialGeometry.ChildRing(first, 0, 4).Sweep, 6);
        var many = RadialGeometry.ChildRing(first, 0, 20);
        Assert.Equal(18, many.Sweep, 6);
        Assert.NotNull(many.IndexAt(181));
    }

    [Theory]
    [InlineData(10, -1)]
    [InlineData(50, 0)]
    [InlineData(150, 1)]
    [InlineData(900, 1)] // past the last ring shown: the last (a flick)
    public void Distances_fall_in_rings(double distance, int ring) =>
        Assert.Equal(ring, RadialGeometry.RingAt(distance, 45, 95, 2));
}

/// <summary>Which menu shows, and what the menu remembers.</summary>
public class RadialSettingsTests
{
    [Fact]
    public void A_new_user_has_a_menu_for_every_program_and_nothing_opens_it_yet()
    {
        var s = new RadialSettings().Normalize();
        Assert.Equal(RadialButton.None, s.Button);
        Assert.Null(s.Hotkey);
        Assert.Single(s.Menus);
        Assert.Empty(s.Menus[0].Programs);
        Assert.NotEmpty(s.Menus[0].Items);
    }

    [Fact]
    public void A_programs_own_menu_is_shown_for_it_and_the_fallback_for_the_rest()
    {
        var notepad = new RadialMenu { Programs = { "notepad.exe" } };
        var s = new RadialSettings { Menus = { notepad } }.Normalize();
        Assert.Same(notepad, s.MenuFor("NOTEPAD.EXE"));
        Assert.NotSame(notepad, s.MenuFor("other.exe"));
        Assert.Empty(s.MenuFor(null).Programs);
    }

    [Fact]
    public void Odd_values_are_brought_back_within_what_works()
    {
        var s = new RadialSettings { Size = 5000, Rings = 0, IconSize = 2, Opacity = 1, HoldMilliseconds = 5, Button = (RadialButton)99 }.Normalize();
        Assert.Equal(RadialSettings.MaxSize, s.Size);
        Assert.Equal(1, s.Rings);
        Assert.Equal(16, s.IconSize);
        Assert.Equal(40, s.Opacity);
        Assert.Equal(80, s.HoldMilliseconds);
        Assert.Equal(RadialButton.None, s.Button);
    }

    [Fact]
    public void Recent_is_newest_first_and_frequent_most_used_first()
    {
        var s = new RadialSettings();
        var a = new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+C" };
        var b = new HumaAction { Kind = HumaActionKind.Open, Target = @"C:\x" };
        var t = new DateTime(2026, 12, 10, 12, 0, 0);
        s.Used(a, t);
        s.Used(a, t.AddMinutes(1));
        s.Used(b, t.AddMinutes(2));
        Assert.Equal(new[] { b, a }, s.Recent(5));
        Assert.Equal(new[] { a, b }, s.Frequent(5));
        Assert.Equal(2, s.Uses.Count); // the same action is counted, not added again
    }

    [Fact]
    public void Past_a_hundred_the_least_used_is_let_go()
    {
        var s = new RadialSettings();
        var t = new DateTime(2026, 12, 10);
        var kept = new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+V" };
        s.Used(kept, t);
        s.Used(kept, t);
        for (var i = 0; i < 120; i++) s.Used(new HumaAction { Kind = HumaActionKind.Open, Target = $"C:\\{i}" }, t.AddSeconds(i));
        Assert.Equal(100, s.Uses.Count);
        Assert.Contains(s.Uses, u => u.Action == kept);
    }
}

/// <summary>radial.json and shared menu files.</summary>
public class RadialStoreTests
{
    [Fact]
    public void Settings_survive_the_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-radial-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RadialStore(folder);
            var s = new RadialSettings { Button = RadialButton.Middle, Hotkey = "Ctrl+Alt+Space", Size = 300 }.Normalize();
            s.Menus[0].Items.Add(new RadialItem
            {
                Kind = RadialItemKind.Menu, Title = "Tools",
                Items = new() { new RadialItem { Kind = RadialItemKind.Action, Action = new HumaAction { Kind = HumaActionKind.Run, Target = "notepad.exe" } } },
            });
            store.Save(s);
            var back = store.Load();
            Assert.Equal(RadialButton.Middle, back.Button);
            Assert.Equal("Ctrl+Alt+Space", back.Hotkey);
            Assert.Equal(300, back.Size);
            var tools = back.Menus[0].Items[^1];
            Assert.Equal("Tools", tools.Title);
            Assert.Equal("notepad.exe", tools.Items![0].Action!.Target);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_damaged_file_is_kept_aside_and_the_defaults_used()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-radial-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "radial.json"), "{ not json");
            var s = new RadialStore(folder).Load();
            Assert.Single(s.Menus);
            Assert.Single(Directory.GetFiles(folder, "radial.broken*.json"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Menus_go_out_to_a_file_and_back_without_usage()
    {
        var menus = new List<RadialMenu> { Defaults.Menu(), new() { Name = "Paint", Programs = { "mspaint.exe" } } };
        var back = RadialStore.Import(RadialStore.Export(menus));
        Assert.NotNull(back);
        Assert.Equal(2, back!.Count);
        Assert.Equal("mspaint.exe", back[1].Programs[0]);
        Assert.Equal(menus[0].Items.Count, back[0].Items.Count);
        Assert.DoesNotContain("Uses", RadialStore.Export(menus));
    }

    [Theory]
    [InlineData("{ \"Menus\": [] }")]
    [InlineData("{ \"Format\": \"something else\", \"Menus\": [ {} ] }")]
    [InlineData("not json")]
    public void What_isnt_a_menu_file_is_refused(string text) => Assert.Null(RadialStore.Import(text));
}

/// <summary>How slices look and what the built-in ones hold.</summary>
public class SliceTests
{
    [Theory]
    [InlineData("Ctrl+C", "\uE8C8")]
    [InlineData("ctrl + v", "\uE77F")]
    [InlineData("Ctrl+Shift+Q", "\uE765")]
    public void Keys_get_a_glyph_for_what_they_do(string keys, string glyph) =>
        Assert.Equal(glyph, SliceMaker.GlyphOf(new HumaAction { Kind = HumaActionKind.Keys, Target = keys }));

    [Fact]
    public void Files_take_their_own_icon_and_addresses_a_globe()
    {
        Assert.Null(SliceMaker.GlyphOf(new HumaAction { Kind = HumaActionKind.Open, Target = @"C:\Windows" }));
        Assert.Equal("\uE774", SliceMaker.GlyphOf(new HumaAction { Kind = HumaActionKind.Open, Target = "https://example.com" }));
    }

    [Fact]
    public void Recent_with_nothing_run_yet_says_so_and_a_submenu_holds_its_items()
    {
        var s = new RadialSettings();
        var maker = new SliceMaker(s, () => null);
        var recent = maker.Make(new RadialItem { Kind = RadialItemKind.Recent });
        Assert.Single(recent.Children!());
        Assert.Null(recent.Children!()[0].Run);
        var menu = maker.Make(new RadialItem { Kind = RadialItemKind.Menu, Items = new() { new RadialItem { Action = new HumaAction { Kind = HumaActionKind.Keys, Target = "Ctrl+Z" } } } });
        Assert.Single(menu.Children!());
        Assert.NotNull(menu.Children!()[0].Run);
    }

    [Fact]
    public void The_window_slice_offers_every_window_action()
    {
        var window = new SliceMaker(new RadialSettings(), () => null).Make(new RadialItem { Kind = RadialItemKind.Window });
        Assert.Equal(WindowActions.All.Length, window.Children!().Count);
        Assert.All(window.Children!(), c => Assert.Null(c.Used)); // window actions aren't counted as recent
    }

    [Theory]
    [InlineData("short", "short")]
    [InlineData("  first line\nsecond", "first line")]
    [InlineData("a very long line of copied text that goes on", "a very long line of copied…")]
    public void Copied_texts_show_their_first_line_short(string text, string title) => Assert.Equal(title, ClipboardRing.Title(text));
}

/// <summary>Opening with keys held and a click, and the desktops slice.</summary>
public class RadialClickAndDesktopsTests
{
    [Theory]
    [InlineData("Ctrl", 1)]
    [InlineData("Ctrl+Alt", 3)]
    [InlineData("Alt+Shift", 6)]
    [InlineData("Win", 8)]
    [InlineData("", 0)]
    public void Keys_held_for_the_click_read_as_bits(string text, int bits) => Assert.Equal(bits, RadialMouseHook.KeysOf(text));

    [Fact]
    public void The_click_is_off_at_first_and_its_keys_are_never_none()
    {
        var s = new RadialSettings().Normalize();
        Assert.Equal(RadialClick.None, s.ClickButton);
        Assert.Equal("Ctrl", new RadialSettings { ClickKeys = "" }.Normalize().ClickKeys);
        Assert.Equal("Ctrl+Alt", new RadialSettings { ClickKeys = "Ctrl+Alt" }.Normalize().ClickKeys);
    }

    [Fact]
    public void The_desktops_slice_always_offers_a_new_desktop_and_is_in_the_first_menu()
    {
        var slice = new SliceMaker(new RadialSettings(), () => null).Make(new RadialItem { Kind = RadialItemKind.Desktops });
        Assert.True(slice.HasChildren);
        Assert.Contains(slice.Children!(), c => c.Glyph == "" && c.Run is not null);
        Assert.Contains(Defaults.Menu().Items, i => i.Kind == RadialItemKind.Desktops);
    }

    [Fact]
    public void Window_actions_include_moving_between_desktops()
    {
        Assert.Contains(WindowActions.All, a => a.Id == WindowActions.Prefix + "desktopnext");
        Assert.Contains(WindowActions.All, a => a.Id == WindowActions.Prefix + "desktopprevious");
    }
}

/// <summary>Mouse gestures: quick, clear shapes only.</summary>
public class GestureTests
{
    private static GestureRecognizer Watching(RadialGesture gesture) => new() { Watching = gesture };

    /// <summary>A circle of <paramref name="radius"/> drawn in <paramref name="ms"/>, from straight up, <paramref name="turns"/> times round.</summary>
    private static bool DrawCircle(GestureRecognizer g, double radius, int ms, double turns = 1.05, bool clockwise = true, double squash = 1)
    {
        var steps = 40;
        var found = false;
        for (var i = 0; i <= steps; i++)
        {
            var a = 2 * Math.PI * turns * i / steps * (clockwise ? 1 : -1);
            found |= g.Add(500 + radius * Math.Sin(a), 500 - radius * Math.Cos(a) * squash, 10_000 + ms * i / steps);
        }
        return found;
    }

    [Theory]
    [InlineData(40, 500, true)]
    [InlineData(120, 700, false)]
    public void A_quick_circle_either_way_round_opens_it(double radius, int ms, bool clockwise) =>
        Assert.True(DrawCircle(Watching(RadialGesture.Circle), radius, ms, clockwise: clockwise));

    [Fact]
    public void A_slow_or_tiny_or_half_circle_or_a_flat_loop_doesnt()
    {
        Assert.False(DrawCircle(Watching(RadialGesture.Circle), 60, 3000));
        Assert.False(DrawCircle(Watching(RadialGesture.Circle), 12, 400));
        Assert.False(DrawCircle(Watching(RadialGesture.Circle), 60, 400, turns: 0.5));
        Assert.False(DrawCircle(Watching(RadialGesture.Circle), 100, 500, squash: 0.2));
    }

    [Fact]
    public void Ordinary_pointing_never_adds_up_to_a_gesture()
    {
        var circle = Watching(RadialGesture.Circle);
        var shake = Watching(RadialGesture.Shake);
        var found = false;
        var t = 0L;
        // Straight moves, a corner, back across the screen: what pointing looks like.
        foreach (var (x, y) in new[] { (0, 0), (300, 0), (300, 200), (0, 200), (100, 50), (800, 600) })
            for (var i = 0; i < 20; i++)
            {
                t += 15;
                found |= circle.Add(x + i * 5, y + i * 3, t) | shake.Add(x + i * 5, y + i * 3, t);
            }
        Assert.False(found);
    }

    [Fact]
    public void A_quick_shake_opens_it_but_a_slow_one_or_an_up_and_down_doesnt()
    {
        bool Shake(int strokeMs, bool vertical, int width = 80)
        {
            var g = Watching(RadialGesture.Shake);
            var found = false;
            var t = 0L;
            for (var stroke = 0; stroke < 6; stroke++)
                for (var i = 1; i <= 5; i++)
                {
                    t += strokeMs / 5;
                    var along = (stroke % 2 == 0 ? i : 5 - i) * width / 5.0;
                    found |= vertical ? g.Add(400, 300 + along, t) : g.Add(400 + along, 300, t);
                }
            return found;
        }
        Assert.True(Shake(90, vertical: false));
        Assert.False(Shake(400, vertical: false));
        Assert.False(Shake(90, vertical: true));
        Assert.False(Shake(90, vertical: false, width: 15));
    }

    [Fact]
    public void Nothing_is_watched_when_no_gesture_is_chosen() => Assert.False(DrawCircle(Watching(RadialGesture.None), 60, 500));
}
