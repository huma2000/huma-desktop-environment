using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>v0.34: the buttons programs put under their window's preview, read as the spike found them.</summary>
public class ThumbButtonTests
{
    private static byte[] Block(params (uint Mask, uint Id, int Icon, string Tip, uint Flags)[] buttons)
    {
        var data = new byte[4 + buttons.Length * TaskbarReports.ButtonSize];
        BitConverter.GetBytes(buttons.Length).CopyTo(data, 0);
        for (var i = 0; i < buttons.Length; i++)
        {
            var at = 4 + i * TaskbarReports.ButtonSize;
            BitConverter.GetBytes(buttons[i].Mask).CopyTo(data, at);
            BitConverter.GetBytes(buttons[i].Id).CopyTo(data, at + 4);
            BitConverter.GetBytes(buttons[i].Icon).CopyTo(data, at + 12);
            System.Text.Encoding.Unicode.GetBytes(buttons[i].Tip).CopyTo(data, at + 16);
            BitConverter.GetBytes(buttons[i].Flags).CopyTo(data, at + 16 + 520);
        }
        return data;
    }

    [Fact]
    public void Buttons_are_read_from_the_shared_block()
    {
        var raw = TaskbarReports.ReadButtons(Block((0xE, 100, 0x1234, "Previous", 0), (0xE, 101, 0x1236, "Play", 0x2)))!;
        Assert.Equal(2, raw.Count);
        Assert.Equal((0xEu, 100u, (IntPtr)0x1234, "Previous", 0u), (raw[0].Mask, raw[0].Id, raw[0].Icon, raw[0].Tip, raw[0].Flags));
        Assert.Equal(("Play", 2u), (raw[1].Tip, raw[1].Flags));
    }

    [Fact]
    public void Blocks_that_lie_about_their_count_are_refused()
    {
        var data = Block((0xE, 1, 0, "a", 0));
        BitConverter.GetBytes(3).CopyTo(data, 0); // says three, holds one
        Assert.Null(TaskbarReports.ReadButtons(data));
        BitConverter.GetBytes(8).CopyTo(data, 0); // more than Windows allows
        Assert.Null(TaskbarReports.ReadButtons(data));
        Assert.Null(TaskbarReports.ReadButtons(new byte[2]));
    }

    [Fact]
    public void Updates_change_only_what_their_mask_names()
    {
        var added = TaskbarReports.Merge([], TaskbarReports.ReadButtons(Block((0xE, 1, 0, "Play", 0), (0xE, 2, 0, "Next", 0)))!, adding: true, _ => null);
        Assert.Equal(["Play", "Next"], added.Select(b => b.Tip));
        // A player turning Play into Pause: the tip only (THB_TOOLTIP); then Next disabled (THB_FLAGS).
        var updated = TaskbarReports.Merge(added, TaskbarReports.ReadButtons(Block((0x4, 1, 0, "Pause", 0), (0x8, 2, 0, "ignored", 0x1)))!, adding: false, _ => null);
        Assert.Equal("Pause", updated[0].Tip);
        Assert.Equal(("Next", true), (updated[1].Tip, updated[1].Disabled));
        // A button that wasn't added is ignored.
        Assert.Equal(2, TaskbarReports.Merge(updated, TaskbarReports.ReadButtons(Block((0xE, 9, 0, "x", 0)))!, adding: false, _ => null).Count);
    }
}
