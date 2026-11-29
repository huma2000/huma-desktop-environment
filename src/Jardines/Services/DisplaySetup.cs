using Jardines.Models;
using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

public sealed record MonitorInfo(string Device, RECT Bounds, RECT Work, double Scale, bool IsPrimary);

/// <summary>
/// A snapshot of the connected monitors. <see cref="Key"/> identifies the setup (which monitors,
/// their resolution, arrangement and scaling) so gardens can keep a separate layout per setup.
/// All rectangles are physical pixels.
/// </summary>
public sealed class DisplaySetup
{
    private DisplaySetup(List<MonitorInfo> monitors)
    {
        Monitors = monitors;
        Primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        Key = string.Join(";", monitors.OrderBy(m => m.Device, StringComparer.Ordinal).Select(m =>
            $"{m.Device}={m.Bounds.Width}x{m.Bounds.Height}@{m.Bounds.Left},{m.Bounds.Top}/{Math.Round(m.Scale * 100)}%"));
    }

    public IReadOnlyList<MonitorInfo> Monitors { get; }
    public MonitorInfo Primary { get; }
    public string Key { get; }

    public static DisplaySetup Current()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            if (Describe(hMon) is { } m) list.Add(m);
            return true;
        }, IntPtr.Zero);

        if (list.Count == 0)
        {
            // Should never happen; fall back to something sane rather than crash.
            var r = new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
            list.Add(new MonitorInfo("primary", r, r, 1.0, true));
        }
        return new DisplaySetup(list);
    }

    public MonitorInfo? ByDevice(string device) =>
        Monitors.FirstOrDefault(m => string.Equals(m.Device, device, StringComparison.OrdinalIgnoreCase));

    /// <summary>The monitor a rectangle is mostly on (or nearest to).</summary>
    public MonitorInfo FromRect(RECT r)
    {
        var hMon = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
        return (Describe(hMon) is { } m ? ByDevice(m.Device) : null) ?? Primary;
    }

    public MonitorInfo AtCursor()
    {
        GetCursorPos(out var p);
        return FromRect(new RECT { Left = p.X, Top = p.Y, Right = p.X + 1, Bottom = p.Y + 1 });
    }

    public string Describe() => string.Join("\n", Monitors.Select((m, i) =>
        Loc.Format(m.IsPrimary ? "MonitorPrimary" : "MonitorOther", m.Bounds.Width, m.Bounds.Height, Math.Round(m.Scale * 100), i + 1)));

    private static MonitorInfo? Describe(IntPtr hMon)
    {
        if (hMon == IntPtr.Zero) return null;
        var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(hMon, ref mi)) return null;
        var scale = GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
        return new MonitorInfo(mi.szDevice, mi.rcMonitor, mi.rcWork, scale, (mi.dwFlags & MONITORINFOF_PRIMARY) != 0);
    }
}

/// <summary>Converts between window pixels and per-monitor <see cref="GardenPlacement"/>s.</summary>
public static class PlacementMath
{
    public static GardenPlacement Capture(RECT px, double expandedHeightDip, DisplaySetup setup)
    {
        var m = setup.FromRect(px);
        var wa = m.Work;
        return new GardenPlacement
        {
            Monitor = m.Device,
            X = (px.Left - wa.Left) / m.Scale,
            Y = (px.Top - wa.Top) / m.Scale,
            RelX = wa.Width > 0 ? (px.Left - wa.Left) / (double)wa.Width : 0,
            RelY = wa.Height > 0 ? (px.Top - wa.Top) / (double)wa.Height : 0,
            Width = px.Width / m.Scale,
            Height = expandedHeightDip,
        };
    }

    /// <summary>
    /// Maps a placement saved for another display setup onto this one: same monitor if it's still
    /// connected (otherwise the primary), same relative position, same logical size.
    /// </summary>
    public static GardenPlacement Remap(GardenPlacement p, DisplaySetup setup)
    {
        var m = setup.ByDevice(p.Monitor) ?? setup.Primary;
        var waW = m.Work.Width / m.Scale;
        var waH = m.Work.Height / m.Scale;
        var width = Math.Min(p.Width, waW);
        var height = Math.Min(p.Height, waH);
        var x = Math.Clamp(p.RelX * waW, 0, Math.Max(0, waW - width));
        var y = Math.Clamp(p.RelY * waH, 0, Math.Max(0, waH - height));
        return new GardenPlacement
        {
            Monitor = m.Device,
            X = x,
            Y = y,
            RelX = waW > 0 ? x / waW : 0,
            RelY = waH > 0 ? y / waH : 0,
            Width = width,
            Height = height,
        };
    }

    /// <summary>Window rectangle in physical pixels, kept fully inside the monitor's work area.</summary>
    public static RECT ToPixels(GardenPlacement p, double visibleHeightDip, DisplaySetup setup)
    {
        var m = setup.ByDevice(p.Monitor) ?? setup.Primary;
        var wa = m.Work;
        var w = Math.Min((int)Math.Round(p.Width * m.Scale), wa.Width);
        var h = Math.Min((int)Math.Round(visibleHeightDip * m.Scale), wa.Height);
        var x = Math.Clamp(wa.Left + (int)Math.Round(p.X * m.Scale), wa.Left, Math.Max(wa.Left, wa.Right - w));
        var y = Math.Clamp(wa.Top + (int)Math.Round(p.Y * m.Scale), wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        return new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }
}
