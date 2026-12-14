using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Huma.Core.Native;

/// <summary>
/// The overlay for a laptop's brightness keys without Explorer (v0.34). The keys themselves work
/// without it (the firmware or Windows changes the brightness), but the overlay showing the level
/// is Explorer's. Windows reports each change of the built-in screen's brightness
/// (GUID_VIDEO_CURRENT_MONITOR_BRIGHTNESS); HDE shows its overlay then. Not for changes made in
/// HDE's quick settings (its slider shows the level), and not for external screens (they don't
/// report). Automatic brightness, where the PC has a light sensor, shows it too.
/// </summary>
public static class BrightnessOverlay
{
    private static readonly Guid CurrentBrightness = new("8ffee2c6-2d01-46be-adb9-398addc5b4ff");
    private static HwndSource? _window;
    private static IntPtr _registration;
    private static int _last = -1;

    public static void Start()
    {
        if (_window is not null) return;
        _window = new HwndSource(new HwndSourceParameters("HUMA brightness") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ });
        _window.AddHook(Hook);
        var setting = CurrentBrightness;
        _registration = RegisterPowerSettingNotification(_window.Handle, ref setting, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */);
    }

    public static void Stop()
    {
        if (_registration != IntPtr.Zero) UnregisterPowerSettingNotification(_registration);
        _registration = IntPtr.Zero;
        _window?.Dispose();
        _window = null;
        _last = -1;
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013;
        if (msg != WM_POWERBROADCAST || wParam.ToInt64() != PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero) return IntPtr.Zero;
        // POWERBROADCAST_SETTING: the setting's GUID, the data's length, then the level (0–100).
        if (new Guid(Bytes(lParam, 16)) != CurrentBrightness || Marshal.ReadInt32(lParam, 16) < 4) return IntPtr.Zero;
        var level = Marshal.ReadInt32(lParam, 20);
        if (ShouldShow(_last, level, ShellPanels.QuickSettingsOpen)) KeyOverlay.ShowBrightness(level);
        _last = level;
        return IntPtr.Zero;
    }

    /// <summary>
    /// Whether a report is worth the overlay: not the first (Windows reports the level as soon as
    /// HDE asks), not the same level again, not while HDE's own slider is open.
    /// </summary>
    public static bool ShouldShow(int last, int level, bool quickSettingsOpen) =>
        last >= 0 && level != last && level is >= 0 and <= 100 && !quickSettingsOpen;

    private static byte[] Bytes(IntPtr at, int count)
    {
        var bytes = new byte[count];
        Marshal.Copy(at, bytes, 0, count);
        return bytes;
    }

    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr registration);
}
