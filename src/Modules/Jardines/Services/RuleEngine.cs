using System.IO;
using System.Text.RegularExpressions;
using Jardines.Models;

namespace Jardines.Services;

/// <summary>Decides which garden a desktop item goes to, from the rules in priority order.</summary>
public static class RuleEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>What rules look at, read once per item.</summary>
    /// <param name="Target">What a shortcut points to (see <see cref="Native.ShortcutTarget"/>); null for other items, or when no rule needs it.</param>
    public sealed record Facts(string Name, bool IsFolder, long SizeBytes, DateTime Modified, string? Target = null)
    {
        public string Extension => IsFolder ? "" : Path.GetExtension(Name).ToLowerInvariant();
    }

    /// <param name="withTarget">Also read what a shortcut points to (only rules on targets need it).</param>
    public static Facts? Read(string path, bool withTarget = false)
    {
        try
        {
            if (Directory.Exists(path))
                return new Facts(Path.GetFileName(path.TrimEnd('\\')), true, 0, Directory.GetLastWriteTime(path));
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                var target = withTarget && Native.ShortcutTarget.IsShortcut(path) ? Native.ShortcutTarget.Read(path) : null;
                return new Facts(info.Name, false, info.Length, info.LastWriteTime, target);
            }
        }
        catch
        {
            // Gone or not readable: no rule applies.
        }
        return null;
    }

    /// <summary>A rule needs at least one real condition; "any item" alone would swallow the desktop.</summary>
    public static bool HasConditions(SortRule r) =>
        r.Kind != RuleKind.Any || r.Extensions.Count > 0 || !string.IsNullOrWhiteSpace(r.NamePattern) ||
        !string.IsNullOrWhiteSpace(r.Regex) || !string.IsNullOrWhiteSpace(r.ExactNames) ||
        !string.IsNullOrWhiteSpace(r.TargetPattern) || r.MinSizeKB is not null || r.MaxSizeKB is not null ||
        r.ModifiedWithinDays is not null || r.OlderThanDays is not null;

    public static bool Matches(SortRule r, Facts f, DateTime now)
    {
        if (!r.Enabled || !HasConditions(r)) return false;

        if (r.Kind == RuleKind.Files && f.IsFolder) return false;
        if (r.Kind == RuleKind.Folders && !f.IsFolder) return false;
        if (r.Extensions.Count > 0 && !r.Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(r.NamePattern) && !MatchesWildcards(r.NamePattern, f.Name)) return false;
        if (!string.IsNullOrWhiteSpace(r.Regex) && !MatchesRegex(r.Regex, f.Name)) return false;
        if (!string.IsNullOrWhiteSpace(r.ExactNames) && !MatchesExactName(r.ExactNames, f.Name)) return false;
        if (!string.IsNullOrWhiteSpace(r.TargetPattern) && (f.Target is null || !MatchesWildcards(r.TargetPattern, f.Target))) return false;

        // Size limits only make sense for files.
        if ((r.MinSizeKB is not null || r.MaxSizeKB is not null) && f.IsFolder) return false;
        if (r.MinSizeKB is { } min && f.SizeBytes < min * 1024) return false;
        if (r.MaxSizeKB is { } max && f.SizeBytes > max * 1024) return false;

        var age = now - f.Modified;
        if (r.ModifiedWithinDays is { } within && age > TimeSpan.FromDays(within)) return false;
        if (r.OlderThanDays is { } older && age < TimeSpan.FromDays(older)) return false;
        return true;
    }

    /// <summary>The first enabled rule (in priority order) that matches and whose garden still exists.</summary>
    public static SortRule? FirstMatch(IEnumerable<SortRule> rules, Facts f, DateTime now, Func<Guid, bool> gardenExists) =>
        rules.FirstOrDefault(r => gardenExists(r.Garden) && Matches(r, f, now));

    /// <summary>Whether any rule that is on looks at shortcut targets (reading them costs a little).</summary>
    public static bool NeedsTargets(IEnumerable<SortRule> rules) =>
        rules.Any(r => r.Enabled && !string.IsNullOrWhiteSpace(r.TargetPattern));

    /// <summary>"Notes.txt;Steam": the whole name, or the name without its extension, ignoring case.</summary>
    public static bool MatchesExactName(string names, string name)
    {
        var bare = Path.GetFileNameWithoutExtension(name);
        foreach (var n in names.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || string.Equals(n, bare, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>"invoice*;*report*" — any of the patterns, against the whole name, ignoring case.</summary>
    public static bool MatchesWildcards(string patterns, string name)
    {
        foreach (var range in patterns.AsSpan().SplitAny(";,"))
            if (patterns.AsSpan(range).Trim() is { Length: > 0 } pattern && Fits(pattern, name)) return true;
        return false;
    }

    /// <summary>* is anything, ? any one character. Goes back only to the last *, so no pattern takes long.</summary>
    private static bool Fits(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name)
    {
        int p = 0, n = 0, star = -1, from = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == '*') (star, from) = (p++, n);
            else if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(name[n]))) { p++; n++; }
            else if (star >= 0) (p, n) = (star + 1, ++from);
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    public static bool MatchesRegex(string pattern, string name)
    {
        try
        {
            return System.Text.RegularExpressions.Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (ArgumentException)
        {
            return false; // invalid pattern: the settings window points it out
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.None, RegexTimeout);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Turns the per-garden extension lists of older versions into rules (keeping their order).</summary>
    public static List<SortRule> FromLegacy(GardenModel garden)
    {
        var rules = new List<SortRule>();
        if (garden.AutoCollect is not { Count: > 0 } legacy) return rules;
        var extensions = legacy.Where(r => r != "folder").ToList();
        if (extensions.Count > 0) rules.Add(new SortRule { Garden = garden.Id, Kind = RuleKind.Files, Extensions = extensions });
        if (legacy.Contains("folder")) rules.Add(new SortRule { Garden = garden.Id, Kind = RuleKind.Folders });
        return rules;
    }

    /// <summary>A short description for the list of rules.</summary>
    public static string Describe(SortRule r, string gardenTitle)
    {
        var parts = new List<string>();
        if (r.Kind == RuleKind.Files) parts.Add(Loc.Get("RuleKindFiles"));
        if (r.Kind == RuleKind.Folders) parts.Add(Loc.Get("RuleKindFolders"));
        if (r.Extensions.Count > 0) parts.Add(string.Join(" ", r.Extensions));
        if (!string.IsNullOrWhiteSpace(r.NamePattern)) parts.Add($"\"{r.NamePattern}\"");
        if (!string.IsNullOrWhiteSpace(r.Regex)) parts.Add($"/{r.Regex}/");
        if (!string.IsNullOrWhiteSpace(r.ExactNames)) parts.Add(Loc.Format("RuleExactShort", r.ExactNames));
        if (!string.IsNullOrWhiteSpace(r.TargetPattern)) parts.Add(Loc.Format("RuleTargetShort", r.TargetPattern));
        if (r.MinSizeKB is { } min) parts.Add($"≥ {FormatKB(min)}");
        if (r.MaxSizeKB is { } max) parts.Add($"≤ {FormatKB(max)}");
        if (r.ModifiedWithinDays is { } within) parts.Add(Loc.Format("RuleWithinDaysShort", within));
        if (r.OlderThanDays is { } older) parts.Add(Loc.Format("RuleOlderDaysShort", older));
        var what = parts.Count > 0 ? string.Join(", ", parts) : Loc.Get("RuleNoConditions");
        var label = r.Label is { } l and not ItemLabel.None ? " " + Loc.Format("RuleLabelShort", ItemLabels.Name(l)) : "";
        return $"{what} → {gardenTitle}{label}";
    }

    private static string FormatKB(long kb) => kb >= 1024 * 1024 ? $"{kb / (1024.0 * 1024):0.#} GB" : kb >= 1024 ? $"{kb / 1024.0:0.#} MB" : $"{kb} KB";
}
