using MagicWheel.Models;
using MagicWheel.Services;

namespace MagicWheel.Tests;

/// <summary>v0.33: the magic wheel from a pen, touch or a game controller.</summary>
public class PenPadTests
{
    [Theory]
    [InlineData(0xFF515700u, true)]  // a pen
    [InlineData(0xFF515780u, true)]  // touch
    [InlineData(0x48554D41u, false)] // HUMA's own replayed click
    [InlineData(0u, false)]          // the mouse
    public void Tells_pen_and_touch_from_the_mouse(uint extra, bool penOrTouch) =>
        Assert.Equal(penOrTouch, WheelMouseHook.FromPenOrTouch(new IntPtr(extra)));

    [Fact]
    public void A_button_counts_once_as_it_goes_down()
    {
        Assert.True(Gamepad.Pressed(0, Gamepad.ButtonA, Gamepad.ButtonA));
        Assert.False(Gamepad.Pressed(Gamepad.ButtonA, Gamepad.ButtonA, Gamepad.ButtonA)); // held
        Assert.False(Gamepad.Pressed(Gamepad.ButtonA, 0, Gamepad.ButtonA));
        Assert.False(Gamepad.Pressed(0, Gamepad.ButtonA, 0)); // no opening button chosen
        Assert.Equal(Gamepad.ButtonView, Gamepad.MaskOf(WheelPadButton.View));
        Assert.Equal((ushort)0, Gamepad.MaskOf(WheelPadButton.None));
    }

    [Fact]
    public void A_stick_points_where_it_is_pushed_furthest()
    {
        Assert.Null(Gamepad.Aim(3000, -2000, 0, 0)); // resting, not quite centred
        var up = Gamepad.Aim(0, 32767, 0, 0)!.Value;
        Assert.Equal(0, up.X, 3);
        Assert.Equal(-1, up.Y, 3); // up on the stick is up on the screen
        var right = Gamepad.Aim(5000, 0, 32767, 0)!.Value; // the right stick is pushed further
        Assert.Equal(1, right.X, 3);
        var diagonal = Gamepad.Aim(-32768, -32768, 0, 0)!.Value;
        Assert.Equal(1, diagonal.X * diagonal.X + diagonal.Y * diagonal.Y, 3);
        Assert.True(diagonal.X < 0 && diagonal.Y > 0);
    }

    [Fact]
    public void Pen_and_touch_need_the_hook_and_start_off()
    {
        var settings = new WheelSettings().Normalize();
        Assert.False(settings.PenTouch);
        Assert.Equal(WheelPadButton.None, settings.Gamepad);
        Assert.False(settings.NeedsHook);
        settings.PenTouch = true;
        Assert.True(settings.NeedsHook);
        settings.Gamepad = (WheelPadButton)99;
        Assert.Equal(WheelPadButton.None, settings.Normalize().Gamepad);
    }
}
