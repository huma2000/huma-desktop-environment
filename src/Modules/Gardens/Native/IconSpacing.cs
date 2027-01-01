using System.Runtime.InteropServices;

namespace Gardens.Native;

/// <summary>
/// Windows' desktop icon spacing (Personalization → Desktop icon spacing in older Windows): the
/// distance between icon columns and rows. Saved in the user's profile, so it stays without Gardens.
/// </summary>
internal static class IconSpacing
{
    private const uint SPI_ICONHORIZONTALSPACING = 0x000D, SPI_ICONVERTICALSPACING = 0x0018, SPIF_UPDATEINIFILE = 0x1;
    /// <summary>The range Windows accepts, and its default, in pixels at 100% scaling.</summary>
    private const int Min96 = 32, Max96 = 182, Default96 = 75;

    /// <summary>
    /// The same in pixels at the system DPI, the unit Windows gets and sets the spacing in (its
    /// default of -1125 twips is 75 px at 100% and about 113 px at 150%).
    /// </summary>
    public static int Min => Scaled(Min96);
    public static int Max => Scaled(Max96);
    public static int Default => Scaled(Default96);

    private static int Scaled(int pixels)
    {
        uint dpi;
        try { dpi = GetDpiForSystem(); } catch (EntryPointNotFoundException) { dpi = 96; }
        return (int)Math.Round(pixels * (dpi == 0 ? 96 : dpi) / 96.0);
    }

    public static (int Horizontal, int Vertical)? Get()
    {
        int h = 0, v = 0;
        return SystemParametersInfo(SPI_ICONHORIZONTALSPACING, 0, ref h, 0) && SystemParametersInfo(SPI_ICONVERTICALSPACING, 0, ref v, 0)
            ? (h, v)
            : null;
    }

    /// <summary>
    /// Saves new spacing. It isn't announced to every window (one hung app would hold this up); the
    /// desktop is told separately (see <c>GardenManager.SetIconSpacing</c>).
    /// </summary>
    public static bool Set(int horizontal, int vertical)
    {
        var h = Math.Clamp(horizontal, Min, Max);
        var v = Math.Clamp(vertical, Min, Max);
        var ok = SystemParametersInfo(SPI_ICONHORIZONTALSPACING, (uint)h, IntPtr.Zero, SPIF_UPDATEINIFILE)
                 & SystemParametersInfo(SPI_ICONVERTICALSPACING, (uint)v, IntPtr.Zero, SPIF_UPDATEINIFILE);
        if (!ok) Log.Error($"Setting the desktop icon spacing failed: {Marshal.GetLastWin32Error()}");
        return ok;
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
}
