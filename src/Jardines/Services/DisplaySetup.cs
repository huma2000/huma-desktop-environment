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

    /// <summary>A made-up setup (for tests).</summary>
    internal static DisplaySetup Of(params MonitorInfo[] monitors) => new(monitors.ToList());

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

    /// <summary>A garden's place as typed in the settings: on a monitor, in pixels from the top-left of its usable area.</summary>
    public readonly record struct Exact(string Monitor, int X, int Y, int Width, int Height);

    /// <summary>A placement in the settings' terms (pixels; the height is the open garden's, also while rolled up).</summary>
    public static Exact ToExact(GardenPlacement p, DisplaySetup setup)
    {
        var m = setup.ByDevice(p.Monitor) ?? setup.Primary;
        int Px(double dip) => (int)Math.Round(dip * m.Scale);
        return new Exact(m.Device, Px(p.X), Px(p.Y), Px(p.Width), Px(p.Height));
    }

    /// <summary>
    /// A placement from typed pixels: kept at least <paramref name="minWidthDip"/> by
    /// <paramref name="minHeightDip"/>, no bigger than the monitor's usable area, and inside it.
    /// </summary>
    public static GardenPlacement FromExact(Exact e, DisplaySetup setup, double minWidthDip, double minHeightDip)
    {
        var m = setup.ByDevice(e.Monitor) ?? setup.Primary;
        var wa = m.Work;
        var w = Math.Clamp(e.Width, Math.Min(wa.Width, (int)Math.Ceiling(minWidthDip * m.Scale)), Math.Max(1, wa.Width));
        var h = Math.Clamp(e.Height, Math.Min(wa.Height, (int)Math.Ceiling(minHeightDip * m.Scale)), Math.Max(1, wa.Height));
        var x = Math.Clamp(e.X, 0, Math.Max(0, wa.Width - w));
        var y = Math.Clamp(e.Y, 0, Math.Max(0, wa.Height - h));
        return new GardenPlacement
        {
            Monitor = m.Device,
            X = x / m.Scale,
            Y = y / m.Scale,
            RelX = wa.Width > 0 ? x / (double)wa.Width : 0,
            RelY = wa.Height > 0 ? y / (double)wa.Height : 0,
            Width = w / m.Scale,
            Height = h / m.Scale,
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

/// <summary>Moving everything from one screen to another (or swapping two screens' contents).</summary>
public static class ScreenSwap
{
    /// <summary>
    /// The screen something on <paramref name="device"/> goes to: <paramref name="from"/> goes to
    /// <paramref name="to"/>, and with <paramref name="swap"/> the other way too. Null: it stays.
    /// </summary>
    public static string? Target(string device, string from, string to, bool swap)
    {
        if (string.Equals(device, from, StringComparison.OrdinalIgnoreCase)) return to;
        if (swap && string.Equals(device, to, StringComparison.OrdinalIgnoreCase)) return from;
        return null;
    }

    /// <summary>
    /// A placement on another screen: the same relative spot and the same size (shrunk to fit). A
    /// garden pushed in to fit keeps its relative spot, so moving it back puts it where it was.
    /// </summary>
    public static GardenPlacement Move(GardenPlacement p, string toDevice, DisplaySetup setup)
    {
        var moved = PlacementMath.Remap(new GardenPlacement
        {
            Monitor = toDevice,
            X = p.X,
            Y = p.Y,
            RelX = p.RelX,
            RelY = p.RelY,
            Width = p.Width,
            Height = p.Height,
        }, setup);
        moved.RelX = p.RelX;
        moved.RelY = p.RelY;
        return moved;
    }

    /// <summary>
    /// The icon cell (of size <paramref name="spacing"/>) of a work area's grid nearest a point, kept
    /// inside it. Icons that land on one grid pack without gaps.
    /// </summary>
    public static POINT SnapToGrid(POINT p, RECT work, POINT spacing)
    {
        if (spacing.X <= 0 || spacing.Y <= 0) return p;
        var cols = Math.Max(1, work.Width / spacing.X);
        var rows = Math.Max(1, work.Height / spacing.Y);
        var col = Math.Clamp((int)Math.Round((p.X - work.Left) / (double)spacing.X), 0, cols - 1);
        var row = Math.Clamp((int)Math.Round((p.Y - work.Top) / (double)spacing.Y), 0, rows - 1);
        return new POINT(work.Left + col * spacing.X, work.Top + row * spacing.Y);
    }

    /// <summary>A screen point at the same relative spot of another work area.</summary>
    public static POINT MapPoint(POINT p, RECT fromWork, RECT toWork)
    {
        var rx = fromWork.Width > 0 ? (p.X - fromWork.Left) / (double)fromWork.Width : 0;
        var ry = fromWork.Height > 0 ? (p.Y - fromWork.Top) / (double)fromWork.Height : 0;
        return new POINT(toWork.Left + (int)Math.Round(Math.Clamp(rx, 0, 1) * toWork.Width),
                         toWork.Top + (int)Math.Round(Math.Clamp(ry, 0, 1) * toWork.Height));
    }
}
