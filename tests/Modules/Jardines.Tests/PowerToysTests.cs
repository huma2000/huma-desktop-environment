using System.Text.Json;
using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

/// <summary>v0.18: PowerToys' Command Palette and Peek as the search and the quick look.</summary>
public class PowerToysTests
{
    // ------------------------------------------------------------ reading PowerToys' settings

    [Fact]
    public void A_tool_counts_as_on_unless_powertoys_says_it_is_off()
    {
        Assert.True(PowerToys.ToolEnabled(null, "Peek"));
        Assert.True(PowerToys.ToolEnabled("""{ "enabled": { "Peek": true } }""", "Peek"));
        Assert.True(PowerToys.ToolEnabled("""{ "enabled": { "CmdPal": false } }""", "Peek")); // not listed
        Assert.True(PowerToys.ToolEnabled("not json", "Peek"));
        Assert.False(PowerToys.ToolEnabled("""{ "enabled": { "Peek": false, "CmdPal": true } }""", "Peek"));
    }

    [Fact]
    public void Peeks_keys_are_read_from_its_settings()
    {
        // As PowerToys 0.102 writes it.
        const string json = """
            {"properties":{"ActivationShortcut":{"win":false,"ctrl":true,"alt":false,"shift":false,"code":32,"key":""},
             "EnableSpaceToActivate":{"value":true}},"name":"Peek","version":"0.0.2"}
            """;

        var keys = PowerToys.ReadPeekKeys(json);

        Assert.Equal("Ctrl+Space", keys.Shortcut);
        Assert.True(keys.SpaceToActivate);
    }

    [Fact]
    public void Without_peek_settings_its_defaults_are_assumed()
    {
        var keys = PowerToys.ReadPeekKeys(null);
        Assert.Equal("Ctrl+Space", keys.Shortcut);
        Assert.False(keys.SpaceToActivate);
        Assert.Equal("Ctrl+Space", PowerToys.ReadPeekKeys("{ broken").Shortcut);
    }

