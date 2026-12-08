using System.Runtime.InteropServices;
using Jardines.Native;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Views;

/// <summary>
/// Takes a color from anywhere on screen: a nearly invisible window over every monitor, with a
/// crosshair cursor. Click takes the color under the cursor; Esc or right-click cancels.
/// </summary>
internal static class Eyedropper
{
    private const string ClassName = "JardinesEyedropper";
    private const uint WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_KEYDOWN = 0x0100, WM_SETCURSOR = 0x0020, WM_KILLFOCUS = 0x0008;
    private const int VK_ESCAPE = 0x1B, IDC_CROSS = 32515;
    private const uint LWA_ALPHA = 0x2;
    private static readonly WndProcDelegate Proc = WindowProc; // kept alive for the class
    private static bool _registered;
    private static IntPtr _hwnd;
    private static Action<string?>? _done;

    /// <summary>Starts picking; <paramref name="done"/> gets "#RRGGBB", or null if cancelled.</summary>
    public static void Pick(Action<string?> done)
    {
        if (_hwnd != IntPtr.Zero) return; // already picking
        _done = done;

        var hInstance = GetModuleHandle(null);
        if (!_registered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = hInstance,
                lpszClassName = ClassName,
            };
            _registered = RegisterClassEx(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410; // already registered
        }

        // The whole virtual screen (every monitor).
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        _hwnd = CreateWindowEx((uint)(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW), ClassName, "", WS_POPUP,
            x, y, w, h, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            Finish(null);
            return;
        }
        // Alpha 1 of 255: invisible, but it still takes the clicks (fully transparent pixels wouldn't).
        SetLayeredWindowAttributes(_hwnd, 0, 1, LWA_ALPHA);
        ShowWindow(_hwnd, 5 /* SW_SHOW */);
        SetForegroundWindow(_hwnd);
        SetFocus(_hwnd);
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_SETCURSOR:
                SetCursor(LoadCursor(IntPtr.Zero, IDC_CROSS));
                return new IntPtr(1);
            case WM_LBUTTONDOWN:
                Finish(GetCursorPos(out var p) ? ColorAt(p) : null);
                return IntPtr.Zero;
            case WM_RBUTTONDOWN:
                Finish(null);
                return IntPtr.Zero;
            case WM_KEYDOWN when wParam.ToInt32() == VK_ESCAPE:
                Finish(null);
                return IntPtr.Zero;
            case WM_KILLFOCUS:
                // Something else took over (Alt+Tab, Win key): stop rather than linger on top.
                if (_hwnd != IntPtr.Zero) Finish(null);
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>The screen's color at a point (our window is 1/255 opaque there: no visible difference).</summary>
    private static string? ColorAt(POINT p)
    {
        var dc = GetDC(IntPtr.Zero);
        try
        {
            var c = GetPixel(dc, p.X, p.Y);
            if (c == 0xFFFFFFFF) return null; // CLR_INVALID
            return $"#{c & 0xFF:X2}{(c >> 8) & 0xFF:X2}{(c >> 16) & 0xFF:X2}";
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    private static void Finish(string? color)
    {
        var hwnd = _hwnd;
        _hwnd = IntPtr.Zero;
        if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        var done = _done;
        _done = null;
        done?.Invoke(color);
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, int name);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
}
