using System.Runtime.InteropServices;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// Bands of the screen kept clear without Explorer (HDE as the shell, v0.32 and v0.34). App bars are
/// Explorer's bookkeeping: <c>SHAppBarMessage</c> asks the taskbar. With no Explorer, HDE keeps them:
/// - the docks' bands, asked for directly;
/// - other programs' app bars, asked for through HDE's tray window (<see cref="TrayService"/>).
///
/// Each screen's work area is the screen less every band on it, taken in the order they were asked
/// for. A bar whose band moves because another came or went is told (<c>ABN_POSCHANGED</c>), as
/// Explorer tells it. Called from the UI thread (docks) and the tray's thread (programs): one lock,
/// and nothing sent or broadcast while it's held.
/// </summary>
public static class WorkAreas
{
    /// <summary>Screen edges, as app bars name them (ABE_*).</summary>
    public const int Left = 0, Top = 1, Right = 2, Bottom = 3;

    private const int ABN_POSCHANGED = 1;

    private sealed record Band(IntPtr Window, uint Callback, RECT Monitor, int Edge, int Thickness, long Order);

    private static readonly object Lock = new();
    private static readonly Dictionary<IntPtr, Band> Bands = new();
    private static readonly Dictionary<IntPtr, RECT> Given = new();
    private static long _order;

    /// <summary>
    /// Reserves <paramref name="thickness"/> pixels along the edge, inside what bars that asked
    /// earlier took, and returns the band given. Bars whose band moved because of it are told.
    /// </summary>
    public static RECT Reserve(IntPtr window, uint callback, RECT monitor, int edge, int thickness)
    {
        RECT mine;
        RECT? left = null;
        List<(IntPtr, uint)> moved;
        lock (Lock)
        {
            var order = Bands.TryGetValue(window, out var known) ? known.Order : ++_order;
            Bands[window] = new Band(window, callback, monitor, edge, thickness, order);
            moved = Relayout(monitor, window, out _);
            // Moved to another screen: the one it left gets its band back.
            if (known is not null && !Same(known.Monitor, monitor))
            {
                moved.AddRange(Relayout(known.Monitor, window, out _));
                left = known.Monitor;
            }
            mine = Given[window];
        }
        if (left is { } before) Apply(before);
        Apply(monitor);
        Tell(moved);
        return mine;
    }

    /// <summary>What <paramref name="window"/> would be given if it reserved this now (ABM_QUERYPOS); nothing changes.</summary>
    public static RECT Query(IntPtr window, RECT monitor, int edge, int thickness)
    {
        lock (Lock)
        {
            var order = Bands.TryGetValue(window, out var known) ? known.Order : _order + 1;
            var bands = Bands.Values.Where(b => b.Window != window && Same(b.Monitor, monitor))
                .Append(new Band(window, 0, monitor, edge, thickness, order))
                .OrderBy(b => b.Order).Select(b => (b.Window, b.Edge, b.Thickness)).ToList();
            return Layout(monitor, bands, out _)[window];
        }
    }

    /// <summary>Gives the band back; the bars whose band moves are told.</summary>
    public static void Release(IntPtr window)
    {
        RECT monitor;
        List<(IntPtr, uint)> moved;
        lock (Lock)
        {
            if (!Bands.Remove(window, out var gone)) return;
            Given.Remove(window);
            moved = Relayout(gone.Monitor, window, out _);
            monitor = gone.Monitor;
        }
        Apply(monitor);
        Tell(moved);
    }

    /// <summary>Whether <paramref name="window"/> holds a band.</summary>
    public static bool Holds(IntPtr window)
    {
        lock (Lock) return Bands.ContainsKey(window);
    }

    /// <summary>The bands of windows that are gone (their program ended without saying so), given back.</summary>
    public static void Prune()
    {
        List<IntPtr> gone;
        lock (Lock) gone = Bands.Keys.Where(w => !IsWindow(w)).ToList();
        foreach (var window in gone) Release(window);
    }

    /// <summary>The first band asked for on the screen (the taskbar's place, for ABM_GETTASKBARPOS); null if none.</summary>
    public static (RECT Band, int Edge)? First(RECT monitor)
    {
        lock (Lock)
        {
            return Bands.Values.Where(b => Same(b.Monitor, monitor)).OrderBy(b => b.Order).FirstOrDefault() is { } first && Given.TryGetValue(first.Window, out var band)
                ? (band, first.Edge) : null;
        }
    }

