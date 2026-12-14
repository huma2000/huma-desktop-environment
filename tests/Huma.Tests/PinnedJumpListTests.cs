using System.Text;
using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>v0.34: items pinned to an app's jump list, from the DestList stream of its automaticDestinations-ms file.</summary>
public class PinnedJumpListTests
{
    /// <summary>A DestList stream: the header, then each entry's fixed part, its path's length, the path (and 4 bytes on Windows 10).</summary>
    private static byte[] DestList(int version, params (int Entry, int Order, string Path)[] entries)
    {
        var (lengthAt, after) = version >= 3 ? (0x80, 4) : (0x70, 0);
        var data = new List<byte>();
        var header = new byte[32];
        BitConverter.GetBytes(version).CopyTo(header, 0);
        BitConverter.GetBytes(entries.Length).CopyTo(header, 4);
        BitConverter.GetBytes(entries.Count(e => e.Order >= 0)).CopyTo(header, 8);
        data.AddRange(header);
        foreach (var (entry, order, path) in entries)
        {
            var fixedPart = new byte[lengthAt + 2];
            BitConverter.GetBytes(entry).CopyTo(fixedPart, 0x58);
            BitConverter.GetBytes(order).CopyTo(fixedPart, 0x6C);
            BitConverter.GetBytes((ushort)path.Length).CopyTo(fixedPart, lengthAt);
            data.AddRange(fixedPart);
            data.AddRange(Encoding.Unicode.GetBytes(path));
            data.AddRange(new byte[after]);
        }
        return data.ToArray();
    }

    [Theory]
    [InlineData(4)] // Windows 10 and 11
    [InlineData(1)] // Windows 7 and 8
    public void Pinned_entries_come_in_their_pinned_order(int version)
    {
        var list = DestList(version, (1, -1, @"C:\a.txt"), (2, 1, @"C:\second.txt"), (0x1f, 0, @"C:\first, with a longer path.txt"), (4, -1, ""));
        Assert.Equal(new[] { 0x1f, 2 }, JumpLists.PinnedEntries(list));
    }

    [Fact]
    public void Nothing_pinned_gives_nothing() =>
        Assert.Empty(JumpLists.PinnedEntries(DestList(4, (1, -1, "x"), (2, -1, "y"))));

    [Fact]
    public void A_cut_off_stream_keeps_what_was_whole()
    {
        var list = DestList(4, (5, 0, "whole"), (6, 1, "cut off"));
        Assert.Equal(new[] { 5 }, JumpLists.PinnedEntries(list[..(list.Length - 40)]));
    }

    [Fact]
    public void Too_short_to_be_one_gives_nothing() => Assert.Empty(JumpLists.PinnedEntries(new byte[10]));
}
