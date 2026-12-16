using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jardines.Models;
using Jardines.Native;
using Jardines.Services;
using Jardines.Views;

namespace Jardines.Tests;

/// <summary>v0.17: thumbnails, quick look, type to search, more ways to sort.</summary>
public class SeeingFilesTests
{
    // ------------------------------------------------------------ sorting

    [Fact]
    public void Sorting_by_size_puts_the_biggest_first_and_folders_last()
    {
        using var temp = new TempFolder();
        var small = temp.File("small.txt", 10);
        var big = temp.File("big.txt", 5000);
        var middle = temp.File("middle.txt", 300);
        var folder = Path.Combine(temp.Path, "afolder");
        Directory.CreateDirectory(folder);

        Assert.Equal(new[] { big, middle, small, folder }, GardenOptions.Sorted(new[] { folder, small, big, middle }, GardenSort.Size));
    }

    [Fact]
    public void Sorting_by_date_created_puts_the_newest_first()
    {
        using var temp = new TempFolder();
        var old = temp.File("old.txt");
        var recent = temp.File("recent.txt");
        File.SetCreationTimeUtc(old, new DateTime(2020, 1, 1));
        File.SetCreationTimeUtc(recent, new DateTime(2026, 1, 1));

        Assert.Equal(new[] { recent, old }, GardenOptions.Sorted(new[] { old, recent }, GardenSort.Created));
    }

    [Fact]
    public void Sorting_by_extension_keeps_folders_first_then_groups_extensions_by_name()
    {
        using var temp = new TempFolder();
        var b = temp.File("b.txt");
        var a = temp.File("a.txt");
        var doc = temp.File("z.docx");
        var folder = Path.Combine(temp.Path, "zz");
        Directory.CreateDirectory(folder);

        Assert.Equal(new[] { folder, doc, a, b }, GardenOptions.Sorted(new[] { b, folder, a, doc }, GardenSort.Extension));
    }

    [Fact]
    public void Sorting_by_type_uses_the_kind_names_windows_gives()
    {
        using var temp = new TempFolder();
        var photo = temp.File("photo.raw");
        var notes = temp.File("notes.abc");
        var other = temp.File("another.abc");
        string Kind(string p) => p.EndsWith(".raw") ? "A camera picture" : "Z notes";

        Assert.Equal(new[] { photo, other, notes }, GardenOptions.Sorted(new[] { notes, photo, other }, GardenSort.Type, typeName: Kind));
    }

    [Fact]
    public void Every_sort_is_offered_once()
    {
        var offered = GardenOptions.Sorts.Select(s => s.Value).ToList();
        Assert.Equal(Enum.GetValues<GardenSort>().Length, offered.Distinct().Count());
        Assert.Equal(offered.Count, offered.Distinct().Count());
    }

    // ------------------------------------------------------------ thumbnails

    [Fact]
    public void Only_files_that_can_have_a_thumbnail_ask_for_one()
    {
        using var temp = new TempFolder();
        Assert.True(Thumbnails.MayHave(temp.File("photo.png")));
        Assert.False(Thumbnails.MayHave(temp.File("app.lnk")));
        Assert.False(Thumbnails.MayHave(temp.File("tool.exe")));
        Assert.False(Thumbnails.MayHave(temp.Path)); // a folder
        Assert.False(Thumbnails.MayHave("::{645FF040-5081-101B-9F08-00AA002F954E}"));
        Assert.False(Thumbnails.MayHave(Path.Combine(temp.Path, "gone.png")));
    }

