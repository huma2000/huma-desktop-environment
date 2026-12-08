using System.IO;
using System.Windows;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// Files dropped onto a portal garden are copied or moved into its folder, with Explorer's rules:
/// move on the same drive, copy to another drive; the keys set in the shortcuts (Ctrl and Shift by
/// default) force a copy or a move.
/// The work is done by the shell (progress, "replace or skip" questions, undo with Ctrl+Z in Explorer).
/// </summary>
public static class PortalDrop
{
    public static string[]? FilesIn(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;

    /// <summary>What dropping these files into <paramref name="targetDir"/> would do.</summary>
    /// <param name="forceCopy">The "copy" keys are held.</param>
    /// <param name="forceMove">The "move" keys are held.</param>
    public static DragDropEffects Choose(string[] sources, string targetDir, bool forceCopy, bool forceMove, DragDropEffects allowed)
    {
        if (sources.Length == 0 || !Directory.Exists(targetDir)) return DragDropEffects.None;

        var target = Normalize(targetDir);
        foreach (var s in sources)
        {
            var src = Normalize(s);
            // A folder can't go into itself or into one of its own subfolders.
            if (Directory.Exists(s) && (Same(src, target) || target.StartsWith(src + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                return DragDropEffects.None;
        }

        DragDropEffects wanted;
        if (forceCopy) wanted = DragDropEffects.Copy;
        else if (forceMove) wanted = DragDropEffects.Move;
        else wanted = sources.All(s => Same(Path.GetPathRoot(Normalize(s)) ?? "", Path.GetPathRoot(target) ?? ""))
            ? DragDropEffects.Move
            : DragDropEffects.Copy;

        if ((allowed & wanted) == 0) wanted = (allowed & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
            : (allowed & DragDropEffects.Move) != 0 ? DragDropEffects.Move
            : DragDropEffects.None;

        // Moving files into the folder they're already in does nothing.
        if (wanted == DragDropEffects.Move && sources.All(s => Same(Path.GetDirectoryName(Normalize(s)) ?? "", target)))
            return DragDropEffects.None;
        return wanted;
    }

    /// <summary>
    /// Starts the copy/move on its own thread and returns at once: the drag source (often
    /// Explorer) waits until the drop returns, so doing the work here would freeze it.
    /// </summary>
    public static void Run(string[] sources, string targetDir, DragDropEffects effect)
    {
        if (effect is not (DragDropEffects.Copy or DragDropEffects.Move)) return;

        var target = Normalize(targetDir);
        // Copying a file into its own folder makes "name - Copy", like Explorer does.
        var flags = FOF_ALLOWUNDO;
        if (sources.Any(s => Same(Path.GetDirectoryName(Normalize(s)) ?? "", target))) flags |= FOF_RENAMEONCOLLISION;

        var op = new SHFILEOPSTRUCT
        {
            wFunc = effect == DragDropEffects.Move ? FO_MOVE : FO_COPY,
            pFrom = string.Join('\0', sources) + "\0\0",
            pTo = target + "\0\0",
            fFlags = flags,
        };

        var thread = new Thread(() =>
        {
            try
            {
                int hr;
                bool aborted;
                if (IntPtr.Size == 8)
                {
                    hr = SHFileOperation(ref op);
                    aborted = op.fAnyOperationsAborted;
                }
                else
                {
                    // 32-bit Windows packs this structure differently (see SHFILEOPSTRUCT32).
                    var op32 = new SHFILEOPSTRUCT32 { wFunc = op.wFunc, pFrom = op.pFrom, pTo = op.pTo, fFlags = op.fFlags };
                    hr = SHFileOperation32(ref op32);
                    aborted = op32.fAnyOperationsAborted;
                }
                if (hr != 0 && !aborted) Log.Error($"Copying/moving into {target} failed: 0x{hr:X}");
            }
            catch (Exception ex)
            {
                Log.Error($"Copying/moving into {target} failed", ex);
            }
        })
        {
            IsBackground = false, // let a running copy finish even if Jardines is closing
            Name = "Jardines file operation",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static string Normalize(string p)
    {
        string full;
        try { full = Path.GetFullPath(p); }
        catch { full = p; }
        // Keep the separator of a drive root ("C:\"): "C:" alone means "current folder on C".
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
