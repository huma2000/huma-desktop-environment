using Jardines.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Jardines.CommandPalette;

/// <summary>
/// The "Jardines" page: what's in the gardens, as you type. The running Jardines finds it (the same
/// search as its own window: every garden, tab, page and portal), so the results always match.
/// </summary>
internal sealed partial class SearchPage : DynamicListPage
{
    private IListItem[] _items = [];
    private CancellationTokenSource? _pending;

    public SearchPage()
    {
        Id = PageId;
        Name = Texts.Get("Open");
        Title = Texts.Get("Title");
        Icon = Texts.AppIcon;
        PlaceholderText = Texts.Get("Placeholder");
        EmptyContent = new CommandItem(new NoOpCommand()) { Title = Texts.Get("Placeholder"), Icon = Texts.AppIcon };
        _ = RefreshTextsAsync();
    }

    /// <summary>The page's ID: Jardines opens the palette on it with a link (x-cmdpal://commands/…/Jardines.Search).</summary>
    public const string PageId = "Jardines.Search";

    private async Task RefreshTextsAsync()
    {
        await Texts.LoadAsync();
        Name = Texts.Get("Open");
        Title = Texts.Get("Title");
        PlaceholderText = Texts.Get("Placeholder");
    }

    public override IListItem[] GetItems() => _items;

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        if (oldSearch == newSearch) return;
        // Waited for (a second at most): the palette asks for the items right after this returns,
        // and doesn't always ask again when they change later (a link's query, say).
        SearchAsync(newSearch).Wait(TimeSpan.FromSeconds(1));
    }

    private async Task SearchAsync(string text)
    {
        var mine = new CancellationTokenSource();
        Interlocked.Exchange(ref _pending, mine)?.Cancel();
        if (string.IsNullOrWhiteSpace(text))
        {
            Show([]);
            return;
        }

        IsLoading = true;
        try
        {
            var found = await Jardines.SearchAsync(text, 40, mine.Token);
            if (mine.IsCancellationRequested) return;
            Show(found is null ? [Results.NotRunning()] : Results.Items(found));
        }
        finally
        {
            if (!mine.IsCancellationRequested) IsLoading = false;
        }
    }

    private void Show(IListItem[] items)
    {
        // Shown when there are no items: what to do (nothing typed yet), or that nothing matches.
        EmptyContent = new CommandItem(new NoOpCommand())
        {
            Title = Texts.Get(string.IsNullOrWhiteSpace(SearchText) ? "Placeholder" : "NoResults"),
            Icon = Texts.AppIcon,
        };
        _items = items;
        RaiseItemsChanged(items.Length);
    }
}

/// <summary>
/// In the palette's main list, for whatever is typed: the best match in the gardens (nothing if
/// there's none, or if Jardines isn't running).
/// </summary>
internal sealed partial class FindInGardens : FallbackCommandItem
{
    private string _query = "";

    /// <summary>When Jardines last didn't answer: asking again waits for its pipe, so not on every keystroke.</summary>
    private static long _silentSince = long.MinValue / 2;

    public FindInGardens()
        : base(new NoOpCommand(), Texts.Get("Title"), "Jardines.Fallback")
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
        // Called on a worker thread for each keystroke: a quick question to Jardines, then a result or nothing.
        if (Environment.TickCount64 - _silentSince < 5000)
        {
            Clear();
            return;
        }
        var found = Jardines.SearchAsync(query, 1, CancellationToken.None).GetAwaiter().GetResult();
        if (found is null) _silentSince = Environment.TickCount64;
        if (_query != query) return; // typed on meanwhile
        if (found is not { Count: > 0 })
        {
            Clear();
            return;
        }
        var hit = found[0];
        Command = new OpenItem(hit);
        Title = hit.Name;
        Subtitle = string.Format(Texts.Get("Fallback"), query) + "  ·  " + hit.Where;
        Icon = Results.IconOf(hit.Path);
        MoreCommands = Results.MoreCommands(hit, [hit.Path]);
    }

    private void Clear()
    {
        Title = "";
        Subtitle = "";
        Command = new NoOpCommand();
        MoreCommands = [];
    }
}
