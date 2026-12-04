using System.IO;
using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// Browsing inside a portal: which folders it may show (its own and the ones under it), the way
/// up, how each folder is viewed, and the live search filter.
/// </summary>
public static class PortalBrowsing
{
    /// <summary>Subfolder views kept per portal; the least recently used go first.</summary>
    public const int MaxFolderViews = 64;

    /// <summary>
    /// The most items a portal shows (folders first). The icon grid can't virtualize, and every item
    /// asks the shell for its name, type and icon: a folder of tens of thousands of files would freeze it.
    /// </summary>
    public const int MaxItems = 5000;

    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="root"/> or a folder under it. A portal only
    /// browses its own folder tree (Up stops at its folder).
    /// </summary>
    public static bool IsInside(string root, string path)
    {
        var r = Normalize(root);
        var p = Normalize(path);
        return string.Equals(p, r, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || (r.EndsWith(Path.DirectorySeparatorChar) && p.StartsWith(r, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsRoot(string root, string path) =>
        string.Equals(Normalize(root), Normalize(path), StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder above <paramref name="current"/>, or null at the portal's own folder.</summary>
    public static string? Parent(string root, string current)
    {
        if (IsRoot(root, current) || !IsInside(root, current)) return null;
        var parent = Path.GetDirectoryName(Normalize(current));
        return parent is not null && IsInside(root, parent) ? parent : null;
    }

    /// <summary>"Portal › Sub › Folder": where a portal is, for its title bar.</summary>
    public static string Breadcrumb(string root, string current, string title)
    {
        if (IsRoot(root, current) || !IsInside(root, current)) return title;
        var parts = Path.GetRelativePath(Normalize(root), Normalize(current)).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        // Deep down, the folders in between give way to "…" (the full path is in the tooltip).
        return parts.Length <= 2
            ? title + " › " + string.Join(" › ", parts)
            : title + " › … › " + parts[^1];
    }

    /// <summary>How <paramref name="folder"/> is shown: the portal's own settings for its folder, else what was chosen there before, else like the portal's folder.</summary>
    public static (PortalView View, int IconSize, List<double>? Columns) ViewFor(GardenModel g, string folder)
    {
        if (g.PortalPath is null || IsRoot(g.PortalPath, folder)) return (g.View, g.IconSize, g.ColumnWidths);
        var saved = g.FolderViews.FirstOrDefault(v => string.Equals(Normalize(v.Path), Normalize(folder), StringComparison.OrdinalIgnoreCase));
        return saved is null ? (g.View, g.IconSize, null) : (saved.View, saved.IconSize, saved.ColumnWidths);
    }

    /// <summary>Remembers how <paramref name="folder"/> is shown (the portal's own folder: its settings).</summary>
    public static void Remember(GardenModel g, string folder, PortalView view, int iconSize, List<double>? columns)
    {
        if (g.PortalPath is null || IsRoot(g.PortalPath, folder))
        {
            g.View = view;
            g.IconSize = iconSize;
            g.ColumnWidths = columns;
            return;
        }
        g.FolderViews.RemoveAll(v => string.Equals(Normalize(v.Path), Normalize(folder), StringComparison.OrdinalIgnoreCase));
        g.FolderViews.Add(new PortalFolderView { Path = Normalize(folder), View = view, IconSize = iconSize, ColumnWidths = columns });
        if (g.FolderViews.Count > MaxFolderViews) g.FolderViews.RemoveRange(0, g.FolderViews.Count - MaxFolderViews);
    }

    /// <summary>
    /// The live search: every word typed must be in the name (any case, any order). Nothing typed
    /// shows everything.
    /// </summary>
    public static bool Matches(string name, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        foreach (var word in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (name.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) < 0) return false;
        return true;
    }

    private static string Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return full.Length > 3 ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        }
        catch
        {
            return path.TrimEnd('\\', '/');
        }
    }
}
