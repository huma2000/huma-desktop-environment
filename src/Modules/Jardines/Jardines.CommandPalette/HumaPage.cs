using System.Diagnostics;
using Huma.Core;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Jardines.CommandPalette;

/// <summary>
/// HUMA's page: everything HUMA can do or show, as you type: every module's commands, the settings'
/// sections, docks' tabs and widgets, radial menus, garden pages, virtual desktops. The running HUMA
/// finds them (the same as Start's search) and runs the one chosen.
/// </summary>
internal sealed partial class HumaPage : DynamicListPage
{
    /// <summary>The page's ID: HUMA opens the palette on it with a link (x-cmdpal://commands/…/Huma.Search).</summary>
    public const string PageId = "Huma.Search";

    private IListItem[] _items = [];
    private CancellationTokenSource? _pending;
    /// <summary>The text last asked for by the palette; null until it asks (then the first listing isn't needed).</summary>
    private string? _asked;

    public HumaPage()
    {
        Id = PageId;
        Name = Texts.Get("HumaRun");
        Title = Texts.Get("HumaTitle");
        Icon = Texts.AppIcon;
        PlaceholderText = Texts.Get("HumaPlaceholder");
        EmptyContent = new CommandItem(new NoOpCommand()) { Title = Texts.Get("HumaPlaceholder"), Icon = Texts.AppIcon };
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        await Texts.LoadHumaAsync();
        Name = Texts.Get("HumaRun");
        Title = Texts.Get("HumaTitle");
        PlaceholderText = Texts.Get("HumaPlaceholder");
        // Everything, unless the palette asked for a text meanwhile (a link with a query): that search
        // is under way, and this one mustn't replace it.
        if (_asked is null) await SearchAsync("");
    }

    public override IListItem[] GetItems() => _items;

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        if (oldSearch == newSearch && _asked is not null) return;
        _asked = newSearch;
        // Waited for (HUMA answers in a few milliseconds): the palette asks for the items right after
        // this returns, and doesn't always ask again when they change later (a link's query, say).
        SearchAsync(newSearch).Wait(TimeSpan.FromSeconds(1));
    }

    /// <summary>What matches (nothing typed: everything, so the page can be browsed).</summary>
    private async Task SearchAsync(string text)
    {
        var mine = new CancellationTokenSource();
        Interlocked.Exchange(ref _pending, mine)?.Cancel();
        IsLoading = true;
        try
        {
            var answer = await HumaProtocol.AskAsync(new HumaRequest { Op = "find", Text = text, Max = 200 }, TimeSpan.FromSeconds(3), mine.Token);
            if (mine.IsCancellationRequested) return;
            Show(answer?.Ok == true ? (answer.Items ?? []).Select(Item).ToArray() : [NotRunning()]);
        }
        finally
        {
            if (!mine.IsCancellationRequested) IsLoading = false;
        }
    }

    private void Show(IListItem[] items)
    {
        EmptyContent = new CommandItem(new NoOpCommand()) { Title = Texts.Get("HumaNoResults"), Icon = Texts.AppIcon };
        _items = items;
        RaiseItemsChanged(items.Length);
    }

    public static IListItem Item(HumaItem item) => new ListItem(new RunInHuma(item))
    {
        Title = item.Title,
        Subtitle = item.Subtitle,
        Icon = new IconInfo(item.Glyph),
    };

    /// <summary>One line when HUMA doesn't answer: starting it is the only thing to do.</summary>
    public static IListItem NotRunning() => new ListItem(new StartHuma())
    {
        Title = Texts.Get("HumaNotRunning"),
        Subtitle = Texts.Get("HumaStart"),
        Icon = Texts.AppIcon,
    };
}

/// <summary>Runs a result in HUMA (letting it come to the front: what it opens may be a window).</summary>
internal sealed partial class RunInHuma : InvokableCommand
{
    private static int _processId;
    private readonly HumaItem _item;

    public RunInHuma(HumaItem item)
    {
        _item = item;
        Name = Texts.Get("HumaRun");
        Icon = new IconInfo(item.Glyph);
    }

    public override ICommandResult Invoke()
    {
        if (_processId == 0)
            _processId = HumaProtocol.AskAsync(new HumaRequest { Op = "hello" }, TimeSpan.FromSeconds(2)).GetAwaiter().GetResult()?.ProcessId ?? 0;
        if (_processId != 0) AllowSetForegroundWindow(_processId);
        var answer = HumaProtocol.AskAsync(new HumaRequest { Op = "run", Id = _item.Id }, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        if (answer is null) _processId = 0; // HUMA restarted, maybe: asked again next time
        return CommandResult.Dismiss();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}

internal sealed partial class StartHuma : InvokableCommand
{
    public StartHuma()
    {
        Name = Texts.Get("HumaStart");
        Icon = Texts.AppIcon;
    }

    public override ICommandResult Invoke()
    {
        if (Jardines.ExePath() is { } exe)
        {
            try { using var _ = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); }
            catch (Exception ex) { ExtensionHost.LogMessage($"Starting HUMA failed: {ex.Message}"); }
        }
        return CommandResult.Dismiss();
    }
}

/// <summary>
/// In the palette's main list, for whatever is typed: the best match in HUMA (nothing if there's
/// none, or if HUMA isn't running).
/// </summary>
internal sealed partial class FindInHuma : FallbackCommandItem
{
    private string _query = "";

    /// <summary>When HUMA last didn't answer: asking again waits for its pipe, so not on every keystroke.</summary>
    private static long _silentSince = long.MinValue / 2;

    public FindInHuma()
        : base(new NoOpCommand(), Texts.Get("HumaTitle"), "Huma.Fallback")
    {
        Title = "";
        Icon = Texts.AppIcon;
    }

    public override void UpdateQuery(string query)
    {
        _query = query;
        if (string.IsNullOrWhiteSpace(query))
        {
            Clear();
            return;
        }
        // Called on a worker thread for each keystroke: a quick question to HUMA, then a result or nothing.
        if (Environment.TickCount64 - _silentSince < 5000)
        {
            Clear();
            return;
        }
        var answer = HumaProtocol.AskAsync(new HumaRequest { Op = "find", Text = query, Max = 1 }, TimeSpan.FromSeconds(1)).GetAwaiter().GetResult();
        if (answer is null) _silentSince = Environment.TickCount64;
        if (_query != query) return; // typed on meanwhile
        if (answer?.Items is not [var best, ..])
        {
            Clear();
            return;
        }
        Command = new RunInHuma(best);
        Title = best.Title;
        Subtitle = Texts.Get("HumaFallback") + "  ·  " + best.Subtitle;
        Icon = new IconInfo(best.Glyph);
    }

    private void Clear()
    {
        Title = "";
        Subtitle = "";
        Command = new NoOpCommand();
    }
}
