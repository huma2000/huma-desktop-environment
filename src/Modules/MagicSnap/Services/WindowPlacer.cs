using System.Runtime.InteropServices;
using static Huma.Core.Native.WindowFrames;

namespace MagicSnap.Services;

/// <summary>
/// Puts windows where a placement says: restored first if maximized, then its visible frame on the
/// placement's rectangle. Remembers where each was before the first placing, for "Restore".
/// HDE's own windows (docks, menus) aren't placed.
/// </summary>
internal static class WindowPlacer
{
    private static readonly Dictionary<IntPtr, RECT> Before = new();

    /// <summary>The window in front, if it's one to place.</summary>
    public static IntPtr Front()
    {
        var hwnd = GetAncestor(GetForegroundWindow(), 2 /* GA_ROOT */);
        return Placeable(hwnd) ? hwnd : IntPtr.Zero;
    }

    /// <summary>A program's window the taskbar would show (not HDE's own, not minimized away for good).</summary>
    public static bool Placeable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !TaskSwitcher.IsSwitchable(hwnd)) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != Environment.ProcessId;
    }

    /// <summary>The window in front put there (the same key again: the next of its round, <see cref="Placements.Next"/>).</summary>
    public static void PlaceFront(Placement placement)
    {
        if (Front() is var hwnd && hwnd != IntPtr.Zero) Place(hwnd, placement, cycle: true);
    }

    public static void Place(IntPtr hwnd, Placement placement, bool cycle = false)
    {
        var screen = Screens.Of(hwnd);
        var zoomed = IsZoomed(hwnd);
        var frame = Frame(hwnd);
        if (cycle && !zoomed) placement = Placements.Next(placement, Placements.Which(frame, screen.Work));
        switch (placement)
        {
            case Placement.Maximize:
                Remember(hwnd, frame, zoomed);
                if (zoomed) WindowFrames.RestoreWithin(hwnd); else ShowWindowAsync(hwnd, 3 /* SW_MAXIMIZE: not waiting for a program that may hang */);
                return;
            case Placement.Restore:
                if (zoomed) WindowFrames.RestoreWithin(hwnd);
                if (Before.Remove(hwnd, out var was)) WindowFrames.Place(hwnd, was);
                return;
        }
        if (IsIconic(hwnd) || zoomed) WindowFrames.RestoreWithin(hwnd);
        var size = Before.TryGetValue(hwnd, out var earlier) ? (earlier.Right - earlier.Left, earlier.Bottom - earlier.Top) : (frame.Right - frame.Left, frame.Bottom - frame.Top);
        if (Placements.Frame(placement, screen.Work, size) is not { } to) return;
        Remember(hwnd, frame, zoomed);
        WindowFrames.Place(hwnd, to);
    }

    /// <summary>Where the window was before HDE placed it, if it did.</summary>
    public static RECT? Earlier(IntPtr hwnd) => Before.TryGetValue(hwnd, out var r) ? r : null;

    /// <summary>The window was moved elsewhere by hand: "before" is forgotten.</summary>
    public static void Forget(IntPtr hwnd) => Before.Remove(hwnd);

    private static void Remember(IntPtr hwnd, RECT frame, bool zoomed)
    {
        foreach (var gone in Before.Keys.Where(h => !IsWindow(h)).ToList()) Before.Remove(gone);
        if (!zoomed && !Before.ContainsKey(hwnd)) Before[hwnd] = frame;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
}
