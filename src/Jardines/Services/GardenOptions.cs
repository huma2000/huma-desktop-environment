using Jardines.Models;

namespace Jardines.Services;

/// <summary>Choices offered for a garden, shared by its right-click menu and the settings window.</summary>
public static class GardenOptions
{
    /// <summary>Color names (translation keys) and values; "auto" follows the theme.</summary>
    public static readonly (string Key, string Value)[] Palette =
    {
        ("ColorAuto", "auto"),
        ("ColorCharcoal", "#202020"), ("ColorSlateBlue", "#1E3A5F"), ("ColorForest", "#1E4D2B"), ("ColorTeal", "#1E5555"),
        ("ColorPlum", "#3B1E5F"), ("ColorWine", "#5F1E2A"), ("ColorAmber", "#6B4A12"), ("ColorBlack", "#000000"),
        ("ColorSnow", "#F3F3F3"), ("ColorSand", "#E8DCC4"), ("ColorSky", "#CFE3F5"),
    };

    public static readonly double[] Opacities = { 0.15, 0.3, 0.45, 0.6, 0.75, 0.9 };

    /// <summary>Fonts offered first for titles (only the installed ones are shown).</summary>
    public static readonly string[] TitleFonts =
    {
        "Segoe UI", "Segoe UI Variable Display", "Bahnschrift", "Calibri", "Candara", "Cambria", "Georgia",
        "Trebuchet MS", "Consolas", "Segoe Print",
    };

    public static readonly double[] TitleSizes = { 11, 12, 13, 14, 16, 18, 20, 24 };

    public static readonly (string Key, TitleAlignment Value)[] Alignments =
        { ("AlignLeft", TitleAlignment.Left), ("AlignCenter", TitleAlignment.Center), ("AlignRight", TitleAlignment.Right) };

    public static readonly (string Key, PortalView Value)[] Views =
        { ("ViewIcons", PortalView.Icons), ("ViewList", PortalView.List), ("ViewDetails", PortalView.Details) };

    public static readonly (string Key, int Value)[] IconSizes =
        { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 64), ("IconExtraLarge", 96) };

    public static readonly (string Key, GardenOverflow Value)[] Overflows =
        { ("OverflowGrow", GardenOverflow.Grow), ("OverflowScroll", GardenOverflow.Scroll) };

    public static readonly (string Key, GardenIconStyle Value)[] IconStyles =
        { ("IconStyleDesktop", GardenIconStyle.Desktop), ("IconStyleDrawn", GardenIconStyle.Drawn) };

    // ------------------------------------------------------------ auto-sort rules as text

    /// <summary>Rules as the user types them: ".pdf, .docx, folder" (the folder keyword translated).</summary>
    public static string FormatRules(IEnumerable<string> rules)
    {
        var keyword = Loc.Get("FolderKeyword");
        return string.Join(", ", rules.Select(r => r == "folder" ? keyword : r));
    }

    /// <summary>
    /// Parses typed rules. Stored with the language-neutral keyword "folder"; the translated keyword is
    /// accepted too, and extensions get their dot.
    /// </summary>
    public static List<string> ParseRules(string text)
    {
        var keyword = Loc.Get("FolderKeyword").ToLowerInvariant();
        return text
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(r => r.ToLowerInvariant())
            .Select(r => r == "folder" || r == keyword ? "folder" : r.StartsWith('.') ? r : "." + r)
            .Distinct()
            .ToList();
    }
}
