using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QuickSettings.Services;

/// <summary>
/// Screen brightness for HDE's quick settings (v0.34), without Explorer's flyout:
/// - built-in screens (laptops, tablets): the display driver's brightness (<c>\\.\LCD</c>, the
///   documented <c>IOCTL_VIDEO_*_DISPLAY_BRIGHTNESS</c>), on battery and plugged in alike;
/// - external screens that allow it: DDC/CI (<c>GetMonitorBrightness</c> / <c>SetMonitorBrightness</c>).
/// Slow calls (DDC/CI talks to the screen): call off the UI thread.
/// </summary>
public static class Brightness
{
    private const uint IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS = 0x230494, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x230498, IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS = 0x23049C;

    /// <summary>The brightness, 0 to 100: of the built-in screen, else of the first external one that answers; null if none can be set.</summary>
    public static int? Get()
    {
        lock (Screens)
        {
            if (Builtin() is { } builtin) return builtin;
            var external = External();
            try
            {
                foreach (var (monitor, _) in external)
                    if (GetMonitorBrightness(monitor.Handle, out var min, out var current, out var max) && max > min)
                        return (int)Math.Round(100.0 * (current - min) / (max - min));
                return null;
            }
            finally
            {
                foreach (var (monitor, _) in external) monitor.Dispose(); // all of them, not just those asked
            }
        }
    }

    /// <summary>Sets every screen that can be set to <paramref name="percent"/> (0 to 100).</summary>
    public static void Set(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        lock (Screens)
        {
            SetBuiltin(percent);
            foreach (var (monitor, _) in External())
            {
                using (monitor)
                    if (GetMonitorBrightness(monitor.Handle, out var min, out _, out var max) && max > min)
                        SetMonitorBrightness(monitor.Handle, (uint)(min + Math.Round((max - min) * percent / 100.0)));
            }
        }
    }

    /// <summary>One talk with the screens at a time.</summary>
    private static readonly object Screens = new();
    private static int _wanted = -1, _setting;

    /// <summary>
    /// <see cref="Set"/> off the calling thread, by one worker that applies only the latest value
    /// asked for: sets asked for while one is running can't finish out of order and leave the screen
    /// at an older value.
    /// </summary>
    public static void SetSoon(int percent)
    {
        Volatile.Write(ref _wanted, Math.Clamp(percent, 0, 100));
        if (Interlocked.Exchange(ref _setting, 1) == 0) Task.Run(SetLatest);
    }

    private static void SetLatest()
    {
        while (true)
        {
            var wanted = Interlocked.Exchange(ref _wanted, -1);
            if (wanted < 0)
            {
                Volatile.Write(ref _setting, 0);
                // Asked for again just now: keep going, unless another worker took it.
                if (Volatile.Read(ref _wanted) < 0 || Interlocked.Exchange(ref _setting, 1) != 0) return;
                continue;
            }
            try { Set(wanted); }
            catch (Exception ex) { Huma.Core.Log.Error("Setting the brightness failed", ex); }
        }
    }

    /// <summary>The nearest level the driver supports (its levels, 0 to 100, as it lists them).</summary>
    public static byte Nearest(IReadOnlyList<byte> levels, int percent) =>
        levels.Count == 0 ? (byte)Math.Clamp(percent, 0, 100) : levels.MinBy(l => Math.Abs(l - percent));

    private static int? Builtin()
    {
        using var lcd = Lcd();
        if (lcd is null) return null;
        var now = new byte[3];
        if (!DeviceIoControl(lcd, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, null, 0, now, 3, out _, IntPtr.Zero)) return null;
        // Policy, then the level plugged in, then on battery: the one in use now.
        return GetSystemPowerStatus(out var power) && power.ACLineStatus == 0 ? now[2] : now[1];
    }

    private static void SetBuiltin(int percent)
    {
        using var lcd = Lcd();
        if (lcd is null) return;
        var levels = new byte[256];
        var supported = DeviceIoControl(lcd, IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS, null, 0, levels, 256, out var count, IntPtr.Zero)
            ? levels.Take((int)count).ToArray() : [];
        var level = Nearest(supported, percent);
        var set = new byte[] { 3 /* DISPLAYPOLICY_BOTH */, level, level };
        DeviceIoControl(lcd, IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS, set, 3, null, 0, out _, IntPtr.Zero);
    }

    private static SafeFileHandle? Lcd()
    {
        var handle = CreateFile(@"\\.\LCD", 0xC0000000 /* read, write */, 3 /* share both */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        return null;
    }

    /// <summary>The external screens' physical monitors (each to be disposed).</summary>
    private static List<(PhysicalMonitor Monitor, IntPtr Hmonitor)> External()
    {
        var found = new List<(PhysicalMonitor, IntPtr)>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hmonitor, _, ref _, _) =>
        {
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hmonitor, out var count) && count > 0 && count < 16)
            {
                var monitors = new PHYSICAL_MONITOR[count];
                if (GetPhysicalMonitorsFromHMONITOR(hmonitor, count, monitors))
                    foreach (var monitor in monitors) found.Add((new PhysicalMonitor(monitor.hPhysicalMonitor), hmonitor));
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private sealed class PhysicalMonitor(IntPtr handle) : IDisposable
    {
        public IntPtr Handle { get; } = handle;
        public void Dispose() => DestroyPhysicalMonitor(Handle);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, uint inputSize, byte[]? output, uint outputSize, out uint returned, IntPtr overlapped);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hmonitor, out uint count);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hmonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitor(IntPtr monitor);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr monitor, uint value);
}
