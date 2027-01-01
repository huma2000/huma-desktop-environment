using System.Runtime.InteropServices;
using MagicDocks.Models;
using static Huma.Core.Native.NativeMethods;

namespace MagicDocks.Services;

/// <summary>
/// A dock registered as an app bar, the way Windows' taskbar is one: its band of the screen is
/// kept clear, so maximized windows stop at it. Windows tells the window (through
/// <see cref="CallbackMessage"/>) when the band must move (the taskbar moved, a screen changed)
/// and when a program goes full screen. If HUMA ends without removing it, Windows notices the
/// window is gone and gives the space back.
/// </summary>
internal sealed class AppBar : IDisposable
{
    private const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    /// <summary>Notifications (the wParam of <see cref="CallbackMessage"/>).</summary>
    public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;

    private readonly IntPtr _window;
    private bool _registered;
    /// <summary>Kept by HDE's <c>WorkAreas</c>, not by Explorer (there was none when it was reserved).</summary>
    private bool _ownArea;

    /// <summary>The message Windows sends the window about its app bar.</summary>
    public static readonly uint CallbackMessage = RegisterWindowMessage("HUMA.DockAppBar");

    /// <summary>Explorer's broadcast when it (re)starts: every app bar it knew is gone.</summary>
    public static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    public AppBar(IntPtr window) => _window = window;

    /// <summary>
    /// Explorer (re)started, or a tray (HDE's own) said so: the band is given back and the next
    /// <see cref="Reserve"/> registers it again. Removing first matters: if the app bar is still
    /// registered, registering it again fails.
    /// </summary>
    public void Forget() => Release();

    /// <summary>The last band asked for and what Windows gave: asked again only when something changed.</summary>
    private (RECT Bounds, DockEdge Edge, int Thickness, RECT Given)? _last;

    /// <summary>Windows moved the app bars around (ABN_POSCHANGED): the next <see cref="Reserve"/> asks again.</summary>
    public void Invalidate() => _stale = true;

    /// <summary>
    /// The band is asked for again, but set only if Windows' answer changed: setting it tells every
    /// other app bar that app bars moved, and they ask again too, which told this one…
    /// </summary>
    private bool _stale;

    /// <summary>
    /// Asks for <paramref name="thickness"/> pixels along <paramref name="edge"/> of a screen
    /// (<paramref name="bounds"/>), and returns the band Windows grants (off the taskbar and other
    /// app bars). Null if Windows refused.
    /// </summary>
    public RECT? Reserve(RECT bounds, DockEdge edge, int thickness)
    {
        var same = _registered && _last is { } last && last.Edge == edge && last.Thickness == thickness && Same(last.Bounds, bounds);
        if (same && !_stale) return _last!.Value.Given;
        _stale = false;
        if (_ownArea || Huma.Core.Native.TrayService.ExplorerTray() == IntPtr.Zero)
        {
            // No Explorer to keep app bars (HDE as the shell): the docks keep the work area themselves.
            _ownArea = _registered = true;
            var band = Huma.Core.Native.WorkAreas.Reserve(_window, CallbackMessage, bounds, Abe(edge), thickness);
            _last = (bounds, edge, thickness, band);
            return band;
        }
        var data = Data();
        if (!_registered)
        {
            data.uCallbackMessage = CallbackMessage;
            if (SHAppBarMessage(ABM_NEW, ref data) == UIntPtr.Zero) return null;
            _registered = true;
        }
        data.uEdge = (uint)Abe(edge);
        data.rc = DockLayout.Band(bounds, edge, thickness);
        SHAppBarMessage(ABM_QUERYPOS, ref data);
        data.rc = DockLayout.Fit(data.rc, edge, thickness);
        if (same && Same(data.rc, _last!.Value.Given)) return data.rc;
        SHAppBarMessage(ABM_SETPOS, ref data);
        _last = (bounds, edge, thickness, data.rc);
        return data.rc;
    }

    private static int Abe(DockEdge edge) => edge switch { DockEdge.Left => 0, DockEdge.Top => 1, DockEdge.Right => 2, _ => 3 };

    private static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>Gives the band back (the dock changed mode, or closes).</summary>
    public void Release()
    {
        if (!_registered) return;
        if (_ownArea) Huma.Core.Native.WorkAreas.Release(_window);
        else
        {
            var data = Data();
            SHAppBarMessage(ABM_REMOVE, ref data);
        }
        _registered = _ownArea = _stale = false;
        _last = null;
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
