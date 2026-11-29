using System.IO;

namespace Jardines.Services;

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
}
