using System.IO;
using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// "Always put files like this here": the rules one desktop item suggests, from the broadest that
/// still means "like this" (every file of its type, every shortcut to the same program or kind of
/// address) to the narrowest (this exact name).
/// </summary>
public static class RuleFromItem
{
    /// <param name="Text">What it matches, for the user (already in their language).</param>
    public sealed record Suggestion(string Text, SortRule Rule);

    /// <param name="target">What the item points to, if it's a shortcut (see <see cref="Native.ShortcutTarget"/>).</param>
    public static List<Suggestion> For(string path, bool isFolder, string? target)
    {
        var list = new List<Suggestion>();
        var name = Path.GetFileName(path.TrimEnd('\\'));
        if (string.IsNullOrEmpty(name)) return list;
        var ext = isFolder ? "" : Path.GetExtension(name).ToLowerInvariant();

        // Shortcuts: by what they open. A web or launcher address by its kind ("steam://…"), a program by its file.
        if (TargetPattern(target) is { } pattern)
            list.Add(new Suggestion(Loc.Format("RuleLikeTarget", pattern), new SortRule { Kind = RuleKind.Files, TargetPattern = pattern }));
        if (isFolder)
            list.Add(new Suggestion(Loc.Get("RuleLikeFolders"), new SortRule { Kind = RuleKind.Folders }));
        // Every file of its type. Not offered for a shortcut whose target is known: "every .lnk" would mean every shortcut.
        else if (ext.Length > 1 && (target is null || list.Count == 0))
            list.Add(new Suggestion(Loc.Format("RuleLikeExtension", ext), new SortRule { Kind = RuleKind.Files, Extensions = { ext } }));
        list.Add(new Suggestion(Loc.Format("RuleLikeName", name), new SortRule { ExactNames = name }));
        return list;
    }

    /// <summary>
    /// "steam://rungameid/570" → "steam://*"; "https://example.com/a" → "https://example.com/*";
    /// "C:\Games\x.exe -arg" → "C:\Games\x.exe*". Null if there's nothing to go on.
    /// </summary>
    internal static string? TargetPattern(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        target = target.Trim();
        var scheme = target.IndexOf("://", StringComparison.Ordinal);
        if (scheme > 1 && !target.Contains('\\'))
        {
            // Web addresses: the same site. Launcher addresses (steam://, com.epicgames.launcher://): the same launcher.
            var isWeb = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (!isWeb) return target[..(scheme + 3)] + "*";
            var hostEnd = target.IndexOf('/', scheme + 3);
            return (hostEnd < 0 ? target : target[..hostEnd]) + "/*";
        }
        // A program or file, then maybe its arguments: the program, with any arguments.
        var lower = target.ToLowerInvariant();
        foreach (var end in new[] { ".exe", ".bat", ".cmd", ".com", ".msc" })
        {
            var at = lower.IndexOf(end + " ", StringComparison.Ordinal);
            if (at >= 0) return target[..(at + end.Length)] + "*";
        }
        return target + "*";
    }
}
