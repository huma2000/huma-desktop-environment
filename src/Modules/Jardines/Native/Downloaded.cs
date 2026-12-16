using System.IO;

namespace Jardines.Native;

/// <summary>Whether a file came from the internet: browsers and mail programs leave that mark beside it, and Windows goes by it.</summary>
internal static class Downloaded
{
    /// <summary>True with the mark of the internet zone (3) or the untrusted one (4). Disks that can't keep marks have none.</summary>
    public static bool Is(string path)
    {
        try
        {
            using var mark = new StreamReader(path + ":Zone.Identifier");
            for (var line = 0; line < 100 && mark.ReadLine() is { } text; line++)
                if (text.Trim().Split('=', 2) is [var name, var zone] && name.Trim().Equals("ZoneId", StringComparison.OrdinalIgnoreCase))
                    return !int.TryParse(zone, out var id) || id >= 3;
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or NotSupportedException or ArgumentException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No marks on this kind of disk, or the mark can't be read: only the second is a reason to be careful.
            return ex is UnauthorizedAccessException;
        }
    }
}
