using System.Runtime.InteropServices;

namespace Huma.Core.Native;

/// <summary>
/// Windows' frames as people see them (DWM's, without the invisible resize borders), and putting
/// a window's frame exactly somewhere: shared by Win+arrows (the Shell module) and app sets.
/// </summary>
public static class WindowFrames
{
    /// <summary>
    /// The window's visible frame put on <paramref name="to"/>: its invisible resize borders added around.
    /// Another program's window is moved without waiting for it (a program that's stuck mustn't stop HDE).
    /// </summary>
    public static void Place(IntPtr hwnd, RECT to)
    {
        GetWindowRect(hwnd, out var outer);
        var frame = Frame(hwnd);
        SetWindowPos(hwnd, IntPtr.Zero,
            to.Left - (frame.Left - outer.Left), to.Top - (frame.Top - outer.Top),
            to.Right - to.Left + (frame.Left - outer.Left) + (outer.Right - frame.Right),
            to.Bottom - to.Top + (frame.Top - outer.Top) + (outer.Bottom - frame.Bottom),
            0x0004 | 0x0010 /* SWP_NOZORDER | SWP_NOACTIVATE */ | NoWait(hwnd));
    }

    /// <summary>SWP_ASYNCWINDOWPOS for a window of another thread: moved when it gets to it, not waited for.</summary>
    public static uint NoWait(IntPtr hwnd) => GetWindowThreadProcessId(hwnd, out _) == GetCurrentThreadId() ? 0u : 0x4000u;

    /// <summary>
    /// A maximized or minimized window restored before this returns (so its frame can be measured and
    /// placed), waiting a second at most, and not at all for a program that's stuck. False if it didn't answer.
    /// </summary>
    public static bool RestoreWithin(IntPtr hwnd, uint ms = 1000) =>
        SendMessageTimeoutW(hwnd, 0x0112 /* WM_SYSCOMMAND */, (IntPtr)0xF120 /* SC_RESTORE */, IntPtr.Zero, 0x2 /* SMTO_ABORTIFHUNG */, ms, out _) != IntPtr.Zero;

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>What's seen of the window (DWM's frame, without the invisible borders).</summary>
    public static RECT Frame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var frame, Marshal.SizeOf<RECT>()) == 0) return frame;
        GetWindowRect(hwnd, out frame);
        return frame;
    }

    /// <summary>
    /// A window's outer rectangle as it would be when restored (as Windows gives it for a maximized or
    /// minimized window) made its visible frame: the invisible resize borders taken off. They can't be
    /// measured while it isn't restored, so they're worked out as Windows draws a standard frame: the
    /// sizing border less the one pixel seen, at the sides and the bottom (none at the top).
    /// </summary>
    public static RECT Visible(IntPtr hwnd, RECT outer)
    {
        var style = GetWindowLongPtrW(hwnd, -16 /* GWL_STYLE */).ToInt64();
        if ((style & 0x00040000 /* WS_THICKFRAME */) == 0 || (style & 0x00C00000 /* WS_CAPTION */) != 0x00C00000) return outer;
        var dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) dpi = 96;
        var border = GetSystemMetricsForDpi(32 /* SM_CXSIZEFRAME */, dpi) + GetSystemMetricsForDpi(92 /* SM_CXPADDEDBORDER */, dpi) - 1;
        if (border <= 0) return outer;
        return new RECT { Left = outer.Left + border, Top = outer.Top, Right = outer.Right - border, Bottom = outer.Bottom - border };
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
}