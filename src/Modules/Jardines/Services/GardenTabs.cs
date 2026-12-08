using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// Combining gardens into one tabbed garden (drop a garden on another's title bar) and taking a
/// tab out into a garden of its own (drag it out onto the desktop). Only the model changes here;
/// <see cref="GardenManager"/> opens and closes the windows and moves the icons.
/// </summary>
public static class GardenTabs
{
    /// <summary>
    /// Moves every tab of <paramref name="source"/> into <paramref name="target"/>, after its own.
    /// Unnamed tabs are named after their garden, a tab keeps its garden's color when the two
    /// differ, and the rules that sent items to <paramref name="source"/> now send them to its tab
    /// in <paramref name="target"/>. The shown tab of <paramref name="target"/> stays the same.
    /// </summary>
    /// <param name="tabName">Name of a tab of <paramref name="source"/> by index (used when it has no name).</param>
    public static void Merge(GardenModel source, GardenModel target, List<SortRule> rules, Func<int, string> tabName)
    {
        if (source == target) return;
        source.Normalize();
        target.Normalize();

        if (target.Tabs.Count == 1 && string.IsNullOrWhiteSpace(target.Tabs[0].Name)) target.Tabs[0].Name = target.Title;
        var shownInSource = source.Tabs[source.ActiveTab];
        var colorDiffers = !string.Equals(source.Color, target.Color, StringComparison.OrdinalIgnoreCase);
        var names = source.Tabs.Select((t, i) => string.IsNullOrWhiteSpace(t.Name)
            ? source.Tabs.Count == 1 ? source.Title : $"{source.Title} · {tabName(i)}"
            : t.Name).ToList();

        var already = new HashSet<string>(target.AllItems, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < source.Tabs.Count; i++)
        {
            var tab = source.Tabs[i];
            tab.Name = names[i];
            if (tab.Color is null && colorDiffers) tab.Color = source.Color;
            tab.Items.RemoveAll(item => !already.Add(item)); // an item belongs to one tab only
            target.Tabs.Add(tab);
        }
        source.Tabs.Clear();

        foreach (var rule in rules.Where(r => r.Garden == source.Id))
        {
            rule.Garden = target.Id;
            rule.Tab ??= shownInSource.Id; // "the tab shown" of a garden that's now a tab
        }
    }

    /// <summary>
    /// Takes tab <paramref name="index"/> out of <paramref name="f"/> into a new garden that looks
    /// like it (in the tab's color, if it has one), titled after the tab. Its rules follow it.
    /// Returns null when <paramref name="f"/> has a single tab (there's nothing to take out).
    /// </summary>
    public static GardenModel? Split(GardenModel f, int index, Func<int, string> tabName)
    {
        f.Normalize();
        if (f.Kind != GardenKind.Standard || f.Tabs.Count < 2 || index < 0 || index >= f.Tabs.Count) return null;

        var tab = f.Tabs[index];
        var shown = f.Tabs[f.ActiveTab];
        var g = new GardenModel
        {
            Title = string.IsNullOrWhiteSpace(tab.Name) ? tabName(index) : tab.Name,
            Kind = GardenKind.Standard,
            Page = f.Page,
            Overflow = f.Overflow,
        };
        GardenStyle.Of(f).ApplyTo(g);
        if (tab.Color is { } color) g.Color = color;

        f.Tabs.RemoveAt(index);
        f.ActiveTab = tab == shown ? Math.Min(index, f.Tabs.Count - 1) : f.Tabs.IndexOf(shown);
        tab.Name = "";
        tab.Color = null;
        g.Tabs.Add(tab);
        return g;
    }

    /// <summary>After <see cref="Split"/>: the rules for the tab that left now send items to its new garden.</summary>
    public static void MoveRules(GardenModel from, GardenModel to, List<SortRule> rules)
    {
        var tabs = to.Tabs.Select(t => t.Id).ToHashSet();
        foreach (var rule in rules.Where(r => r.Garden == from.Id && r.Tab is { } t && tabs.Contains(t)))
            rule.Garden = to.Id;
    }
}
