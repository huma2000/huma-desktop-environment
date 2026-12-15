using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Shell.Services;

/// <summary>
/// HDE's own desktops as the Desktops page sets them up (v0.36): whether each screen switches on
/// its own, and a wallpaper per desktop. A desktop with a picture of its own shows it while it's the
/// one in use (Windows 11 and Plasma do the same for theirs); the others show the wallpaper there
/// was before, and Windows' slideshow waits meanwhile. The picture is set for this session only, so
/// Windows' own wallpaper setting is never changed.
/// </summary>
internal static class DesktopWallpapers
{
    private const uint SPI_SETDESKWALLPAPER = 0x0014, SPI_GETDESKWALLPAPER = 0x0073, SPIF_SENDCHANGE = 0x2;

    /// <summary>The wallpaper before a desktop's own was shown, to put back; null while none of theirs is shown.</summary>
    private static string? _before;
    private static string? _shown;
    private static bool _started;

    /// <summary>A desktop's own picture is shown now (the slideshow waits).</summary>
    public static bool ShowingOwn => _shown is not null;

    public static void Start()
    {
        if (_started) return;
        _started = true;
        DesktopPlans.Changed += Follow;
        HdeDesktops.Changed += Apply;
        SystemEvents.DisplaySettingsChanged += ScreensChanged;
        Follow();
    }

    public static void Stop()
    {
        if (!_started) return;
        _started = false;
        DesktopPlans.Changed -= Follow;
        HdeDesktops.Changed -= Apply;
        SystemEvents.DisplaySettingsChanged -= ScreensChanged;
        PutBack();
    }

    /// <summary>The Desktops page changed something: per screen or not, and the pictures.</summary>
    private static void Follow()
    {
        HdeDesktops.PerScreen = DesktopPlans.Current.HdePerScreen;
        Apply();
    }

    /// <summary>
    /// A screen came or went while each screen has its own desktops: every window shown again (one
    /// hidden on a screen that's gone could otherwise not be reached).
    /// </summary>
    private static void ScreensChanged(object? sender, EventArgs e)
    {
        if (!HdeDesktops.PerScreen) return;
        HdeDesktops.ShowEverything();
        Apply();
    }

    /// <summary>The picture of the desktop in use, if it has one; else the wallpaper from before.</summary>
    private static void Apply()
    {
        var picture = PictureOf(DesktopPlans.Current.HdeWallpapers, HdeDesktops.Current);
        if (picture is null)
        {
            PutBack();
            return;
        }
        if (picture == _shown) return;
        _before ??= CurrentWallpaper();
        _shown = picture;
        Set(picture);
    }

    /// <summary>A desktop's own picture: given, and still there; null otherwise.</summary>
    public static string? PictureOf(IReadOnlyList<string> pictures, int desktop) =>
        desktop >= 0 && desktop < pictures.Count && !string.IsNullOrWhiteSpace(pictures[desktop]) && File.Exists(pictures[desktop]) ? pictures[desktop] : null;

    private static void PutBack()
    {
        if (_shown is null) return;
        _shown = null;
        if (_before is { } before) Set(before);
        _before = null;
    }

    private static string? CurrentWallpaper()
    {
        var text = new StringBuilder(520);
        return SystemParametersInfoW(SPI_GETDESKWALLPAPER, (uint)text.Capacity, text, 0) ? text.ToString() : null;
    }

    private static void Set(string picture)
    {
        // No SPIF_UPDATEINIFILE: for this session only.
        if (!SystemParametersInfoW(SPI_SETDESKWALLPAPER, 0, picture, SPIF_SENDCHANGE))
            Log.Error("Showing a desktop's wallpaper failed", new System.ComponentModel.Win32Exception());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, string value, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, StringBuilder value, uint flags);
}
