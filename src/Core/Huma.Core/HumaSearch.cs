namespace Huma.Core;

/// <summary>
/// Something HUMA can do or show, found by typing: a command, a settings section, a dock's tab, a
/// widget, a magic wheel, a virtual desktop, a garden page. Modules offer theirs through
/// <see cref="HumaSearch.AddSource"/>; the Start menu's search and the Command Palette find them.
/// </summary>
/// <param name="Id">Stable while HUMA runs ("command:magicwheel.open", "settings:docks"), to run it later by.</param>
/// <param name="Title">What it is, in the interface language.</param>
/// <param name="Subtitle">Where it is or what it belongs to ("Docks", "Bottom dock"); may be empty.</param>
/// <param name="Glyph">An icon from Segoe Fluent Icons.</param>
/// <param name="Kind">What sort it is, as <see cref="HumaSearch.KindName"/> names it: command, settings, desktop, dock, widget, magicwheel, magictabs, page.</param>
/// <param name="Run">Does it, on the UI thread.</param>
public sealed record HumaFind(string Id, string Title, string Subtitle, string Glyph, string Kind, Action Run);

/// <summary>Everything modules offer to searches, and how a search orders it.</summary>
public static class HumaSearch
{
    private static readonly List<(string Name, Func<IEnumerable<HumaFind>> List)> Sources = new();

    /// <summary>
    /// Offers what <paramref name="list"/> gives (asked on the UI thread at each search, so it is
    /// always current). Adding a name again replaces it.
    /// </summary>
    public static void AddSource(string name, Func<IEnumerable<HumaFind>> list)
    {
        RemoveSource(name);
        Sources.Add((name, list));
    }

    /// <summary>Takes a module's offer back (it stopped).</summary>
    public static void RemoveSource(string name) => Sources.RemoveAll(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Everything on offer now, in the sources' order. UI thread.</summary>
    public static List<HumaFind> All()
    {
        var all = new List<HumaFind>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, list) in Sources.ToList())
        {
            try
            {
                foreach (var item in list())
                    if (ids.Add(item.Id)) all.Add(item);
            }
            catch (Exception ex)
            {
                Log.Error($"The search source {name} failed", ex);
            }
        }
        return all;
    }

    /// <summary>What matches <paramref name="query"/>, best first; an empty query: everything, as offered. UI thread.</summary>
    public static List<HumaFind> Find(string query, int max) => Rank(All(), query, max);

    /// <summary>Runs what <paramref name="id"/> names, if it's still on offer. UI thread.</summary>
    public static bool Run(string id)
    {
        if (All().Find(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } found) return false;
        try
        {
            found.Run();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Running {id} from a search failed", ex);
            return false;
        }
    }

    /// <summary>
    /// The items matching <paramref name="query"/>: titles starting with it first, then a word of the
    /// title starting with it, then titles containing it, then those where every word typed is found
    /// in the title or the subtitle ("dock clock" finds the clock widget of a dock), then titles
    /// matching less closely (<see cref="TextMatch"/>: initials, letters in order, and one letter
    /// off only when nothing matches better). In the order given within each.
    /// </summary>
    public static List<HumaFind> Rank(IEnumerable<HumaFind> items, string query, int max)
    {
        var q = query.Trim();
        if (q.Length == 0) return items.Take(max).ToList();
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = items
            .Select((item, order) => (Item: item, Order: order, Score: Score(item, q, words)))
            .Where(m => m.Score >= 0)
            .ToList();
        const int typo = TextMatch.Typo + 1;
        if (found.Any(m => m.Score < typo)) found.RemoveAll(m => m.Score >= typo);
        return found
            .OrderBy(m => m.Score).ThenBy(m => m.Order)
            .Take(max)
            .Select(m => m.Item)
            .ToList();
    }

    private static int Score(HumaFind item, string query, string[] words)
    {
        var score = TextMatch.Score(item.Title, query);
        if (score is >= TextMatch.Start and <= TextMatch.Inside) return score;
        var text = item.Title + " " + item.Subtitle + " " + KindName(item.Kind);
        if (words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase))) return 3;
        return score == TextMatch.None ? -1 : score + 1;
    }

    /// <summary>A kind's name, shown beside results ("Settings", "Widget").</summary>
    public static string KindName(string kind) =>
        kind.Length == 0 ? "" : Loc.Get("HumaFindKind" + char.ToUpperInvariant(kind[0]) + kind[1..]);

    /// <summary>The kinds, with the glyph each is shown with when an item has none of its own.</summary>
    public static readonly IReadOnlyDictionary<string, string> KindGlyphs = new Dictionary<string, string>
    {
        ["command"] = "", ["settings"] = "", ["desktop"] = "", ["dock"] = "",
        ["widget"] = "", ["magicwheel"] = "", ["page"] = "", ["magictabs"] = "\uE8A9",
    };
}
