using Huma.Core.Native;

namespace Shell.Tests;

/// <summary>v0.34: the volume and media keys answered without Explorer.</summary>
public class MediaKeysTests
{
    [Theory]
    [InlineData(10, 0, MediaKeys.Key.VolumeUp)]
    [InlineData(9, 0x8000, MediaKeys.Key.VolumeDown)] // FAPPCOMMAND_KEY in the high bits
    [InlineData(8, 0x1000, MediaKeys.Key.VolumeMute)]
    [InlineData(14, 0, MediaKeys.Key.PlayPause)]
    [InlineData(11, 0, MediaKeys.Key.Next)]
    [InlineData(47, 0, MediaKeys.Key.Pause)]
    [InlineData(1, 0, MediaKeys.Key.None)] // browser back: not ours
    [InlineData(44, 0, MediaKeys.Key.None)]
    public void App_commands_are_read_from_the_shell_hook(int command, int device, MediaKeys.Key key) =>
        Assert.Equal(key, MediaKeys.Of((IntPtr)(((command | device) << 16) | 0x1234)));

    [Theory]
    [InlineData(0.50f, true, 0.52f)]
    [InlineData(0.50f, false, 0.48f)]
    [InlineData(0.511f, true, 0.52f)] // between steps: on to the next one
    [InlineData(0.511f, false, 0.50f)]
    [InlineData(0.99f, true, 1.00f)]
    [InlineData(0.01f, false, 0.00f)]
    [InlineData(1.00f, true, 1.00f)]
    [InlineData(0.00f, false, 0.00f)]
    public void Volume_moves_in_windows_steps(float level, bool up, float after) =>
        Assert.Equal(after, MediaKeys.Stepped(level, up), 3);
}
