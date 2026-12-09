using System.Runtime.InteropServices;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;
using Drawing = System.Drawing;

namespace Jardines.Native;

/// <summary>
/// The dashed rectangle shown while drawing a new garden on the desktop. A plain Win32 layered,
/// top-most, click-through popup, so mixed-DPI monitors never make it resize itself.
/// </summary>
internal sealed class DrawOverlayWindow
{
    private const string ClassName = "JardinesDrawOverlay";
    private static readonly WndProcDelegate Proc = DefWindowProc; // kept alive for the class
    private static bool _registered;

    private IntPtr _hwnd;

    public void Show(RECT r, double scale)
    {
        var w = r.Width;
        var h = r.Height;
        if (w < 2 || h < 2)
        {
            Hide();
            return;
        }
        if (!EnsureWindow()) return;
        var accent = Theme.Color(ThemeColor.Accent);

        SetWindowPos(_hwnd, HWND_TOPMOST, r.Left, r.Top, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        var radius = (int)Math.Round(Theme.Corners.Garden * scale); // what the new garden's corners will be
        var outline = (float)Math.Max(1, Math.Round(1.5 * scale));
        LayeredPaint.Present(_hwnd, w, h, g => LayeredPaint.RoundedPanel(g, w, h,
            Drawing.Color.FromArgb(70, accent.R, accent.G, accent.B), radius, Drawing.Color.FromArgb(230, 255, 255, 255), outline));
    }

    public void Hide()
    {
        if (_hwnd != IntPtr.Zero) ShowWindow(_hwnd, SW_HIDE);
    }

    public void Destroy()
    {
        if (_hwnd != IntPtr.Zero && IsWindow(_hwnd)) DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
    }

    private bool EnsureWindow()
    {
        if (_hwnd != IntPtr.Zero && IsWindow(_hwnd)) return true;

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

        _hwnd = CreateWindowEx(
            (uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE),
            ClassName, "", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) Log.Error($"Creating the drawing overlay failed: {Marshal.GetLastWin32Error()}");
        return _hwnd != IntPtr.Zero;
    }
}
