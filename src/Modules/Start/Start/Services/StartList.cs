using System.Globalization;
using System.Text;
using Start.Models;

namespace Start.Services;

/// <summary>Something the Start menu lists: a heading, an app or a folder of apps.</summary>
internal abstract record StartEntry(string Key);

/// <summary>A heading: "All", "#" or a letter.</summary>
internal sealed record StartHeading(string Text) : StartEntry("heading:" + Text);

/// <summary>An app, marked New if installed since the menu last looked.</summary>
internal sealed record StartApp(InstalledApp App, bool IsNew) : StartEntry(App.Id);

/// <summary>A Start menu folder and its apps (by name).</summary>
internal sealed record StartFolder(string Name, IReadOnlyList<StartApp> Apps) : StartEntry(StartList.FolderPrefix + Name)
{
    public bool IsNew => Apps.Any(a => a.IsNew);
}

/// <summary>What the Start menu shows, in which order, and what a search finds. No user interface here.</summary>
internal static class StartList
{
    public const string FolderPrefix = "folder:";
    public const string Symbols = "#";

    /// <summary>Names compared as people read them: case and accents aside, in the user's language.</summary>
    public static readonly StringComparer Names = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    public static string NameOf(StartEntry entry) => entry switch
    {
        StartApp a => a.App.Name,
        StartFolder f => f.Name,
        StartHeading h => h.Text,
        _ => "",
    };

    /// <summary>The top level: the folders (their apps inside, by name) and the apps in none.</summary>
    public static List<StartEntry> Items(IEnumerable<InstalledApp> apps, ICollection<string> newApps)
    {
        var all = apps.ToList();
        var items = new List<StartEntry>();
        foreach (var folder in all.Where(a => a.Folder is not null).GroupBy(a => a.Folder!, Names))
            items.Add(new StartFolder(folder.Key, folder.OrderBy(a => a.Name, Names).Select(a => new StartApp(a, newApps.Contains(a.Id))).ToList()));
        items.AddRange(all.Where(a => a.Folder is null).Select(a => new StartApp(a, newApps.Contains(a.Id))));
        return items;
    }

    /// <summary>
    /// The heading a name goes under: its first letter without accents (A to Z), a letter of
    /// another alphabet as it is, and "#" for numbers and symbols.
    /// </summary>
    public static string Letter(string name)
    {
        var first = name.TrimStart().Normalize(NormalizationForm.FormD).FirstOrDefault();
        if (first == default || !char.IsLetter(first)) return Symbols;
        return char.ToUpper(first, CultureInfo.CurrentCulture).ToString();
    }

    /// <summary>Alphabetical: an "All" heading, then "#", then a heading per letter, each followed by its items.</summary>
    public static List<StartEntry> Alphabetical(IEnumerable<StartEntry> items, string allHeading)
    {
        var list = new List<StartEntry> { new StartHeading(allHeading) };
        string? current = null;
        foreach (var item in items.OrderBy(i => Letter(NameOf(i)) == Symbols ? 0 : 1).ThenBy(i => Letter(NameOf(i)), Names).ThenBy(NameOf, Names))
        {
            var letter = Letter(NameOf(item));
            if (letter != current) list.Add(new StartHeading(current = letter));
            list.Add(item);
        }
        return list;
    }

    /// <summary>The user's order: what's saved there (and still installed), then the rest by name.</summary>
    public static List<StartEntry> UserDefined(IEnumerable<StartEntry> items, IEnumerable<string> order)
    {
        var byKey = new Dictionary<string, StartEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items) byKey.TryAdd(item.Key, item);
        var list = new List<StartEntry>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in order)
            if (byKey.TryGetValue(key, out var item) && placed.Add(key)) list.Add(item);
        list.AddRange(byKey.Values.Where(i => !placed.Contains(i.Key)).OrderBy(i => i is StartApp { IsNew: true } ? 1 : 0).ThenBy(NameOf, Names));
        return list;
    }

    /// <summary>
    /// Catches up with the apps installed now: the ones not seen before are marked New (but not on
    /// the very first look, when all of them would be), and the ones gone are forgotten. True: the
    /// settings changed (to be saved).
    /// </summary>
    public static bool Track(StartSettings settings, IEnumerable<InstalledApp> apps)
    {
        var now = new HashSet<string>(apps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(settings.Known, StringComparer.OrdinalIgnoreCase);
        var changed = false;
        if (known.Count > 0)
            foreach (var id in now)
                if (!known.Contains(id) && !settings.NewApps.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    settings.NewApps.Add(id);
                    changed = true;
                }
        if (!now.SetEquals(known))
        {
            settings.Known = now.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
            changed = true;
        }
        changed |= settings.NewApps.RemoveAll(id => !now.Contains(id)) > 0;
        changed |= settings.UserOrder.RemoveAll(key => !key.StartsWith(FolderPrefix, StringComparison.Ordinal) && !now.Contains(key)) > 0;
        return changed;
    }

    /// <summary>An app was opened: it's no longer new. True: that changed something.</summary>
    public static bool Opened(StartSettings settings, string id) =>
        settings.NewApps.RemoveAll(n => n.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>
    /// Drags <paramref name="key"/> to <paramref name="index"/> among <paramref name="shown"/> (the
    /// user-defined order as shown, headings aside): that becomes the saved order, and what was
    /// moved is no longer new.
    /// </summary>
    public static void Move(StartSettings settings, IEnumerable<StartEntry> shown, string key, int index)
    {
        var items = shown.Where(e => e is not StartHeading).ToList();
        var keys = items.Select(e => e.Key).ToList();
        var from = keys.FindIndex(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (from < 0) return;
        keys.RemoveAt(from);
        if (index > from) index--;
        keys.Insert(Math.Clamp(index, 0, keys.Count), key);
        settings.UserOrder = keys;
        var moved = items[from];
        Opened(settings, moved.Key);
        if (moved is StartFolder folder)
            foreach (var app in folder.Apps) Opened(settings, app.App.Id);
    }

    /// <summary>
    /// The apps whose names match <paramref name="query"/>: those starting with it first, then
    /// those with a word starting with it, then those with it anywhere, then those whose words'
    /// initials start with it ("vsc": Visual Studio Code). Case and accents don't matter.
    /// </summary>
    public static List<InstalledApp> Find(IEnumerable<InstalledApp> apps, string query) => Find(apps, a => a.Name, query);

    /// <summary>Anything with a name, matched and ordered as <see cref="Find(IEnumerable{InstalledApp}, string)"/> does apps.</summary>
    public static List<T> Find<T>(IEnumerable<T> items, Func<T, string> name, string query)
    {
        query = query.Trim();
        if (query.Length == 0) return new List<T>();
        return items
            .Select(i => (Item: i, Score: Score(name(i), query)))
            .Where(m => m.Score >= 0)
            .OrderBy(m => m.Score).ThenBy(m => name(m.Item), Names)
            .Select(m => m.Item)
            .ToList();
    }

    private static int Score(string name, string query)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        if (compare.IsPrefix(name, query, loose)) return 0;
        var words = name.Split(new[] { ' ', '-', '_', '.', '(', ')', '&', '+' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => compare.IsPrefix(w, query, loose))) return 1;
        if (compare.IndexOf(name, query, loose) >= 0) return 2;
        var initials = string.Concat(words.Select(w => w[0]));
        return query.Length > 1 && compare.IsPrefix(initials, query, loose) ? 3 : -1;
    }
}
