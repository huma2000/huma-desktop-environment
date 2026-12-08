using System.IO;

namespace Jardines.Services;

/// <summary>
/// Items quick-hide leaves on the desktop: name patterns separated by ";" with * and ? wildcards,
/// matched against the name the desktop shows. A pattern without an extension also matches the
/// name with one ("Steam" matches "Steam.lnk"), since the desktop hides many extensions.
/// </summary>
public static class QuickHideExceptions
{
    public static bool Any(string? patterns) =>
        !string.IsNullOrWhiteSpace(patterns) && patterns.Split(';', ',').Any(p => p.Trim().Length > 0);

    /// <param name="displayName">The name the desktop shows (e.g. "Recycle Bin" for the shell item, "Steam" for Steam.lnk).</param>
    /// <param name="fileName">The file name, with its extension (null for shell items such as the Recycle Bin).</param>
    public static bool Matches(string? patterns, string displayName, string? fileName)
    {
        if (!Any(patterns)) return false;
        var names = new[] { displayName, fileName, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName) };
        return names.Any(n => !string.IsNullOrEmpty(n) && RuleEngine.MatchesWildcards(patterns!, n));
    }
}
