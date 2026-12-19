using System.IO;

namespace Huma.Core;

public static class FileNames
{
    /// <summary>
    /// Whether text can be a new name for a file or folder in the same place: never a path (no
    /// separators, so a rename can't move anything elsewhere), no characters Windows refuses, not
    /// "." or "..", and not ending with a dot or space (Windows would silently drop those).
    /// </summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        name is not ("." or "..") &&
        !name.EndsWith('.') && !name.EndsWith(' ');

    /// <summary>A file's size as text ("1.4 MB").</summary>
    public static string FormatSize(long bytes, System.Globalization.CultureInfo culture)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }
        return u == 0 ? $"{bytes} B" : string.Format(culture, "{0:0.#} {1}", v, units[u]);
    }
}
