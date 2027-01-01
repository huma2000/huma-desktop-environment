using System.Runtime.InteropServices;
using static Huma.Core.Native.WindowFrames;

namespace Shell.Services;

/// <summary>
/// Win+arrows without Explorer (v0.34): Windows' Snap keys are Explorer's. Win+Left and Win+Right
/// put the window in front on that half of its screen (again: on to the next screen that way;
/// the other way: back where it was), Win+Up maximizes it, Win+Down restores it, then minimizes it.
/// <para>
/// PowerToys FancyZones, when its "Override Windows Snap" is on, takes these keys first (its
/// keyboard hook runs before HDE's hotkeys) and moves windows between its own zones, so the
/// layouts made in FancyZones are used. FancyZones has no way for other programs to use its zones.
/// </para>
/// </summary>
public static class WindowSnap
{
    public enum Key { Left, Right, Up, Down }

    /// <summary>Where windows were before HDE snapped them, to go back to.</summary>
    private static readonly Dictionary<IntPtr, RECT> Before = new();

    public static void Press(Key key)
    {
        var hwnd = GetAncestor(NativeMethods.GetForegroundWindow(), 2 /* GA_ROOT */);
        if (hwnd == IntPtr.Zero || !TaskSwitcher.IsSwitchable(hwnd)) return;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return; // HDE's own (docks, menus) aren't snapped
        var screens = Screens();
        var here = WorkArea(hwnd);
        var frame = Frame(hwnd);
        var zoomed = IsZoomed(hwnd);
        switch (key)
        {
            case Key.Up:
                ShowWindowAsync(hwnd, 3 /* SW_MAXIMIZE */); // never waiting for another program
                return;
            case Key.Down:
                if (zoomed) ShowWindowAsync(hwnd, 9 /* SW_RESTORE */);
                else if (Before.Remove(hwnd, out var was)) Place(hwnd, was);
                else ShowWindowAsync(hwnd, 6 /* SW_MINIMIZE */);
                return;
        }
        var left = key == Key.Left;
        switch (Decide(zoomed ? null : frame, here, left))
        {
            case Move.Half:
                Snap(hwnd, Half(here, left), zoomed, frame);
                break;
            case Move.Back:
                if (Before.Remove(hwnd, out var back)) Place(hwnd, back);
                else Snap(hwnd, Half(here, left), zoomed, frame);
                break;
            case Move.NextScreen:
                if (Beside(screens, here, left) is { } next) Snap(hwnd, Half(next, !left), false, frame);
                break;
        }
    }

    public enum Move { Half, Back, NextScreen }

    /// <summary>
    /// What Win+Left (or Right) does to a window with this frame on this screen: on that half
    /// already: on to the next screen; on the other half: back where it was; else: to that half.
    /// </summary>
    public static Move Decide(RECT? frame, RECT work, bool left)
    {
        if (frame is not { } f) return Move.Half;
        if (Near(f, Half(work, left))) return Move.NextScreen;
        if (Near(f, Half(work, !left))) return Move.Back;
        return Move.Half;
    }

    public static RECT Half(RECT work, bool left)
    {
        var middle = work.Left + (work.Right - work.Left) / 2;
        return left ? new RECT { Left = work.Left, Top = work.Top, Right = middle, Bottom = work.Bottom }
                    : new RECT { Left = middle, Top = work.Top, Right = work.Right, Bottom = work.Bottom };
    }

    /// <summary>The screen beside this one that way (the nearest whose side faces it), or none.</summary>
    public static RECT? Beside(IReadOnlyList<RECT> screens, RECT here, bool left)
    {
        RECT? best = null;
        foreach (var s in screens)
        {
            var overlaps = s.Top < here.Bottom && s.Bottom > here.Top;
            if (!overlaps) continue;
            if (left ? s.Right > here.Left : s.Left < here.Right) continue;
            if (best is not { } b || (left ? s.Right > b.Right : s.Left < b.Left)) best = s;
        }
        return best;
    }

    private static bool Near(RECT a, RECT b) =>
        Math.Abs(a.Left - b.Left) <= 2 && Math.Abs(a.Top - b.Top) <= 2 && Math.Abs(a.Right - b.Right) <= 2 && Math.Abs(a.Bottom - b.Bottom) <= 2;

    private static void Snap(IntPtr hwnd, RECT to, bool zoomed, RECT frame)
    {
        if (!Before.ContainsKey(hwnd) && !zoomed) Before[hwnd] = frame;
        if (zoomed && !RestoreWithin(hwnd)) return; // restored before it's measured and placed; a stuck program is left alone
        Place(hwnd, to);
        foreach (var gone in Before.Keys.Where(h => !IsWindow(h)).ToList()) Before.Remove(gone);
    }

    private static RECT WorkArea(IntPtr hwnd)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */), ref info);
        return info.rcWork;
    }

    private static List<RECT> Screens()
    {
        var screens = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info)) screens.Add(info.rcWork);
            return true;
        }, IntPtr.Zero);
        return screens;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
}
