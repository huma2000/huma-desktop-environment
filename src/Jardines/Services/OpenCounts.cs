namespace Jardines.Services;

/// <summary>
/// How often items were opened (from gardens, peek or search), for "sort by times opened". Only
/// counts are kept, by path, and the list stays small: the least opened go first.
/// </summary>
public static class OpenCounts
{
    /// <summary>Items remembered at most; past it, the least opened are forgotten.</summary>
    public const int MaxEntries = 2000;

    public static void Count(Dictionary<string, int> counts, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        counts[path] = counts.TryGetValue(path, out var n) && n < int.MaxValue ? n + 1 : Math.Max(n, 1);
        if (counts.Count > MaxEntries) Trim(counts, MaxEntries * 9 / 10);
    }

    /// <summary>An item was renamed or moved: its count goes with it.</summary>
    public static void Rename(Dictionary<string, int> counts, string oldPath, string newPath)
    {
        if (!counts.Remove(oldPath, out var n)) return;
        counts[newPath] = counts.GetValueOrDefault(newPath) + n;
    }

    public static int Of(IReadOnlyDictionary<string, int> counts, string path) => counts.GetValueOrDefault(path);

    /// <summary>A copy that ignores case (as Windows paths do), without nonsense entries, within the limit.</summary>
    public static Dictionary<string, int> Clean(Dictionary<string, int>? counts)
    {
        var clean = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (counts is null) return clean;
        foreach (var (path, n) in counts)
            if (!string.IsNullOrWhiteSpace(path) && n > 0) clean[path] = Math.Max(n, clean.GetValueOrDefault(path));
        if (clean.Count > MaxEntries) Trim(clean, MaxEntries);
        return clean;
    }

    private static void Trim(Dictionary<string, int> counts, int keep)
    {
        foreach (var path in counts.OrderBy(kv => kv.Value).Take(counts.Count - keep).Select(kv => kv.Key).ToList())
            counts.Remove(path);
    }
}
