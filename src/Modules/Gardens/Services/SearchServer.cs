using Gardens.Models;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Threading;
using Gardens.Native;
using Gardens.Views;

namespace Gardens.Services;

/// <summary>How search orders what it finds; the same for Gardens' search window and the Command Palette.</summary>
public static class SearchRanking
{
    /// <summary>
    /// The entries whose name contains <paramref name="query"/>: names starting with it first, then
    /// a word starting with it, then the rest, then items whose label's name starts with it;
    /// alphabetically within each.
    /// </summary>
    public static List<GardenManager.SearchEntry> Rank(IEnumerable<GardenManager.SearchEntry> entries, string query, int max)
    {
        var q = query.Trim();
        if (q.Length == 0) return new List<GardenManager.SearchEntry>();

        int Score(string name, ItemLabel label)
        {
            var i = name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase);
            if (i < 0) return ItemLabels.Matches(label, q) ? 3 : -1; // "red" finds what's labeled red, after the names
            if (i == 0) return 0;
            return char.IsLetterOrDigit(name[i - 1]) ? 2 : 1;
        }

        return entries
            .Select(e => (Entry: e, Score: Score(e.Name, e.Label)))
            .Where(m => m.Score >= 0)
            .OrderBy(m => m.Score).ThenBy(m => m.Entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max)
            .Select(m => m.Entry)
            .ToList();
    }
}

/// <summary>
/// Answers the Gardens extension for PowerToys' Command Palette (see <see cref="SearchProtocol"/>):
/// search results, and showing a result in its garden or in a magic look. Runs on worker threads;
/// what touches gardens runs on the UI thread. The pipe only lets this user in.
/// </summary>
public sealed class SearchServer : IDisposable
{
    private const int MaxResults = 60;
    /// <summary>Portal folders are listed again when their listing is older than this (typing asks many times a second).</summary>
    private static readonly TimeSpan PortalListingAge = TimeSpan.FromSeconds(20);

    private readonly Dispatcher _ui;
    private readonly GardenManager _manager;
    private readonly CancellationTokenSource _stop = new();
    private List<GardenManager.SearchEntry> _portalEntries = new();
    private DateTime _portalsListedAt = DateTime.MinValue;
    private readonly object _portalLock = new();

    public SearchServer(Dispatcher ui, GardenManager manager)
    {
        _ui = ui;
        _manager = manager;
    }

    public void Start()
    {
        for (var i = 0; i < 2; i++) _ = Task.Run(() => ServeAsync(_stop.Token)); // two, so one slow answer doesn't hold up the next keystroke
    }

    internal static NamedPipeServerStream NewPipe()
    {
        var security = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(SearchProtocol.PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, security);
    }

    private async Task ServeAsync(CancellationToken stop)
    {
        var failures = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NewPipe();
                PipeCheck.MustOwn(pipe); // another user made the name first: not served (the wait grows below)
                await pipe.WaitForConnectionAsync(stop);
                if (!PipeCheck.ClientIsMe(pipe)) continue; // only this user's programs are answered
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                var request = await SearchProtocol.ReadAsync<SearchRequest>(pipe, limit.Token);
                var response = request is null ? new SearchResponse() : await AnswerAsync(request);
                await SearchProtocol.WriteAsync(pipe, response, limit.Token);
                failures = 0;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Don't spin, or fill the log, if the pipe can't be made (e.g. another program has
                // the name): wait longer after each failure in a row, up to half a minute.
                if (failures < 5) Log.Error("Search server error", ex);
                var wait = TimeSpan.FromMilliseconds(Math.Min(500 << Math.Min(failures, 6), 30_000));
                failures++;
                try { await Task.Delay(wait, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task<SearchResponse> AnswerAsync(SearchRequest r)
    {
        switch (r.Op)
        {
            case "hello":
                return new SearchResponse { Ok = true, ProcessId = Environment.ProcessId, Texts = await _ui.InvokeAsync(Texts) };

            case "search":
            {
                var entries = await _ui.InvokeAsync(_manager.SearchEntries);
                entries.AddRange(PortalEntries());
                var found = SearchRanking.Rank(entries, r.Text ?? "", Math.Clamp(r.Max, 1, MaxResults));
                return new SearchResponse
                {
                    Ok = true,
                    Results = found.Select(e => new SearchHit { Path = e.Path, Name = e.Name, Where = e.Where, Garden = e.Garden.Id.ToString(), Tab = e.Tab }).ToList(),
                };
            }

            case "opened" when r.Path is { Length: > 0 } path:
                await _ui.InvokeAsync(() => _manager.CountOpen(path));
                return new SearchResponse { Ok = true };

            case "reveal" when r.Path is { Length: > 0 } path && Guid.TryParse(r.Garden, out var id):
            {
                var ok = await _ui.InvokeAsync(() =>
                {
                    if (_manager.Config.Gardens.FirstOrDefault(g => g.Id == id) is not { } garden) return false;
                    _manager.Reveal(garden, r.Tab, path);
                    return true;
                });
                return new SearchResponse { Ok = ok };
            }

            case "quicklook" when r.Path is { Length: > 0 } path:
            {
                var items = r.Paths is { Count: > 0 } list && list.Contains(path, StringComparer.OrdinalIgnoreCase) ? list : new List<string> { path };
                await _ui.InvokeAsync(() =>
                {
                    var screen = _manager.Display.AtCursor().Work;
                    var near = new NativeMethods.POINT((screen.Left + screen.Right) / 2, (screen.Top + screen.Bottom) / 2);
                    MagicLookWindow.Show(items, items.FindIndex(p => p.Equals(path, StringComparison.OrdinalIgnoreCase)), near, opened: _manager.CountOpen);
                });
                return new SearchResponse { Ok = true };
            }

            default:
                return new SearchResponse();
        }
    }

    /// <summary>The words the extension shows, in Gardens' language (the palette has no Spanish of its own for them).</summary>
    private static Dictionary<string, string> Texts() => new()
    {
        ["Title"] = Loc.Get("CmdPalTitle"),
        ["Subtitle"] = Loc.Get("CmdPalSubtitle"),
        ["Placeholder"] = Loc.Get("SearchPlaceholder"),
        ["Open"] = Loc.Get("CmdPalOpen"),
        ["Reveal"] = Loc.Get("CmdPalReveal"),
        ["QuickLook"] = Loc.Get("MagicLookTitle"),
        ["OpenLocation"] = Loc.Get("CmdPalOpenLocation"),
        ["CopyPath"] = Loc.Get("CmdPalCopyPath"),
        ["Fallback"] = Loc.Get("CmdPalFallback"),
        ["NoResults"] = Loc.Get("CmdPalNoResults"),
        ["NotRunning"] = Loc.Get("CmdPalNotRunning"),
        ["StartGardens"] = Loc.Get("CmdPalStartGardens"),
    };

    /// <summary>The top level of every portal, listed again when the listing is old. Runs on the server's thread.</summary>
    private List<GardenManager.SearchEntry> PortalEntries()
    {
        lock (_portalLock)
        {
            if (DateTime.UtcNow - _portalsListedAt < PortalListingAge) return _portalEntries;
            var portals = _ui.Invoke(_manager.SearchPortals);
            _portalEntries = portals
                .SelectMany(p => GardenManager.ListPortal(p.Garden, p.Folder, p.Where))
                .DistinctBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _portalsListedAt = DateTime.UtcNow;
            return _portalEntries;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
