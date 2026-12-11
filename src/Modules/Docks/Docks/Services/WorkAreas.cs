using System.Runtime.InteropServices;
using Docks.Models;
using static Huma.Core.Native.NativeMethods;

namespace Docks.Services;

/// <summary>
/// Docks' bands kept clear without Explorer (HDE as the shell, v0.32): app bars are Explorer's
/// bookkeeping (<c>SHAppBarMessage</c> asks its taskbar), so with no Explorer the docks set each
/// screen's work area themselves: the screen less every reserving dock's band on it, in the order
/// the docks asked. Given back as each dock lets go.
/// </summary>
internal static class WorkAreas
{
    private sealed record Band(IntPtr Window, RECT Monitor, DockEdge Edge, int Thickness, long Order);

    private static readonly Dictionary<IntPtr, Band> Bands = new();
    private static long _order;

    /// <summary>Reserves <paramref name="thickness"/> pixels along the edge, inside what docks that asked earlier took; the band given.</summary>
    public static RECT Reserve(IntPtr window, RECT monitor, DockEdge edge, int thickness)
    {
        var order = Bands.TryGetValue(window, out var known) ? known.Order : ++_order;
        Bands[window] = new Band(window, monitor, edge, thickness, order);
        var given = Layout(monitor, Bands.Values.Where(b => Same(b.Monitor, monitor)).OrderBy(b => b.Order).Select(b => (b.Window, b.Edge, b.Thickness)).ToList(), out var area);
        Apply(area);
        return given[window];
    }

    public static void Release(IntPtr window)
    {
        if (!Bands.Remove(window, out var gone)) return;
        Layout(gone.Monitor, Bands.Values.Where(b => Same(b.Monitor, gone.Monitor)).OrderBy(b => b.Order).Select(b => (b.Window, b.Edge, b.Thickness)).ToList(), out var area);
        Apply(area);
    }

    /// <summary>
    /// Each band in turn takes its thickness off what's left of the screen along its edge; what's
    /// left at the end is the work area.
    /// </summary>
    internal static Dictionary<IntPtr, RECT> Layout(RECT monitor, IReadOnlyList<(IntPtr Window, DockEdge Edge, int Thickness)> bands, out RECT area)
    {
        var given = new Dictionary<IntPtr, RECT>();
        area = monitor;
        foreach (var (window, edge, thickness) in bands)
        {
            var depth = Math.Clamp(thickness, 0, edge is DockEdge.Top or DockEdge.Bottom ? area.Height / 2 : area.Width / 2);
            given[window] = DockLayout.Band(area, edge, depth);
            area = edge switch
            {
                DockEdge.Top => area with { Top = area.Top + depth },
                DockEdge.Bottom => area with { Bottom = area.Bottom - depth },
                DockEdge.Left => area with { Left = area.Left + depth },
                _ => area with { Right = area.Right - depth },
            };
        }
        return given;
    }

    private static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private static void Apply(RECT area)
    {
        // The screen it's on is the one changed; announced, so maximized windows fit again.
        if (!SystemParametersInfo(0x002F /* SPI_SETWORKAREA */, 0, ref area, 0x2 /* SPIF_SENDCHANGE */))
            Log.Error($"Setting a screen's work area failed ({Marshal.GetLastWin32Error()})");
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref RECT area, uint flags);
}
