namespace Huma.Core;

/// <summary>
/// The desktop pages, shared between modules. The gardens module owns them (it makes, names and
/// switches pages) and publishes them here; other modules (docks) show things on some pages only.
/// With the gardens module off there are no pages, and everything shows.
/// </summary>
public static class DesktopPages
{
    /// <summary>The pages' names as shown ("Page 2" when not named); empty when no module offers pages.</summary>
    public static IReadOnlyList<string> Names { get; private set; } = Array.Empty<string>();

    /// <summary>The page shown now (an index into <see cref="Names"/>).</summary>
    public static int Current { get; private set; }

    /// <summary>The pages, their names or the page shown changed.</summary>
    public static event Action? Changed;

    /// <summary>A page was deleted (its index): what was on it moves to the page before it, as gardens do.</summary>
    public static event Action<int>? Deleted;

    /// <summary>The pages as they are now (called by the module that owns them).</summary>
    public static void Publish(IReadOnlyList<string> names, int current)
    {
        current = names.Count == 0 ? 0 : Math.Clamp(current, 0, names.Count - 1);
        if (current == Current && names.SequenceEqual(Names)) return;
        Names = names.ToArray();
        Current = current;
        Changed?.Invoke();
    }

    /// <summary>Page <paramref name="page"/> was deleted; publish the pages left afterwards.</summary>
    public static void PageDeleted(int page) => Deleted?.Invoke(page);

    /// <summary>No pages any more (the gardens module stopped): everything shows.</summary>
    public static void Clear() => Publish(Array.Empty<string>(), 0);

    /// <summary>
    /// Whether something limited to the pages <paramref name="only"/> shows on page
    /// <paramref name="current"/> of <paramref name="count"/>. Shown when unlimited, when there are no
    /// pages, and when none of its pages exist (it's never lost).
    /// </summary>
    public static bool Shows(IReadOnlyCollection<int>? only, int current, int count)
    {
        if (only is not { Count: > 0 } || count == 0) return true;
        if (only.Contains(current)) return true;
        return !only.Any(p => p >= 0 && p < count);
    }

    /// <summary>
    /// A list of pages after page <paramref name="deleted"/> went: that page becomes the one before it
    /// (the next one, for the first), the later ones move down by one.
    /// </summary>
    public static List<int>? AfterDelete(List<int>? pages, int deleted)
    {
        if (pages is null) return null;
        var into = deleted == 0 ? 0 : deleted - 1;
        return pages.Select(p => p == deleted ? into : p > deleted ? p - 1 : p).Distinct().Order().ToList();
    }
}
