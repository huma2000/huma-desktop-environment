using System.IO.Pipes;
using System.Windows.Threading;

namespace Huma.Tests;

/// <summary>HUMA's own search (v0.29): what modules offer, its order, the palette's link and the pipe.</summary>
public class HumaSearchTests
{
    private static HumaFind F(string id, string title, string subtitle = "", string kind = "command", Action? run = null) =>
        new(id, title, subtitle, "", kind, run ?? (() => { }));

    [Fact]
    public void Rank_puts_starts_then_words_then_inside_then_all_words()
    {
        var items = new[]
        {
            F("a", "Show the tab Mail", "Bottom dock", "dock"),
            F("b", "Clock", "Bottom dock", "widget"),
            F("c", "Open clock settings"),
            F("d", "Alarm clockwork"),
            F("e", "Weather"),
            F("f", "Aclock"),
        };
        var found = HumaSearch.Rank(items, "clock", 10).Select(f => f.Id).ToList();
        Assert.Equal(new[] { "b", "c", "d", "f" }, found);
        Assert.Equal("b", found[0]); // starts with it
        Assert.Equal(new[] { "c", "d" }, found.Skip(1).Take(2).ToArray()); // a word starts with it, in the order given
        Assert.Equal("f", found[3]); // inside a word
        // Every word typed, in the title, the subtitle or the kind: the clock of the bottom dock.
        Assert.Equal(new[] { "b" }, HumaSearch.Rank(items, "bottom clock", 10).Select(f => f.Id));
        Assert.Equal(new[] { "a" }, HumaSearch.Rank(items, "mail bottom", 10).Select(f => f.Id));
        Assert.Empty(HumaSearch.Rank(items, "nothing like it", 10));
        // Nothing typed: everything, as offered, up to the most asked for.
        Assert.Equal(new[] { "a", "b", "c" }, HumaSearch.Rank(items, "  ", 3).Select(f => f.Id));
    }

    [Fact]
    public void Sources_are_added_replaced_and_removed_and_a_failing_one_is_skipped()
    {
        var ran = 0;
        HumaSearch.AddSource("test-one", () => new[] { F("t:1", "Test one", run: () => ran++) });
        HumaSearch.AddSource("test-two", () => throw new InvalidOperationException("broken source"));
        HumaSearch.AddSource("test-dup", () => new[] { F("t:1", "The same id again"), F("t:2", "Test two") });
        try
        {
            var all = HumaSearch.All().Where(f => f.Id.StartsWith("t:")).ToList();
            Assert.Equal(new[] { "Test one", "Test two" }, all.Select(f => f.Title)); // the first of an id wins
            Assert.True(HumaSearch.Run("T:1"));
            Assert.Equal(1, ran);
            Assert.False(HumaSearch.Run("t:missing"));

            HumaSearch.AddSource("test-one", () => new[] { F("t:3", "Replaced") });
            Assert.Contains(HumaSearch.All(), f => f.Id == "t:3");
            Assert.DoesNotContain(HumaSearch.All(), f => f.Id == "t:1" && f.Title == "Test one");
        }
        finally
        {
            HumaSearch.RemoveSource("test-one");
            HumaSearch.RemoveSource("test-two");
            HumaSearch.RemoveSource("test-dup");
        }
        Assert.DoesNotContain(HumaSearch.All(), f => f.Id.StartsWith("t:"));
    }

