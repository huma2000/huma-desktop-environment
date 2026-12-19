using System.IO;
using System.Windows;
using Gardens.Models;

namespace Gardens.Services;

/// <summary>One kind of garden the setup wizard offers, and the rule that fills it.</summary>
/// <param name="Key">Stable id (also the start of its translation keys: "Setup{Key}").</param>
/// <param name="Color">The garden's color (a palette value).</param>
public sealed record SetupCategory(string Key, string Color, RuleKind Kind, params string[] Extensions)
{
    /// <summary>The rule that sends this kind of item to <paramref name="garden"/>.</summary>
    public SortRule RuleFor(Guid garden) => new() { Garden = garden, Kind = Kind, Extensions = Extensions.ToList() };

    public string Title => Loc.Get("Setup" + Key);

    /// <summary>Windows' own icons (This PC, the Recycle Bin…): not files, so there's no rule for them.</summary>
    public bool Windows => Key == "Windows";
}

/// <summary>A garden the wizard will create: its kind, title and the desktop items going into it.</summary>
public sealed record SetupGarden(SetupCategory Category, string Title, IReadOnlyList<string> Items);

/// <summary>Where a new garden goes, in DIPs relative to the monitor's work area.</summary>
public readonly record struct SetupSlot(double X, double Y, double Width, double Height, bool Scroll);

/// <summary>
/// The first-run setup: sorts what's on the desktop now into a few gardens by kind (folders,
/// apps, web links, documents…). Kinds are tried in order and the first match wins, with the same
/// matching the sorting rules use, so the rules created with the gardens keep sorting new items the
/// same way.
/// </summary>
public static class DesktopSetup
{
    public static readonly SetupCategory[] Categories =
    {
        new("Windows", "#2B3A4A", RuleKind.Any),
        new("Folders", "#6B4A12", RuleKind.Folders),
        new("Apps", "#1E3A5F", RuleKind.Files, ".lnk", ".appref-ms", ".exe"),
        new("Links", "#1E5555", RuleKind.Files, ".url", ".website"),
        new("Documents", "#202020", RuleKind.Files,
            ".pdf", ".doc", ".docx", ".docm", ".odt", ".rtf", ".txt", ".md", ".xls", ".xlsx", ".xlsm", ".ods", ".csv",
            ".ppt", ".pptx", ".odp", ".epub", ".one", ".xps", ".oxps"),
        new("Images", "#3B1E5F", RuleKind.Files,
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".avif", ".svg", ".tif", ".tiff",
            ".ico", ".psd", ".raw", ".dng"),
        new("Media", "#5F1E2A", RuleKind.Files,
            ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".mp4", ".m4v", ".mkv", ".avi", ".mov",
            ".wmv", ".webm"),
        new("Archives", "#1E4D2B", RuleKind.Files, ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".msi", ".msix"),
        // Last: every other file.
        new("Other", "auto", RuleKind.Files),
    };

    /// <summary>The first kind this item belongs to (null: none, e.g. it can't be read).</summary>
    public static SetupCategory? Classify(RuleEngine.Facts facts, DateTime now) =>
        Categories.FirstOrDefault(c => !c.Windows && RuleEngine.Matches(c.RuleFor(Guid.Empty), facts, now));

    /// <summary>
    /// Groups desktop items by kind, in <see cref="Categories"/> order, keeping each kind's items in
    /// name order. Every kind is listed, empty or not (the wizard shows empty ones as unavailable).
    /// </summary>
    /// <param name="windows">Those of <paramref name="paths"/> that are Windows' own icons though they have a path (<see cref="IsWindowsIcon"/>).</param>
    public static List<(SetupCategory Category, List<string> Items)> Group(IEnumerable<string> paths, Func<string, RuleEngine.Facts?> read, DateTime now, IReadOnlyCollection<string>? windows = null)
    {
        var groups = Categories.ToDictionary(c => c, _ => new List<string>());
        foreach (var path in paths)
        {
            if (path.StartsWith("::", StringComparison.Ordinal) || windows?.Contains(path) == true)
            {
                groups[Categories[0]].Add(path); // This PC, the Recycle Bin, Network, the user's folder…
                continue;
            }
            if (read(path) is not { } facts || Classify(facts, now) is not { } category) continue;
            groups[category].Add(path);
        }
        return Categories
            .Select(c => (c, groups[c].OrderBy(p => Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase).ToList()))
            .ToList();
    }