    [Theory]
    [InlineData("""{"win":false,"ctrl":false,"alt":true,"shift":false,"code":32,"key":""}""", "Alt+Space")]
    [InlineData("""{"win":true,"ctrl":false,"alt":true,"shift":false,"code":32}""", "Win+Alt+Space")]
    [InlineData("""{"win":false,"ctrl":true,"alt":false,"shift":true,"code":80}""", "Ctrl+Shift+P")]
    [InlineData("""{"win":false,"ctrl":false,"alt":false,"shift":false,"code":0}""", null)]
    public void Powertoys_shortcuts_are_written_as_jardines_writes_them(string json, string? expected)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(expected, PowerToys.ShortcutText(doc.RootElement));
    }

    [Fact]
    public void Shortcuts_compare_by_their_keys_not_their_spelling()
    {
        Assert.True(Gestures.SameShortcut("Win+Alt+Space", "alt + win + space"));
        Assert.False(Gestures.SameShortcut("Win+Alt+Space", "Alt+Space"));
        Assert.False(Gestures.SameShortcut("", ""));
    }

    // ------------------------------------------------------------ Peek

    [Fact]
    public void Peek_gets_the_selected_item_first_and_the_rest_after_it_in_order()
    {
        var items = new[] { @"C:\a.png", @"C:\b.png", "::{645FF040-5081-101B-9F08-00AA002F954E}", @"C:\c.png", @"C:\gone.png" };
        bool Exists(string p) => !p.Contains("gone");

        Assert.Equal(new[] { @"C:\c.png", @"C:\a.png", @"C:\b.png" }, PowerToys.PeekArguments(items, 3, takesMany: true, Exists));
        Assert.Equal(new[] { @"C:\c.png" }, PowerToys.PeekArguments(items, 3, takesMany: false, Exists)); // an older Peek: one file
    }

    [Fact]
    public void What_peek_cant_show_stays_with_jardines_quick_look()
    {
        var items = new[] { "::{645FF040-5081-101B-9F08-00AA002F954E}", @"C:\gone.png", "relative.txt" };

        Assert.Null(PowerToys.PeekArguments(items, 0, true, _ => true)); // the Recycle Bin
        Assert.Null(PowerToys.PeekArguments(items, 1, true, _ => false)); // deleted meanwhile
        Assert.Null(PowerToys.PeekArguments(items, 2, true, _ => true)); // not a full path
        Assert.Null(PowerToys.PeekArguments(items, 5, true, _ => true));
    }

    // ------------------------------------------------------------ Command Palette

    [Fact]
    public void A_package_family_comes_from_its_full_name()
    {
        Assert.Equal("Microsoft.CommandPalette_8wekyb3d8bbwe", PowerToys.FamilyName("Microsoft.CommandPalette_0.13.13308.0_x64__8wekyb3d8bbwe"));
        Assert.Null(PowerToys.FamilyName("not a package"));
        Assert.Null(PowerToys.FamilyName(null));
    }

    [Fact]
    public void The_search_link_is_the_one_the_palette_copies_for_the_jardines_page()
    {
        // "Copy command link" in the Command Palette gave exactly this for the installed extension.
        Assert.Equal("x-cmdpal://commands/Jardines.CommandPalette_4z3ztfv9xbt2m%21App%21Jardines/Jardines.Search",
            PowerToys.SearchLink("Jardines.CommandPalette_4z3ztfv9xbt2m", null));
        Assert.EndsWith("/Jardines.Search?query=caf%C3%A9%20%26%20m%C3%A1s", PowerToys.SearchLink("F_x", "café & más"));
    }

    // ------------------------------------------------------------ search, shared by both

    [Fact]
    public void Search_ranks_names_starting_with_the_text_first()
    {
        var garden = new GardenModel { Title = "G" };
        GardenManager.SearchEntry E(string name) => new(garden, 0, @"C:\" + name, name, "G");
        var entries = new[] { E("my report.docx"), E("reports.xlsx"), E("annual-report.pdf"), E("photo.jpg"), E("Report card.png") };

        var names = SearchRanking.Rank(entries, " report ", 10).Select(e => e.Name).ToList();

        Assert.Equal(new[] { "Report card.png", "reports.xlsx", "annual-report.pdf", "my report.docx" }, names);
        Assert.Single(SearchRanking.Rank(entries, "report", 1));
        Assert.Empty(SearchRanking.Rank(entries, "  ", 10));
    }

    [Fact]
    public async Task Search_messages_go_both_ways_as_lines_of_json()
    {
        var stream = new MemoryStream();
        await SearchProtocol.WriteAsync(stream, new SearchRequest { Op = "quicklook", Path = @"C:\a.png", Paths = [@"C:\a.png", @"C:\b.png"] }, default);
        await SearchProtocol.WriteAsync(stream, new SearchResponse { Ok = true, Results = [new SearchHit { Name = "a.png", Where = "Garden › Tab" }] }, default);
        stream.Position = 0;

        var request = await SearchProtocol.ReadAsync<SearchRequest>(stream, default);
        Assert.Equal("quicklook", request!.Op);
        Assert.Equal(2, request.Paths!.Count);
        // One line each, even with paths in them: the second message reads on from the first's end.
        stream.Position = Array.IndexOf(stream.ToArray(), (byte)'\n') + 1;
        var response = await SearchProtocol.ReadAsync<SearchResponse>(stream, default);
        Assert.True(response!.Ok);
        Assert.Equal("Garden › Tab", response.Results![0].Where);
    }

    [Fact]
    public async Task Asking_a_jardines_that_isnt_there_gives_nothing_quickly()
    {
        var started = DateTime.UtcNow;
        var answer = await SearchProtocol.AskAsync(new SearchRequest { Op = "hello" }, TimeSpan.FromMilliseconds(300), new CancellationTokenSource(TimeSpan.FromMilliseconds(300)).Token);
        // Either nothing answers (no Jardines running), or the running one does; never a hang.
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.True(answer is null || answer.Ok);
    }

    [Fact]
    public async Task The_extension_still_reaches_a_pipe_this_user_made()
    {
        // The client refuses pipes another user owns (CurrentUserOnly); Jardines' own must still answer.
        await using var server = SearchServer.NewPipe();
        var serving = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            await SearchProtocol.ReadAsync<SearchRequest>(server, default);
            await SearchProtocol.WriteAsync(server, new SearchResponse { Ok = true, ProcessId = 42 }, default);
        });

        var answer = await SearchProtocol.AskAsync(new SearchRequest { Op = "hello" }, TimeSpan.FromSeconds(5));

        Assert.NotNull(answer);
        Assert.True(answer!.Ok); // ours, or a running Jardines' (it has the same name and owner)
        if (serving.IsCompleted) await serving;
    }

    // ------------------------------------------------------------ settings

    [Fact]
    public void Jardines_own_search_and_quick_look_are_the_defaults()
    {
        var config = JsonSerializer.Deserialize<AppConfig>("""{ "Gardens": [] }""")!;
        config.Normalize();

        Assert.Equal(SearchWith.Jardines, config.SearchWith);
        Assert.Equal(QuickLookWith.Jardines, config.QuickLookWith);
    }

    [Fact]
    public void The_choices_are_saved_by_name()
    {
        using var temp = new TempFolder();
        var store = new ConfigStore(temp.Path);
        var config = new AppConfig { SearchWith = SearchWith.CommandPalette, QuickLookWith = QuickLookWith.PowerToysPeek };

        store.Save(config);
        var text = File.ReadAllText(store.ConfigPath);
        var loaded = store.Load();

        Assert.Contains("\"CommandPalette\"", text);
        Assert.Contains("\"PowerToysPeek\"", text);
        Assert.Equal(SearchWith.CommandPalette, loaded.SearchWith);
        Assert.Equal(QuickLookWith.PowerToysPeek, loaded.QuickLookWith);
    }

    [Fact]
    public void Every_new_text_is_translated()
    {
        var keys = new[]
        {
            "PtHeading", "PtStatusInstalled", "PtStatusMissing", "PtInstall", "PtInstalling", "PtInstallStore", "PtInstallFailed",
            "PtSearchLabel", "PtSearchJardines", "PtSearchPalette", "PtPaletteMissing", "PtExtensionMissing", "PtExtensionInstalled",
            "PtExtensionNotShipped", "PtExtensionNeedsDevMode", "PtInstallExtension", "PtRemoveExtension", "PtWorking", "PtExtensionFailed",
            "PtRemoveFailed", "PtQuickLookLabel", "PtQuickLookJardines", "PtQuickLookPeek", "PtPeekMissing", "PtPeekHint", "PtPeekKeysWithSpace",
            "PtClashPalette", "PtChangeShortcuts", "CmdPalMissing", "CmdPalTitle", "CmdPalSubtitle", "CmdPalOpen", "CmdPalReveal",
            "CmdPalOpenLocation", "CmdPalCopyPath", "CmdPalFallback", "CmdPalNoResults", "CmdPalNotRunning", "CmdPalStartJardines", "SetupPowerToysText",
        };
        foreach (var key in keys)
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
    }
}
