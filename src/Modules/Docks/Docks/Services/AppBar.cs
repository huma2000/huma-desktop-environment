using System.Runtime.InteropServices;
using Docks.Models;
using static Huma.Core.Native.NativeMethods;

namespace Docks.Services;

/// <summary>
/// A dock registered as an app bar, the way Windows' taskbar is one: its band of the screen is
/// kept clear, so maximized windows stop at it. Windows tells the window (through
/// <see cref="CallbackMessage"/>) when the band must move (the taskbar moved, a screen changed)
/// and when a program goes full screen. If HUMA ends without removing it, Windows notices the
/// window is gone and gives the space back.
/// </summary>
internal sealed class AppBar : IDisposable
{
    private const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_WINDOWPOSCHANGED = 9;
    /// <summary>Notifications (the wParam of <see cref="CallbackMessage"/>).</summary>
    public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;

    private readonly IntPtr _window;
    private bool _registered;

    /// <summary>The message Windows sends the window about its app bar.</summary>
    public static readonly uint CallbackMessage = RegisterWindowMessage("HUMA.DockAppBar");

    public AppBar(IntPtr window) => _window = window;

    /// <summary>
    /// Asks for <paramref name="thickness"/> pixels along <paramref name="edge"/> of a screen
    /// (<paramref name="bounds"/>), and returns the band Windows grants (off the taskbar and other
    /// app bars). Null if Windows refused.
    /// </summary>
    public RECT? Reserve(RECT bounds, DockEdge edge, int thickness)
    {
        var data = Data();
        if (!_registered)
        {
            data.uCallbackMessage = CallbackMessage;
            if (SHAppBarMessage(ABM_NEW, ref data) == UIntPtr.Zero) return null;
            _registered = true;
        }
        data.uEdge = edge switch { DockEdge.Left => 0u, DockEdge.Top => 1u, DockEdge.Right => 2u, _ => 3u };
        data.rc = DockLayout.Band(bounds, edge, thickness);
        SHAppBarMessage(ABM_QUERYPOS, ref data);
        data.rc = DockLayout.Fit(data.rc, edge, thickness);
        SHAppBarMessage(ABM_SETPOS, ref data);
        return data.rc;
    }

    /// <summary>The window moved or was resized: Windows wants to know, for its app bar bookkeeping.</summary>
    public void Moved()
    {
        if (!_registered) return;
        var data = Data();
        SHAppBarMessage(ABM_WINDOWPOSCHANGED, ref data);
    }

    /// <summary>Gives the band back (the dock changed mode, or closes).</summary>
    public void Release()
    {
        if (!_registered) return;
        var data = Data();
        SHAppBarMessage(ABM_REMOVE, ref data);
        _registered = false;
    }

    public void Dispose() => Release();

    private APPBARDATA Data() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = _window };

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(int message, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
}
