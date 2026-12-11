using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace Jardines.Services;

/// <summary>
/// The Recycle Bin, for HDE's own desktop: items sent to it (as Explorer does on Delete), deleted
/// for good (Shift+Delete), and brought back by undo. Each drive keeps the user's deleted items in
/// <c>X:\$Recycle.Bin\&lt;user's SID&gt;</c>: a <c>$R…</c> entry is the item, its <c>$I…</c> twin
/// says where it was and when it was deleted.
/// </summary>
internal static class RecycleBin
{
    /// <summary>Sends files and folders to the Recycle Bin; the ones that went.</summary>
    public static List<string> Recycle(IEnumerable<string> paths) => Remove(paths, RecycleOption.SendToRecycleBin);

    /// <summary>Deletes files and folders for good; the ones that went.</summary>
    public static List<string> DeleteForever(IEnumerable<string> paths) => Remove(paths, RecycleOption.DeletePermanently);

    private static List<string> Remove(IEnumerable<string> paths, RecycleOption how)
    {
        var gone = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p)) FileSystem.DeleteDirectory(p, UIOption.OnlyErrorDialogs, how, UICancelOption.DoNothing);
                else if (File.Exists(p)) FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, how, UICancelOption.DoNothing);
                else continue;
                if (!File.Exists(p) && !Directory.Exists(p)) gone.Add(p);
            }
            catch (Exception ex)
            {
                Log.Error("Deleting a desktop item failed", ex);
            }
        }
        return gone;
    }

    /// <summary>
    /// Puts back the item most recently deleted from <paramref name="original"/>. False if it isn't
    /// in the Recycle Bin any more, or something now has its name.
    /// </summary>
    public static bool Restore(string original)
    {
        if (File.Exists(original) || Directory.Exists(original)) return false;
        if (Path.GetPathRoot(original) is not { Length: > 0 } root || WindowsIdentity.GetCurrent().User?.Value is not { } sid) return false;
        var bin = Path.Combine(root, "$Recycle.Bin", sid);
        if (!Directory.Exists(bin)) return false;

        (string Info, DateTime When)? best = null;
        foreach (var info in Directory.EnumerateFiles(bin, "$I*"))
        {
            if (Read(info) is not { } entry || !string.Equals(entry.Path, original, StringComparison.OrdinalIgnoreCase)) continue;
            if (best is null || entry.When > best.Value.When) best = (info, entry.When);
        }
        if (best is not { } found) return false;

        var item = Path.Combine(bin, "$R" + Path.GetFileName(found.Info)[2..]);
        try
        {
            if (Directory.Exists(item)) Directory.Move(item, original);
            else if (File.Exists(item)) File.Move(item, original);
            else return false;
            File.Delete(found.Info);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Bringing an item back from the Recycle Bin failed", ex);
            return false;
        }
    }

    /// <summary>Where a deleted item was, and when it was deleted, from its <c>$I…</c> file.</summary>
    internal static (string Path, DateTime When)? Read(string infoFile)
    {
        try
        {
            var bytes = File.ReadAllBytes(infoFile);
            if (bytes.Length < 24) return null;
            var version = BitConverter.ToInt64(bytes, 0);
            var when = DateTime.FromFileTimeUtc(BitConverter.ToInt64(bytes, 16));
            string path;
            if (version == 1)
            {
                // Windows Vista to 8: the path in a fixed 260-character field.
                path = Encoding.Unicode.GetString(bytes, 24, Math.Min(520, bytes.Length - 24));
            }
            else if (version == 2 && bytes.Length >= 28)
            {
                // Windows 10 and later: the path's length (with its ending zero), then the path.
                var chars = BitConverter.ToInt32(bytes, 24);
                path = Encoding.Unicode.GetString(bytes, 28, Math.Min(chars * 2, bytes.Length - 28));
            }
            else
            {
                return null;
            }
            return (path.TrimEnd('\0'), when);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
