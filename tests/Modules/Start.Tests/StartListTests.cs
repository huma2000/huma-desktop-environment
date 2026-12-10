using Start.Models;
using Start.Services;

namespace Start.Tests;

public class StartListTests
{
    private static InstalledApp App(string name, string? folder = null, string? id = null) => new(id ?? name.ToLowerInvariant(), name, folder, null);

    private static string Shown(IEnumerable<StartEntry> list) => string.Join(" ", list.Select(e => e switch
    {
        StartHeading h => "[" + h.Text + "]",
        StartFolder f => f.Name + "/",
        _ => StartList.NameOf(e),
    }));

    [Theory]
    [InlineData("Word", "W")]
    [InlineData("éxito", "E")]
    [InlineData("7-Zip", "#")]
    [InlineData("_tools", "#")]
    [InlineData("  Paint", "P")]
    [InlineData("", "#")]
    public void A_name_goes_under_its_first_letter_without_accents_or_under_hash(string name, string letter) =>
        Assert.Equal(letter, StartList.Letter(name));

    [Fact]
    public void Alphabetical_is_All_then_hash_then_letters_with_folders_among_the_apps()
    {
        var apps = new[] { App("Word"), App("7-Zip"), App("Calculator"), App("Visual Studio", "Visual Studio 2026"), App("Blend", "Visual Studio 2026"), App("Access"), App("Ábaco") };
        var list = StartList.Alphabetical(StartList.Items(apps, new List<string>()), "All");
        Assert.Equal("[All] [#] 7-Zip [A] Ábaco Access [C] Calculator [V] Visual Studio 2026/ [W] Word", Shown(list));
        var folder = list.OfType<StartFolder>().Single();
        Assert.Equal(new[] { "Blend", "Visual Studio" }, folder.Apps.Select(a => a.App.Name));
    }

    [Fact]
    public void The_users_order_keeps_what_was_arranged_and_puts_new_apps_at_the_end()
    {
        var settings = new StartSettings { UserOrder = { "word", "gone", "folder:Tools", "access" } };
        var apps = new[] { App("Access"), App("Word"), App("Paint"), App("Terminal", "Tools"), App("Zed", id: "zed") };
        var list = StartList.UserDefined(StartList.Items(apps, new List<string> { "paint" }), settings.UserOrder);
        // What was arranged first (Word, Tools, Access; "gone" is left out), then the rest by name, new ones last.
        Assert.Equal("Word Tools/ Access Zed Paint", Shown(list));
    }

    [Fact]
    public void Moving_an_item_saves_the_order_and_it_is_no_longer_new()
    {
        var settings = new StartSettings { NewApps = { "paint", "terminal" } };
        var apps = new[] { App("Access"), App("Paint"), App("Terminal", "Tools"), App("Word") };
        var shown = StartList.UserDefined(StartList.Items(apps, settings.NewApps), settings.UserOrder);
        Assert.Equal("Access Tools/ Word Paint", Shown(shown));

        StartList.Move(settings, shown, "paint", 0);
        Assert.Equal(new[] { "paint", "access", "folder:Tools", "word" }, settings.UserOrder);
        Assert.Equal(new[] { "terminal" }, settings.NewApps);

        shown = StartList.UserDefined(StartList.Items(apps, settings.NewApps), settings.UserOrder);
        StartList.Move(settings, shown, "folder:Tools", 4); // to the end
        Assert.Equal(new[] { "paint", "access", "word", "folder:Tools" }, settings.UserOrder);
        Assert.Empty(settings.NewApps); // its app was the new one
    }

    [Fact]
    public void Apps_installed_since_the_last_look_are_new_but_not_on_the_first_look()
    {
        var settings = new StartSettings();
        Assert.True(StartList.Track(settings, new[] { App("Access"), App("Word") }));
        Assert.Empty(settings.NewApps); // the first look: nothing is new
        Assert.False(StartList.Track(settings, new[] { App("Access"), App("Word") }));

        settings.UserOrder = new List<string> { "word", "access", "folder:Tools" };
        Assert.True(StartList.Track(settings, new[] { App("Access"), App("Paint") }));
        Assert.Equal(new[] { "paint" }, settings.NewApps);
        Assert.Equal(new[] { "access", "paint" }, settings.Known);
        Assert.Equal(new[] { "access", "folder:Tools" }, settings.UserOrder); // Word is gone

        Assert.True(StartList.Opened(settings, "PAINT"));
        Assert.Empty(settings.NewApps);
        Assert.False(StartList.Opened(settings, "paint"));
    }

