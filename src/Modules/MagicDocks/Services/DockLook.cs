using System.Windows.Media;
using MagicDocks.Models;

namespace MagicDocks.Services;

/// <summary>How docks look: their colors and how icons grow under the pointer.</summary>
internal static class DockLook
{
    /// <summary>The background colors offered in the settings (text key, value).</summary>
    public static readonly (string Key, string Value)[] Colors =
    {
        ("DockColorAuto", "auto"), ("DockColorBlack", "#000000"), ("DockColorGraphite", "#303030"),
        ("DockColorWhite", "#FFFFFF"), ("DockColorBlue", "#1E3A5F"), ("DockColorGreen", "#1F4D3A"), ("DockColorPurple", "#3B2A5C"),
        ("DockColorRose", "#F4B6B6"), ("DockColorSand", "#F2D7A6"), ("DockColorLime", "#CDE9A6"),
        ("DockColorSky", "#BFD9F2"), ("DockColorLilac", "#D9C7EE"), ("DockColorPeach", "#F7C9A9"),
    };

    /// <summary>The colors themselves (without "auto"), for tabs, borders and text.</summary>
    public static IEnumerable<(string Key, string Value)> Palette => Colors.Skip(1);

    /// <summary>What the dock's body is painted with while tab <paramref name="tab"/> is shown: its color, or the dock's.</summary>
    public static Color Body(DockSettings dock, int tab, Color theme) =>
        (tab >= 0 && tab < dock.Tabs.Count ? Color(dock.Tabs[tab].Color) : null) ?? Color(dock.Background) ?? theme;

    /// <summary>A tab's own color, or the dock's background.</summary>
    public static Color TabColor(DockSettings dock, int tab, Color theme) =>
        Color(dock.Tabs[tab].Color) ?? Color(dock.Background) ?? theme;

    /// <summary>The outline: the theme's for "auto", none for "none", or the color set.</summary>
    public static Color? Border(string? setting, Color theme) =>
        string.Equals(setting, "none", StringComparison.OrdinalIgnoreCase) ? null : Color(setting) ?? theme;

    /// <summary>
    /// Text on <paramref name="background"/>: the color set, or (automatic) the theme's text colour
    /// <paramref name="themeText"/> if it reads there, otherwise dark or light, whichever reads.
    /// </summary>
    public static Color Text(string? setting, Color background, Color? themeText = null)
    {
        if (Color(setting) is { } own) return own;
        if (themeText is { } theme && Math.Abs(Luminance(theme) - Luminance(background)) >= 0.4) return theme;
        return Luminance(background) > 0.55 ? System.Windows.Media.Color.FromRgb(0x1B, 0x1B, 0x1B) : System.Windows.Media.Color.FromRgb(0xF2, 0xF2, 0xF2);
    }

    /// <summary>How bright a color looks, 0 to 1.</summary>
    public static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>A background setting as a color; null for "auto" (the theme's) or one that can't be read.</summary>
    public static Color? Color(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting) || setting.Equals("auto", StringComparison.OrdinalIgnoreCase)) return null;
        return ThemeSpec.Parse(setting);
    }

    /// <summary>The room around an icon inside its button: less around small icons, so a small dock is thin too.</summary>
    public static double ItemPadding(int iconSize) => Math.Clamp(iconSize / 8.0, 1, 4);

    /// <summary>The space an icon's button takes across the dock, its margin included.</summary>
    public static double ItemSpace(int iconSize) => iconSize + 2 * ItemPadding(iconSize) + 2 * ItemMargin;

    /// <summary>The room around each button.</summary>
    public const double ItemMargin = 1;

    /// <summary>The room between a dock's outline and its buttons.</summary>
    public static double FramePadding(int iconSize) => Math.Clamp(iconSize / 6.4, 1, 5);

    /// <summary>How thick the marks for open windows are: they fit in <see cref="ItemPadding"/>, a little off the icon.</summary>
    public static double MarkThickness(int iconSize) => Math.Clamp(Math.Floor(ItemPadding(iconSize)) - 1, 1, 3);

    /// <summary>How far an icon grows under the pointer, at most, in device-independent pixels.</summary>
    public static double Growth(int iconSize, int zoomPercent) => iconSize * Math.Max(0, zoomPercent - 100) / 100.0;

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
