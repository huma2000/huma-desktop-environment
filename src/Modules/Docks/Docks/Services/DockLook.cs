using System.Windows.Media;

namespace Docks.Services;

/// <summary>How docks look: their colors and how icons grow under the pointer.</summary>
internal static class DockLook
{
    /// <summary>The background colors offered in the settings (text key, value).</summary>
    public static readonly (string Key, string Value)[] Colors =
    {
        ("DockColorAuto", "auto"), ("DockColorBlack", "#000000"), ("DockColorGraphite", "#303030"),
        ("DockColorWhite", "#FFFFFF"), ("DockColorBlue", "#1E3A5F"), ("DockColorGreen", "#1F4D3A"), ("DockColorPurple", "#3B2A5C"),
    };

    /// <summary>A background setting as a color; null for "auto" (the theme's) or one that can't be read.</summary>
    public static Color? Color(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting) || setting.Equals("auto", StringComparison.OrdinalIgnoreCase)) return null;
        try { return (Color)ColorConverter.ConvertFromString(setting); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// How much an icon grows when the pointer is <paramref name="distance"/> from its middle (along
    /// the dock): fully right under it, less and less over two and a half icons, then not at all.
    /// </summary>
    public static double ZoomAt(double distance, int iconSize, int zoomPercent)
    {
        if (zoomPercent <= 100) return 1;
        var reach = iconSize * 2.5;
        var closeness = Math.Max(0, 1 - distance / reach);
        // Eased, so the icon under the pointer stands out from its neighbours.
        return 1 + (zoomPercent - 100) / 100.0 * Math.Sin(closeness * Math.PI / 2);
    }
}