    [Fact]
    public void Search_finds_names_starting_with_it_then_words_then_anywhere_then_initials()
    {
        var apps = new[] { App("Visual Studio Code"), App("Notepad"), App("Code Writer"), App("Barcode"), App("Calculator"), App("Paint") };
        Assert.Equal(new[] { "Code Writer", "Visual Studio Code", "Barcode" }, StartList.Find(apps, "code").Select(a => a.Name));
        Assert.Equal(new[] { "Visual Studio Code" }, StartList.Find(apps, "vsc").Select(a => a.Name));
        Assert.Equal(new[] { "Calculator" }, StartList.Find(apps, "CÁL").Select(a => a.Name));
        Assert.Empty(StartList.Find(apps, "   "));
        Assert.Empty(StartList.Find(apps, "zzz"));
    }

    [Fact]
    public void Settings_survive_a_save_and_a_damaged_file_gives_the_defaults()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-start-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StartStore(folder);
            store.Save(new StartSettings { Order = StartOrder.UserDefined, View = StartView.Grid, UserOrder = { "a" }, WindowsKey = false });
            var back = store.Load();
            Assert.Equal(StartOrder.UserDefined, back.Order);
            Assert.Equal(StartView.Grid, back.View);
            Assert.False(back.WindowsKey);
            Assert.Equal(new[] { "a" }, back.UserOrder);

            File.WriteAllText(store.FilePath, "{ broken");
            Assert.Equal(StartOrder.Alphabetical, store.Load().Order);
            Assert.Single(Directory.GetFiles(folder, "start.broken*.json"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}

public class FileSearchTests
{
    [Fact]
    public void Only_letters_digits_and_name_punctuation_reach_the_query()
    {
        Assert.Equal(new[] { "report", "2026", "v1.2", "draft_b" }, FileSearch.Words("report' 2026 \"v1.2\" (draft_b)"));
        Assert.Empty(FileSearch.Words("' \" * ( ) %"));
        var query = FileSearch.Query(FileSearch.Words("o'brien notes"), 8, @"C:\Users\O'Neil");
        Assert.Contains("CONTAINS(System.FileName, '\"o*\" AND \"brien*\" AND \"notes*\"')", query);
        Assert.StartsWith("SELECT TOP 8 ", query);
        // The user's own folder (a quote in its name doubled), without its AppData.
        Assert.Contains("SCOPE='file:C:/Users/O''Neil'", query);
        Assert.Contains(@"NOT System.ItemPathDisplay LIKE 'C:\Users\O''Neil\AppData\%'", query);
    }
}

public class StartHotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+S", 0x3u, 0x53u)]
    [InlineData("win + shift + 1", 0xCu, 0x31u)]
    [InlineData("Alt+F1", 0x1u, 0x70u)]
    [InlineData("F9", 0x0u, 0x78u)]
    public void A_shortcut_reads_as_Windows_wants_it(string text, uint modifiers, uint key) =>
        Assert.Equal((modifiers, key), GlobalHotkey.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("S")]
    [InlineData("Shift+S")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+S+T")]
    [InlineData("Ctrl+Nonsense")]
    public void What_isnt_a_shortcut_or_would_take_a_plain_key_is_refused(string? text) => Assert.Null(GlobalHotkey.Parse(text));

    [Fact]
    public void Keys_pressed_are_written_as_they_are_read()
    {
        var text = GlobalHotkey.Format(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt, System.Windows.Input.Key.D5);
        Assert.Equal("Ctrl+Alt+5", text);
        Assert.NotNull(GlobalHotkey.Parse(text));
        Assert.Null(GlobalHotkey.Format(System.Windows.Input.ModifierKeys.Control, System.Windows.Input.Key.LeftCtrl));
    }
}
