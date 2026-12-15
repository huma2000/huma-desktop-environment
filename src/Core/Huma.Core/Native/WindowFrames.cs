using System.Runtime.InteropServices;

namespace Huma.Core.Native;

/// <summary>
/// Windows' frames as people see them (DWM's, without the invisible resize borders), and putting
/// a window's frame exactly somewhere: shared by Win+arrows (the Shell module) and app sets.
/// </summary>
public static class WindowFrames
{
    /// <summary>The window's visible frame put on <paramref name="to"/>: its invisible resize borders added around.</summary>
    public static void Place(IntPtr hwnd, RECT to)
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
    public static RECT Frame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var frame, Marshal.SizeOf<RECT>()) == 0) return frame;
        GetWindowRect(hwnd, out frame);
        return frame;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
}