    [Fact]
    public void Commands_that_take_a_text_get_the_actions_text()
    {
        string? got = "unset";
        HumaActions.Register("test.Find", () => "Find", text => got = text);
        HumaActions.Register("test.Plain", () => "Plain", () => { });
        try
        {
            Assert.True(HumaActions.TakesText("test.find"));
            Assert.False(HumaActions.TakesText("test.Plain"));
            Assert.False(HumaActions.TakesText("test.Missing"));
            Assert.True(HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = "test.Find", Arguments = "clock" }));
            Assert.Equal("clock", got);
            HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = "test.Find", Arguments = "  " });
            Assert.Null(got); // blank: no text
        }
        finally
        {
            HumaActions.Unregister("test.");
        }
    }

    [Fact]
    public void The_palette_link_opens_a_page_of_the_extension_with_the_text()
    {
        var link = CommandPalette.Link("Huma.CommandPalette_b60pf29pmg6ye", CommandPalette.HumaPage, "café & más");
        Assert.StartsWith("x-cmdpal://commands/Huma.CommandPalette_b60pf29pmg6ye%21App%21Huma/Huma.Search", link);
        Assert.EndsWith("?query=caf%C3%A9%20%26%20m%C3%A1s", link);
        Assert.DoesNotContain("?", CommandPalette.Link("F_x", CommandPalette.GardensPage, null));
        Assert.Equal("Microsoft.CommandPalette_8wekyb3d8bbwe", CommandPalette.FamilyName("Microsoft.CommandPalette_0.13.13308.0_x64__8wekyb3d8bbwe"));
        Assert.False(CommandPalette.ToolEnabled("""{ "enabled": { "CmdPal": false } }""", "CmdPal"));
        Assert.True(CommandPalette.ToolEnabled(null, "CmdPal"));
    }

    [Fact]
    public void A_result_shows_its_kind_and_where_it_is_and_a_glyph()
    {
        var item = HumaSearchServer.ToItem(F("w", "Clock", "Bottom dock", "widget"));
        Assert.Equal("Clock", item.Title);
        Assert.EndsWith("·  Bottom dock", item.Subtitle);
        Assert.Equal(HumaSearch.KindGlyphs["widget"], item.Glyph);
        Assert.DoesNotContain("·", HumaSearchServer.ToItem(F("s", "Docks", "", "settings")).Subtitle);
    }

    /// <summary>The extension's side of the pipe against the real server: hello, find, run (run on the UI thread).</summary>
    [Fact]
    public async Task The_pipe_finds_and_runs_for_the_extension()
    {
        HumaProtocol.PipeSuffix = ".test"; // HDE may be running on this PC: it would answer instead
        var ran = new TaskCompletionSource<int>();
        var ui = StartDispatcher();
        HumaSearch.AddSource("test-pipe", () => new[] { F("pipe:1", "Pipe test item", "Somewhere", "dock", () => ran.TrySetResult(Environment.CurrentManagedThreadId)) });
        using var server = new HumaSearchServer(ui, () => new Dictionary<string, string> { ["HumaTitle"] = "HUMA" });
        server.Start();
        try
        {
            HumaResponse? hello = null;
            for (var i = 0; i < 50 && hello is null; i++)
            {
                hello = await HumaProtocol.AskAsync(new HumaRequest { Op = "hello" }, TimeSpan.FromSeconds(2));
                if (hello is null) await Task.Delay(50);
            }
            Assert.NotNull(hello);
            Assert.Equal(Environment.ProcessId, hello!.ProcessId);
            Assert.Equal("HUMA", hello.Texts!["HumaTitle"]);

            var found = await HumaProtocol.AskAsync(new HumaRequest { Op = "find", Text = "pipe test", Max = 5 }, TimeSpan.FromSeconds(3));
            Assert.Equal("pipe:1", Assert.Single(found!.Items!).Id);

            var run = await HumaProtocol.AskAsync(new HumaRequest { Op = "run", Id = "pipe:1" }, TimeSpan.FromSeconds(3));
            Assert.True(run!.Ok);
            Assert.Equal(ui.Thread.ManagedThreadId, await ran.Task.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.False((await HumaProtocol.AskAsync(new HumaRequest { Op = "run", Id = "pipe:gone" }, TimeSpan.FromSeconds(3)))!.Ok);
        }
        finally
        {
            HumaSearch.RemoveSource("test-pipe");
            ui.InvokeShutdown();
            HumaProtocol.PipeSuffix = "";
        }
    }

    private static Dispatcher StartDispatcher()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    }
}
