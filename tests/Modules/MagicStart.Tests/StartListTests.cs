using MagicStart.Models;
using MagicStart.Services;

namespace MagicStart.Tests;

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
    public void A_name_with_a_broken_character_still_gets_a_heading()
    {
        Assert.Equal("G", StartList.Letter("Game \ud800 launcher")); // a lone surrogate further on
        Assert.Equal("#", StartList.Letter("\udc00 tool")); // one first
    }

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
    public void The_letters_to_jump_to_are_all_there_and_those_without_apps_are_marked()
    {
        var apps = new[] { App("7-Zip"), App("Ábaco"), App("Word"), App("Яндекс"), App("Blend", "Visual Studio") };
        var items = StartList.Items(apps, new List<string>());
        var letters = StartList.Letters(items);
        Assert.Equal("#ABCDEFGHIJKLMNOPQRSTUVWXYZЯ", string.Concat(letters.Select(l => l.Letter)));
        // A folder counts under its own name, not its apps'.
        Assert.Equal("#AVWЯ", string.Concat(letters.Where(l => l.Any).Select(l => l.Letter)));
        // Each one that can be clicked has its heading in the list.
        var headings = StartList.Alphabetical(items, "All").OfType<StartHeading>().Skip(1).Select(h => h.Text);
        Assert.Equal(headings.Order(), letters.Where(l => l.Any).Select(l => l.Letter).Order());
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
    public void Search_finds_programs_by_file_name_typos_and_most_opened_first()
    {
        var word = new InstalledApp("Microsoft.Office.WINWORD.EXE.15", "Word", null, null, FileName: "WINWORD");
        var apps = new[] { word, App("Google Chrome"), App("Chromium"), App("Code Writer"), App("Core Temp") };
        // By its program's file name, after any name that matches as well.
        Assert.Equal(new[] { "Word" }, StartList.Find(apps, "winword").Select(a => a.Name));
        // A letter swapped: found, as nothing matches better.
        Assert.Equal(new[] { "Google Chrome" }, StartList.Find(apps, "chorme").Select(a => a.Name));
        // "code" matches Code Writer: Core Temp (one letter off) isn't shown with it.
        Assert.Equal(new[] { "Code Writer" }, StartList.Find(apps, "code").Select(a => a.Name));
        // Matching as well, the one opened more often comes first; otherwise by name.
        var two = new[] { App("Google Earth"), App("Google Chrome") };
        Assert.Equal(new[] { "Google Chrome", "Google Earth" }, StartList.Find(two, "google").Select(a => a.Name));
        var settings = new StartSettings();
        StartList.Launched(settings, "google earth");
        Assert.Equal(new[] { "Google Earth", "Google Chrome" }, StartList.Find(two, "google", settings.Launches).Select(a => a.Name));
        StartList.Launched(settings, "google chrome");
        StartList.Launched(settings, "google chrome");
        Assert.Equal(new[] { "Google Chrome", "Google Earth" }, StartList.Find(two, "google", settings.Launches).Select(a => a.Name));
        // A better match still comes first, however often the other was opened.
        Assert.Equal(new[] { "Chromium", "Google Chrome" }, StartList.Find(apps, "chrom", settings.Launches).Select(a => a.Name));
    }

    [Fact]
    public void Search_finds_Windows_tools_and_settings_by_their_English_names_too()
    {
        // Windows' own tools: shortcuts named in English, shown in Spanish.
        var viewer = new InstalledApp("viewer", "Visor de eventos", "Herramientas de Windows", @"C:\Start Menu\Windows Tools\Event Viewer.lnk");
        var chrome = new InstalledApp("chrome", "Google Chrome", null, @"C:\Start Menu\Google Chrome.lnk");
        Assert.Equal("Event Viewer", viewer.EnglishName);
        Assert.Null(chrome.EnglishName); // its shortcut is named as it's shown
        Assert.Equal(new[] { "Visor de eventos" }, StartList.Find(new[] { viewer, chrome }, "event").Select(a => a.Name));

        // Settings: "feature" finds the Spanish one; its own name still comes first when both match.
        var features = new WindowsSetting("Activar o desactivar las características de Windows", "Turn Windows features on or off", Array.Empty<byte>());
        var windows = new WindowsSetting("Windows Update", null, Array.Empty<byte>());
        var settings = new[] { features, windows };
        Assert.Equal(new[] { features }, StartList.Find(settings, s => s.Name, "feature", english: s => s.English));
        Assert.Equal(new[] { features }, StartList.Find(settings, s => s.Name, "caracteristicas", english: s => s.English));
        Assert.Equal(windows, StartList.Find(settings, s => s.Name, "windows", english: s => s.English).First());
        Assert.False(StartList.Matches(features.Name, "feature"));
    }

    [Fact]
    public void Only_so_many_apps_have_their_openings_counted()
    {
        var settings = new StartSettings();
        StartList.Launched(settings, "often");
        StartList.Launched(settings, "often");
        for (var i = 0; i < StartList.CountedApps + 20; i++) StartList.Launched(settings, "app" + i);
        Assert.Equal(StartList.CountedApps, settings.Launches.Count);
        Assert.Equal(2, settings.Launches["often"]); // the least opened went first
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
