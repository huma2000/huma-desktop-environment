using System.Runtime.InteropServices;
using Huma.Core;

namespace Huma.AdminHelper;

/// <summary>
/// Windows of programs run as administrator, for window groups and Haiku tabs: move and size them,
/// show, minimize, maximize or restore them, take their title bar off or put it back, start moving
/// one with the mouse, and close one. Anything else, and any other window, is refused.
/// </summary>
internal static class WindowJob
{
    private const long WS_CAPTION = 0x00C00000;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
    private const int WM_CLOSE = 0x0010, WM_SYSCOMMAND = 0x0112;
    private const int SC_MOVE_CAPTION = 0xF012, SC_CLOSE = 0xF060;

    /// <summary>Does what HDE asks until it lets go or ends; then every title bar taken off goes back on.</summary>
    public static void Run(Func<string?> next)
    {
        var captionsOff = new HashSet<IntPtr>();
        try
        {
            while (next() is { } line)
            {
                try { Do(line, captionsOff); }
                catch (FormatException) { } // not a command: refused
            }
        }
        finally
        {
            foreach (var hwnd in captionsOff)
                if (Allowed(hwnd)) ShowCaption(hwnd, on: true);
        }
    }

    /// <summary>One command, if it's one of those allowed and its window belongs to a program run as administrator.</summary>
    internal static bool Do(string line, HashSet<IntPtr> captionsOff, Func<IntPtr, bool>? allowed = null, Action<string>? dryRun = null)
    {
        var parts = line.Split(' ');
        if (parts.Length < 2 || !long.TryParse(parts[1], out var handle)) return false;
        var hwnd = new IntPtr(handle);
        allowed ??= Allowed;
        if (!allowed(hwnd)) return false;
        int Arg(int n) => n < parts.Length && int.TryParse(parts[n], out var v) ? v : throw new FormatException(line);
        switch (parts[0])
        {
            case "P" when parts.Length == 8:
                var after = long.TryParse(parts[2], out var a) ? new IntPtr(a) : IntPtr.Zero;
                // Only behind another window or nowhere in particular: never on top of everything.
                if ((int)after.ToInt64() is -1 or -2) return false;
                var flags = (uint)Arg(7) & 0x7FFF;
                if (dryRun is null) SetWindowPosNative(hwnd, after, Arg(3), Arg(4), Arg(5), Arg(6), flags | SWP_NOACTIVATE);
                break;
            case "S" when parts.Length == 3:
                var command = Arg(2);
                if (command is not (3 or 4 or 6 or 7 or 9)) return false; // maximize, show without activating, minimize (with or without), restore
                if (dryRun is null) ShowWindowAsync(hwnd, command);
                break;
            case "C" when parts.Length == 3:
                var on = Arg(2) == 1;
                if (dryRun is null) ShowCaption(hwnd, on);
                if (on) captionsOff.Remove(hwnd);
                else captionsOff.Add(hwnd);
                break;
            case "M" when parts.Length == 2:
                if (dryRun is null)
                {
                    ReleaseCapture();
                    PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr(SC_MOVE_CAPTION), IntPtr.Zero);
                }
                break;
            case "X" when parts.Length == 3:
                if (dryRun is null)
                {
                    if (Arg(2) == 1) PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero);
                    else PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
                break;
            default:
                return false;
        }
        dryRun?.Invoke(parts[0]);
        return true;
    }

    /// <summary>A top-level window of a program run as administrator: what the helper is for, and nothing else.</summary>
    private static bool Allowed(IntPtr hwnd)
    {
        if (!IsWindow(hwnd) || GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != 0 && pid != Environment.ProcessId && AdminProtocol.Elevated(pid) == true;
    }

    private static void ShowCaption(IntPtr hwnd, bool on)
    {
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        var wanted = on ? style | WS_CAPTION : style & ~WS_CAPTION;
        if (wanted != style) SetWindowLongPtr(hwnd, -16, new IntPtr(wanted));
        SetWindowPosNative(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool SetWindowPosNative(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
