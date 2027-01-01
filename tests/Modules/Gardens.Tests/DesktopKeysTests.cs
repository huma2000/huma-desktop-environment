using System.Text;
using Gardens.Services;
using Gardens.Views;

namespace Gardens.Tests;

/// <summary>HDE's own desktop by keyboard (v0.33): which keys it takes, and the Recycle Bin's records for undo.</summary>
public class DesktopKeysTests
{
    private const Gestures.Mods None = Gestures.Mods.None, Ctrl = Gestures.Mods.Ctrl, Shift = Gestures.Mods.Shift, Alt = Gestures.Mods.Alt;

    [Theory]
    [InlineData(0x25u, false)] // Left: selects the first item when nothing is
    [InlineData(0x24u, false)] // Home
    [InlineData(0x0Du, true)]  // Enter, Delete, F2, Esc, the menu key: only with a selection
    [InlineData(0x2Eu, true)]
    [InlineData(0x71u, true)]
    [InlineData(0x1Bu, true)]
    [InlineData(0x5Du, true)]
    public void Keys_taken_with_or_without_a_selection(uint vk, bool needsSelection)
    {
        Assert.True(LooseDesktop.Takes(vk, None, hasSelection: true, null, typeToSearch: true));
        Assert.Equal(!needsSelection, LooseDesktop.Takes(vk, None, hasSelection: false, null, typeToSearch: true));
    }

    [Fact]
    public void Ctrl_keys()
    {
        foreach (var vk in "AVZ") Assert.True(LooseDesktop.Takes(vk, Ctrl, false, null, true));
        foreach (var vk in "CX")
        {
            Assert.False(LooseDesktop.Takes(vk, Ctrl, false, null, true));
            Assert.True(LooseDesktop.Takes(vk, Ctrl, true, null, true));
        }
        Assert.False(LooseDesktop.Takes('N', Ctrl, true, null, true)); // left to Explorer
        Assert.False(LooseDesktop.Takes('A', Ctrl | Shift, true, null, true));
        Assert.False(LooseDesktop.Takes(0x25, Alt, true, null, true)); // Alt+Left isn't the desktop's
    }

    [Fact]
    public void Shift_F10_opens_the_menu_and_Shift_Delete_deletes_for_good()
    {
        Assert.True(LooseDesktop.Takes(0x79, Shift, true, null, true));
        Assert.False(LooseDesktop.Takes(0x79, None, true, null, true));
        Assert.True(LooseDesktop.Takes(0x2E, Shift, true, null, true));
    }

    [Fact]
    public void Typing_goes_to_an_item_unless_it_opens_the_search()
    {
        Assert.True(LooseDesktop.Takes('R', None, hasSelection: true, 'r', typeToSearch: true));
        Assert.False(LooseDesktop.Takes('R', None, hasSelection: false, 'r', typeToSearch: true)); // the search opens with it
        Assert.True(LooseDesktop.Takes('R', None, hasSelection: false, 'r', typeToSearch: false));
        Assert.False(LooseDesktop.Takes(0xBA, None, hasSelection: true, ';', typeToSearch: false)); // not a letter or digit
    }

    [Fact]
    public void Reads_where_a_recycled_item_was()
    {
        using var temp = new TempFolder();
        const string original = @"C:\Users\me\Desktop\report.docx";
        var when = new DateTime(2026, 12, 11, 10, 30, 0, DateTimeKind.Utc);

        // Windows 10 and later: version 2, size, deletion time, the path's length, the path.
        var v2 = new List<byte>();
        v2.AddRange(BitConverter.GetBytes(2L));
        v2.AddRange(BitConverter.GetBytes(1234L));
        v2.AddRange(BitConverter.GetBytes(when.ToFileTimeUtc()));
        v2.AddRange(BitConverter.GetBytes(original.Length + 1));
        v2.AddRange(Encoding.Unicode.GetBytes(original + "\0"));
        var file2 = Path.Combine(temp.Path, "$IABC123.docx");
        File.WriteAllBytes(file2, v2.ToArray());
        Assert.Equal((original, when), RecycleBin.Read(file2));

        // Vista to 8: version 1, a fixed 260-character field.
        var v1 = new byte[24 + 520];
        BitConverter.GetBytes(1L).CopyTo(v1, 0);
        BitConverter.GetBytes(when.ToFileTimeUtc()).CopyTo(v1, 16);
        Encoding.Unicode.GetBytes(original).CopyTo(v1, 24);
        var file1 = Path.Combine(temp.Path, "$IDEF456.docx");
        File.WriteAllBytes(file1, v1);
        Assert.Equal((original, when), RecycleBin.Read(file1));

        File.WriteAllBytes(Path.Combine(temp.Path, "$Ibad"), new byte[5]);
        Assert.Null(RecycleBin.Read(Path.Combine(temp.Path, "$Ibad")));
    }

    [Fact]
    public void Undoing_a_paste_never_touches_a_file_that_was_already_there()
    {
        using var from = new TempFolder();
        using var desktop = new TempFolder();
        var report = from.File("report.pdf");
        var photo = from.File("photo.jpg");
        desktop.File("report.pdf"); // the user's own, before the paste

        var landing = LooseDesktop.Landing([report, photo], desktop.Path);

        Assert.Equal([(photo, Path.Combine(desktop.Path, "photo.jpg"))], landing);
    }
}