    /// <summary>Every bar holding a band, with its callback message (to tell them about full-screen programs).</summary>
    public static List<(IntPtr Window, uint Callback, RECT Monitor)> All()
    {
        lock (Lock) return Bands.Values.Select(b => (b.Window, b.Callback, b.Monitor)).ToList();
    }

    /// <summary>
    /// Each band in turn takes its thickness off what's left of the screen along its edge, at most
    /// half of what's left; what's left at the end is the work area. Bars together never leave less
    /// than a third of the screen each way: any program can ask for them.
    /// </summary>
    public static Dictionary<IntPtr, RECT> Layout(RECT monitor, IReadOnlyList<(IntPtr Window, int Edge, int Thickness)> bands, out RECT area)
    {
        var given = new Dictionary<IntPtr, RECT>();
        area = monitor;
        foreach (var (window, edge, thickness) in bands)
        {
            var (left, whole) = edge is Top or Bottom ? (area.Height, monitor.Height) : (area.Width, monitor.Width);
            var depth = Math.Clamp(thickness, 0, Math.Max(0, Math.Min(left / 2, left - whole / 3)));
            given[window] = edge switch
            {
                Top => area with { Bottom = area.Top + depth },
                Bottom => area with { Top = area.Bottom - depth },
                Left => area with { Right = area.Left + depth },
                _ => area with { Left = area.Right - depth },
            };
            area = edge switch
            {
                Top => area with { Top = area.Top + depth },
                Bottom => area with { Bottom = area.Bottom - depth },
                Left => area with { Left = area.Left + depth },
                _ => area with { Right = area.Right - depth },
            };
        }
        return given;
    }

    /// <summary>The screen's bands laid out again (under the lock); the bars, other than <paramref name="asking"/>, whose band moved.</summary>
    private static List<(IntPtr, uint)> Relayout(RECT monitor, IntPtr asking, out RECT area)
    {
        var here = Bands.Values.Where(b => Same(b.Monitor, monitor)).OrderBy(b => b.Order).ToList();
        var given = Layout(monitor, here.Select(b => (b.Window, b.Edge, b.Thickness)).ToList(), out area);
        var moved = new List<(IntPtr, uint)>();
        foreach (var band in here)
        {
            var now = given[band.Window];
            if (Given.TryGetValue(band.Window, out var was) && !Same(was, now) && band.Window != asking && band.Callback != 0) moved.Add((band.Window, band.Callback));
            Given[band.Window] = now;
        }
        return moved;
    }

    private static void Tell(List<(IntPtr Window, uint Callback)> moved)
    {
        foreach (var (window, callback) in moved) PostMessage(window, (int)callback, (IntPtr)ABN_POSCHANGED, IntPtr.Zero);
    }

    private static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private static readonly object Applying = new();

    /// <summary>
    /// The screen's work area as its bands make it now. One at a time, worked out when it's set: the
    /// docks (on HDE's thread) and other programs' bars (on the tray's) may change bands at once, and
    /// an area worked out earlier mustn't be set after a newer one.
    /// </summary>
    private static void Apply(RECT monitor)
    {
        lock (Applying)
        {
            RECT area;
            lock (Lock)
                Layout(monitor, Bands.Values.Where(b => Same(b.Monitor, monitor)).OrderBy(b => b.Order).Select(b => (b.Window, b.Edge, b.Thickness)).ToList(), out area);
            SetArea(area);
        }
    }

    private static void SetArea(RECT area)
    {
        // As it is already: a bar asking for the same place again and again announces nothing to anyone.
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (GetMonitorInfo(MonitorFromRect(ref area, MONITOR_DEFAULTTONEAREST), ref info) && Same(info.rcWork, area)) return;
        // The screen it's on is the one changed; announced, so maximized windows fit again.
        if (!SystemParametersInfo(0x002F /* SPI_SETWORKAREA */, 0, ref area, 0x2 /* SPIF_SENDCHANGE */))
            Log.Error($"Setting a screen's work area failed ({Marshal.GetLastWin32Error()})");
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref RECT area, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
