using static Huma.Core.Native.NativeMethods;

namespace Huma.Core;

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

    /// <summary>The device name of a monitor handle (a window's monitor, say); null if it's gone.</summary>
    public static string? DeviceOf(IntPtr hMonitor) => Describe(hMonitor)?.Device;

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
