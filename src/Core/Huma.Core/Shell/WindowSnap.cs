using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Huma.Core.Native;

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
                ShowWindow(hwnd, 3 /* SW_MAXIMIZE */);
                return;
            case Key.Down:
                if (zoomed) ShowWindow(hwnd, 9 /* SW_RESTORE */);
                else if (Before.Remove(hwnd, out var was)) Place(hwnd, was);
                else ShowWindow(hwnd, 6 /* SW_MINIMIZE */);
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
        if (zoomed) ShowWindow(hwnd, 9);
        Place(hwnd, to);
        foreach (var gone in Before.Keys.Where(h => !IsWindow(h)).ToList()) Before.Remove(gone);
    }

    /// <summary>The window's visible frame put on <paramref name="to"/>: its invisible resize borders added around.</summary>
    internal static void Place(IntPtr hwnd, RECT to)
    {
        GetWindowRect(hwnd, out var outer);
        var frame = Frame(hwnd);
        SetWindowPos(hwnd, IntPtr.Zero,
            to.Left - (frame.Left - outer.Left), to.Top - (frame.Top - outer.Top),
            to.Right - to.Left + (frame.Left - outer.Left) + (outer.Right - frame.Right),
            to.Bottom - to.Top + (frame.Top - outer.Top) + (outer.Bottom - frame.Bottom),
            0x0004 | 0x0010 /* SWP_NOZORDER | SWP_NOACTIVATE */);
    }

    /// <summary>What's seen of the window (DWM's frame, without the invisible borders).</summary>
    internal static RECT Frame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var frame, Marshal.SizeOf<RECT>()) == 0) return frame;
        GetWindowRect(hwnd, out frame);
        return frame;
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

    /// <summary>
    /// PowerToys FancyZones is running here but leaves Win+arrows to Windows: with its "Override
    /// Windows Snap" on, the keys would use its zones. Read from its settings file.
    /// </summary>
    public static bool FancyZonesCouldTakeKeys()
    {
        try
        {
            if (System.Diagnostics.Process.GetProcessesByName("PowerToys.FancyZones").Length == 0) return false;
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\FancyZones\settings.json");
            return File.Exists(file) && !Overrides(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Whether FancyZones' settings have "Override Windows Snap" on.</summary>
    public static bool Overrides(string settings)
    {
        try
        {
            using var json = JsonDocument.Parse(settings);
            return json.RootElement.TryGetProperty("properties", out var properties)
                   && properties.TryGetProperty("fancyzones_overrideSnapHotkeys", out var setting)
                   && setting.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>PowerToys' settings, at FancyZones' page.</summary>
    public static void OpenFancyZonesSettings()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PowerToys\PowerToys.exe");
        if (!File.Exists(exe)) exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerToys\PowerToys.exe");
        if (!File.Exists(exe)) return;
        try
        {
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--open-settings=FancyZones") { UseShellExecute = false })) { }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("Opening PowerToys' settings failed", ex);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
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
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
}
