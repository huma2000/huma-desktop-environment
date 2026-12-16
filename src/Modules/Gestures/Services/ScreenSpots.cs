using System.Runtime.InteropServices;
using System.Windows.Threading;
using Gestures.Models;

namespace Gestures.Services;

/// <summary>
/// The screens' corners and edges (GNOME's Activities corner, macOS's hot corners, Plasma's screen
/// edges): the pointer pushed into a corner, or held at an edge, runs an action. Only where the
/// pointer stops (no screen beyond), not while a button is held (dragging), and not over a
/// full-screen program unless wanted. Once per visit: the pointer leaves before it runs again.
/// The pointer is looked at ten times a second while any corner or edge does something: no hook.
/// </summary>
internal sealed class ScreenSpots : IDisposable
{
    /// <summary>A corner: this close to it both ways. An edge: not this close to a corner (pixels at 100 %).</summary>
    public const int CornerSize = 3, CornerKeepOff = 40;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Func<GestureSettings> _settings;
    private readonly Action<HumaAction> _run;
    private ScreenSpot? _at;
    private long _since;
    private bool _done;
    /// <summary>Where the pointer was when it was last found in no corner or edge, and when that was.</summary>
    private POINT _nowhere;
    private long _nowhereAt = long.MinValue / 2;

    public ScreenSpots(Func<GestureSettings> settings, Action<HumaAction> run)
    {
        _settings = settings;
        _run = run;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>
    /// The corner or edge the pointer at (<paramref name="x"/>, <paramref name="y"/>) is in, on
    /// <paramref name="screen"/> (left, top, right, bottom; right and bottom outside it), counting
    /// only edges with nothing beyond (<paramref name="open"/>).
    /// </summary>
    public static ScreenSpot? At(int x, int y, (int Left, int Top, int Right, int Bottom) screen, (bool Left, bool Top, bool Right, bool Bottom) open, double scale = 1)
    {
        var corner = (int)Math.Ceiling(CornerSize * scale);
        var keepOff = (int)(CornerKeepOff * scale);
        bool left = open.Left && x < screen.Left + corner, right = open.Right && x >= screen.Right - corner;
        bool top = open.Top && y < screen.Top + corner, bottom = open.Bottom && y >= screen.Bottom - corner;
        if (top && left) return ScreenSpot.TopLeft;
        if (top && right) return ScreenSpot.TopRight;
        if (bottom && left) return ScreenSpot.BottomLeft;
        if (bottom && right) return ScreenSpot.BottomRight;
        bool awayX = x >= screen.Left + keepOff && x < screen.Right - keepOff, awayY = y >= screen.Top + keepOff && y < screen.Bottom - keepOff;
        if (open.Top && y <= screen.Top && awayX) return ScreenSpot.Top;
        if (open.Bottom && y >= screen.Bottom - 1 && awayX) return ScreenSpot.Bottom;
        if (open.Left && x <= screen.Left && awayY) return ScreenSpot.Left;
        if (open.Right && x >= screen.Right - 1 && awayY) return ScreenSpot.Right;
        return null;
    }

    public static bool IsCorner(ScreenSpot spot) => spot is ScreenSpot.TopLeft or ScreenSpot.TopRight or ScreenSpot.BottomLeft or ScreenSpot.BottomRight;

    /// <summary>Whether the spot (in it since <paramref name="since"/>, now <paramref name="now"/>) has waited long enough.</summary>
    public static bool Due(ScreenSpot spot, long since, long now, GestureSettings settings) =>
        now - since >= (IsCorner(spot) ? settings.CornerDelayMs : settings.EdgeDelayMs);

    private void Tick()
    {
        try
        {
            var settings = _settings();
            var now = Environment.TickCount64;
            var read = GetCursorPos(out var pt);
            // Still where there was nothing: nothing to ask Windows (the screens are looked at again each second).
            if (read && pt.X == _nowhere.X && pt.Y == _nowhere.Y && now - _nowhereAt < 1000) return;
            if (!read || Buttons())
            {
                _at = null;
                return;
            }
            var spot = Find(pt);
            if (spot is null) (_nowhere, _nowhereAt) = (pt, now);
            if (spot != _at)
            {
                _at = spot;
                _since = now;
                _done = false;
                return;
            }
            if (spot is not { } s || _done || !Due(s, _since, now, settings)) return;
            _done = true;
            if (!settings.SpotsInFullScreen && FullScreenInFront(pt)) return;
            if (settings.Spots.Find(b => b.Spot == s)?.Action is { } action) _run(action);
        }
        catch (Exception ex)
        {
            Log.Error("Watching the screens' corners failed", ex);
        }
    }

    private static ScreenSpot? Find(POINT pt)
    {
        var monitor = MonitorFromPoint(pt, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        var r = info.rcMonitor;
        bool Nothing(int x, int y) => MonitorFromPoint(new POINT { X = x, Y = y }, 0) == IntPtr.Zero;
        var open = (Nothing(r.Left - 1, pt.Y), Nothing(pt.X, r.Top - 1), Nothing(r.Right, pt.Y), Nothing(pt.X, r.Bottom));
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        return At(pt.X, pt.Y, (r.Left, r.Top, r.Right, r.Bottom), open, scale);
    }

    private static bool Buttons() => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;

    /// <summary>The window in front fills its whole screen (a game, a video), and isn't the desktop.</summary>
    private static bool FullScreenInFront(POINT pt)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || !GetWindowRect(hwnd, out var w)) return false;
        var name = new System.Text.StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW") return false;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return false;
        var m = info.rcMonitor;
        return w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom;
    }

    public void Dispose() => _timer.Stop();

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
}
