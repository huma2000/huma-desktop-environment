using System.Runtime.InteropServices;
using static Jardines.Native.NativeMethods;

namespace Jardines.Native;

/// <summary>Where one desktop icon's picture and name are on screen (physical pixels).</summary>
public readonly record struct IconRects(POINT Position, RECT Icon, RECT Label);

/// <summary>
/// Asks Explorer's desktop list view where each icon's picture and name are drawn. The folder view
/// only gives icon positions; the exact rectangles live in Explorer's process, so they are read
/// through a small buffer allocated there (LVM_GETITEMRECT needs a pointer it can write to).
/// </summary>
internal static class DesktopIconRects
{
    private const int LVM_FIRST = 0x1000;
    private const int LVM_GETITEMCOUNT = LVM_FIRST + 4;
    private const int LVM_GETITEMRECT = LVM_FIRST + 14;
    private const int LVM_GETITEMPOSITION = LVM_FIRST + 16;
    private const int LVIR_ICON = 1, LVIR_LABEL = 2;
    private const uint PROCESS_VM_OPERATION = 0x8, PROCESS_VM_READ = 0x10, PROCESS_VM_WRITE = 0x20;
    private const uint MEM_COMMIT = 0x1000, MEM_RESERVE = 0x2000, MEM_RELEASE = 0x8000, PAGE_READWRITE = 0x4;
    private const uint SMTO_ABORTIFHUNG = 0x2;
    /// <summary>More icons than any desktop has: past this, the answer isn't trusted (and isn't waited for).</summary>
    private const int MaxIcons = 10_000;
    /// <summary>No icon picture or name is bigger than this (pixels); a larger answer is ignored.</summary>
    private const int MaxPartSize = 1024;
    /// <summary>Hundreds of icons take a few milliseconds; a slow Explorer isn't waited on longer than this.</summary>
    private const int TimeBudgetMs = 600;

    /// <summary>
    /// Every icon's rectangles, keyed by its position in the list view (the same coordinates as the
    /// folder view's positions). Null if Explorer can't be asked (busy, restarting, other user).
    /// </summary>
    public static Dictionary<(int X, int Y), IconRects>? Read(IntPtr listView)
    {
        if (listView == IntPtr.Zero || GetWindowThreadProcessId(listView, out var pid) == 0) return null;
        var process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, pid);
        if (process == IntPtr.Zero) return null;
        var remote = IntPtr.Zero;
        try
        {
            remote = VirtualAllocEx(process, IntPtr.Zero, 64, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (remote == IntPtr.Zero) return null;
            if (!Ask(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero, out var countResult)) return null;
            var count = (int)countResult;
            if (count < 0 || count > MaxIcons) return null;

            var origin = new POINT(0, 0);
            ClientToScreen(listView, ref origin);
            var result = new Dictionary<(int, int), IconRects>(count);
            // Runs on the UI thread: a slow Explorer gets a time budget, not a wait per icon.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
            {
                if (clock.ElapsedMilliseconds > TimeBudgetMs) return null; // try again at the next look
                if (!Query(process, remote, listView, LVM_GETITEMPOSITION, i, 0, out var pos)) return null;
                if (!Query(process, remote, listView, LVM_GETITEMRECT, i, LVIR_ICON, out var icon)) return null;
                if (!Query(process, remote, listView, LVM_GETITEMRECT, i, LVIR_LABEL, out var label)) return null;
                if (!Sane(icon) || !Sane(label)) continue;
                var p = new POINT(pos.Left, pos.Top);
                result[(p.X, p.Y)] = new IconRects(p, Offset(icon, origin), Offset(label, origin));
            }
            return result;
        }
        catch (Exception ex)
        {
            Services.Log.Error("Reading desktop icon rectangles failed", ex);
            return null;
        }
        finally
        {
            if (remote != IntPtr.Zero) VirtualFreeEx(process, remote, 0, MEM_RELEASE);
            CloseHandle(process);
        }
    }

    private static bool Sane(RECT r) => r.Width > 0 && r.Height > 0 && r.Width <= MaxPartSize && r.Height <= MaxPartSize;

    private static RECT Offset(RECT r, POINT by) =>
        new() { Left = r.Left + by.X, Top = r.Top + by.Y, Right = r.Right + by.X, Bottom = r.Bottom + by.Y };

    /// <summary>
    /// Sends one message whose answer Explorer writes into the remote buffer. A RECT query passes
    /// which part it wants in the buffer's first field; a position query fills the first two.
    /// </summary>
    private static bool Query(IntPtr process, IntPtr remote, IntPtr listView, int msg, int index, int part, out RECT rect)
    {
        rect = new RECT { Left = part };
        if (!WriteProcessMemory(process, remote, ref rect, Marshal.SizeOf<RECT>(), out _)) return false;
        if (!Ask(listView, msg, new IntPtr(index), remote, out var ok) || ok == IntPtr.Zero) return false;
        return ReadProcessMemory(process, remote, out rect, Marshal.SizeOf<RECT>(), out _);
    }

    private static bool Ask(IntPtr listView, int msg, IntPtr w, IntPtr l, out IntPtr result) =>
        SendMessageTimeout(listView, (uint)msg, w, l, SMTO_ABORTIFHUNG, 200, out result) != IntPtr.Zero;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, nuint size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, nuint size, uint type);
    [DllImport("kernel32.dll")] private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, ref RECT buffer, int size, out nint written);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, out RECT buffer, int size, out nint read);
}