    [Fact]
    public async Task A_picture_gets_its_thumbnail_with_its_colors_and_shape()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "red.png");
        // 200 x 100 px, solid red.
        var pixels = Enumerable.Repeat(new byte[] { 0, 0, 255, 255 }, 200 * 100).SelectMany(p => p).ToArray();
        var source = BitmapSource.Create(200, 100, 96, 96, PixelFormats.Bgra32, null, pixels, 200 * 4);
        using (var file = File.Create(path))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(file);
        }

        var thumbnail = await Thumbnails.GetAsync(path, 64).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.NotNull(thumbnail);
        Assert.True(thumbnail!.PixelWidth <= 64 && thumbnail.PixelWidth > thumbnail.PixelHeight, $"{thumbnail.PixelWidth}x{thumbnail.PixelHeight}");
        var middle = new byte[4];
        thumbnail.CopyPixels(new System.Windows.Int32Rect(thumbnail.PixelWidth / 2, thumbnail.PixelHeight / 2, 1, 1), middle, 4, 0);
        Assert.True(middle[2] > 200 && middle[1] < 60 && middle[0] < 60 && middle[3] == 255, string.Join(",", middle)); // red, opaque
    }

    [Fact]
    public async Task Programs_have_no_thumbnail()
    {
        using var temp = new TempFolder();
        Assert.Null(await Thumbnails.GetAsync(temp.File("tool.exe", 100), 64));
    }

    // ------------------------------------------------------------ quick look

    [Fact]
    public void Quick_look_shows_text_files_and_not_binary_ones()
    {
        using var temp = new TempFolder();
        var text = Path.Combine(temp.Path, "notes.unknown");
        File.WriteAllText(text, "héllo\nworld");
        var binary = Path.Combine(temp.Path, "data.unknown");
        File.WriteAllBytes(binary, new byte[] { 1, 2, 0, 3 });
        var unicode = Path.Combine(temp.Path, "utf16.unknown");
        File.WriteAllText(unicode, "wide text", System.Text.Encoding.Unicode); // has NUL bytes, but a byte order mark

        Assert.Equal("héllo\nworld", QuickLookWindow.ReadText(text, onlyIfText: true));
        Assert.Null(QuickLookWindow.ReadText(binary, onlyIfText: true));
        Assert.Equal("wide text", QuickLookWindow.ReadText(unicode, onlyIfText: true));
    }

    [Theory]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/", true)]
    [InlineData("[ZoneTransfer]\r\nzoneid = 4", true)]
    [InlineData("[ZoneTransfer]\r\nZoneId=2", false)]
    [InlineData(null, false)]
    public void Files_from_the_internet_are_known_by_their_mark(string? mark, bool downloaded)
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "report.pdf");
        File.WriteAllText(path, "x");
        if (mark is not null) File.WriteAllText(path + ":Zone.Identifier", mark);

        Assert.Equal(downloaded, Jardines.Native.Downloaded.Is(path));
        Assert.False(Jardines.Native.Downloaded.Is(Path.Combine(temp.Path, "gone.pdf")));
    }

    [Fact]
    public void Quick_look_shows_the_beginning_of_a_huge_text_file()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "huge.log");
        File.WriteAllText(path, new string('x', 600_000));

        var shown = QuickLookWindow.ReadText(path, onlyIfText: false)!;

        Assert.True(shown.Length < 300_000);
        Assert.EndsWith("…", shown);
    }

    // ------------------------------------------------------------ settings

    [Fact]
    public void Older_settings_get_the_new_defaults()
    {
        var config = JsonSerializer.Deserialize<AppConfig>("""{ "Gardens": [ { "Title": "Old" } ] }""")!;
        config.Normalize();

        Assert.Equal("Space", config.Shortcuts.QuickLook);
        Assert.Equal("Ctrl+Space", config.Shortcuts.SearchPreview);
        Assert.False(config.Shortcuts.TypeToSearch); // Explorer's own type-to-select stays, unless asked
        Assert.True(config.Gardens[0].Thumbnails);
    }

    [Fact]
    public void Copy_style_carries_the_thumbnails_option()
    {
        var from = new GardenModel { Thumbnails = false };
        var to = new GardenModel();

        GardenStyle.Of(from).ApplyTo(to);

        Assert.False(to.Thumbnails);
    }

    [Fact]
    public void Every_new_text_is_translated()
    {
        foreach (var key in new[]
                 {
                     "SortByExtension", "SortBySize", "SortByCreated", "SortReverse", "ShowThumbnails", "QuickLookMenu", "QuickLookItems",
                     "ShortcutSearchPreview", "ShortcutTypeToSearch", "ShortcutsQuickLookHeading", "ShortcutsQuickLookHint", "ShortcutQuickLook",
                 }.Concat(GardenOptions.Sorts.Select(s => s.Key)))
        {
            Assert.NotEqual(key, Loc.Get(key));
            try
            {
                Loc.SetLanguage("es");
                Assert.NotEqual(key, Loc.Get(key));
            }
            finally
            {
                Loc.SetLanguage("en");
            }
        }
        Assert.Contains("{3}", Loc.Get("SearchHint")); // the quick look key is listed
    }
}