    /// <summary>
    /// Whether an icon on the desktop is one Windows puts there, not something kept in a desktop
    /// folder: This PC, the Recycle Bin… ("::{…}"), and the user's own folder, which goes by its path.
    /// </summary>
    public static bool IsWindowsIcon(string name, params string[] desktops)
    {
        if (name.StartsWith("::", StringComparison.Ordinal)) return true;
        if (!Path.IsPathFullyQualified(name)) return false;
        var folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(name));
        return !desktops.Any(d => string.Equals(Path.TrimEndingDirectorySeparator(d), folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Desktop items (this user's and the shared desktop) that could go into a garden.</summary>
    public static IEnumerable<string> DesktopItems()
    {
        foreach (var folder in new[] { DesktopPaths.UserDesktop, DesktopPaths.PublicDesktop })
        {
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(folder).ToList(); }
            catch { continue; } // missing or not readable
            foreach (var p in entries)
                if (IsSortable(p)) yield return p;
        }
    }

    /// <summary>Not hidden or system files (desktop.ini), and not Office's "~$" lock files.</summary>
    public static bool IsSortable(string path)
    {
        if (Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal)) return false;
        try { return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
        catch { return false; }
    }

    public const double GardenWidth = 300, GardenHeight = 230, MinHeight = 120, Margin = 24, Gap = 16;

    /// <summary>
    /// Lays <paramref name="count"/> gardens out in rows across a work area of the given size (DIPs),
    /// left to right from the top-left corner. One row: the usual height, and they grow as icons
    /// arrive. Several rows: each row gets an equal share of the height and the gardens scroll, so
    /// they never grow into the row below. With gardens there already (<paramref name="taken"/>,
    /// in the same DIPs), the new ones go where there's none, smaller if that's what fits.
    /// </summary>
    public static List<SetupSlot> Layout(int count, double workWidth, double workHeight, IReadOnlyList<Rect>? taken = null)
    {
        var slots = new List<SetupSlot>();
        if (count <= 0) return slots;
        var columns = Math.Max(1, (int)((workWidth - 2 * Margin + Gap) / (GardenWidth + Gap)));
        if (taken is { Count: > 0 })
        {
            foreach (var height in new[] { GardenHeight, 180, MinHeight })
            {
                slots.Clear();
                for (var y = Margin; y + height <= workHeight - Margin && slots.Count < count; y += height + Gap)
                    for (var column = 0; column < columns && slots.Count < count; column++)
                    {
                        var spot = new Rect(Margin + column * (GardenWidth + Gap), y, GardenWidth, height);
                        if (!taken.Any(t => t.IntersectsWith(spot))) slots.Add(new SetupSlot(spot.X, spot.Y, spot.Width, spot.Height, Scroll: true));
                    }
                if (slots.Count == count) return slots;
            }
            slots.Clear(); // a full screen: laid out as if it were empty
        }
        var rows = (count + columns - 1) / columns;
        var rowHeight = rows == 1
            ? GardenHeight
            : Math.Max(MinHeight, Math.Floor((workHeight - 2 * Margin - (rows - 1) * Gap) / rows));
        for (var i = 0; i < count; i++)
        {
            var row = i / columns;
            var column = i % columns;
            slots.Add(new SetupSlot(Margin + column * (GardenWidth + Gap), Margin + row * (rowHeight + Gap),
                GardenWidth, rowHeight, Scroll: rows > 1));
        }
        return slots;
    }
}
