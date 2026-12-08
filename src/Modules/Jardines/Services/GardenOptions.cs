using Jardines.Models;

namespace Jardines.Services;

/// <summary>Ways to sort a garden's icons once.</summary>
public enum GardenSort { Name, Type, Date, TimesOpened, Size, Created, Extension, Label }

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

    /// <summary>Title bar opacities offered in the menu (0: transparent, just the text).</summary>
    public static readonly double[] TitleOpacities = { 0, 0.15, 0.3, 0.45, 0.6, 0.75, 0.9, 1 };

    public static readonly (string Key, GardenSort Value)[] Sorts =
    {
        ("SortByName", GardenSort.Name), ("SortByType", GardenSort.Type), ("SortByExtension", GardenSort.Extension),
        ("SortBySize", GardenSort.Size), ("SortByDate", GardenSort.Date), ("SortByCreated", GardenSort.Created),
        ("SortByOpened", GardenSort.TimesOpened), ("SortByLabel", GardenSort.Label),
    };

    public static readonly (string Key, TabStyle Value)[] TabStyles =
        { ("TabStyleFlat", TabStyle.Flat), ("TabStyleSegmented", TabStyle.Segmented), ("TabStyleRounded", TabStyle.Rounded), ("TabStyleMenuOnly", TabStyle.Menu) };

    /// <summary>
    /// The order a sort puts a garden's items in. Folders come first by type and extension, and last by
    /// size (their size isn't counted); dates and sizes go newest or biggest first; times opened goes
    /// most first; labels in their menu order (red first), unlabeled items last. Ties are broken by name.
    /// </summary>
    /// <param name="typeName">The kind of file as Windows names it ("PDF Document"); Windows' own by default.</param>
    public static List<string> Sorted(IEnumerable<string> items, GardenSort by, IReadOnlyDictionary<string, int>? openCounts = null,
                                      Func<string, string>? typeName = null, IReadOnlyDictionary<string, ItemLabel>? labels = null)
    {
        static string Name(string p) => System.IO.Path.GetFileName(p.TrimEnd('\\')).ToLowerInvariant();
        static bool IsFolder(string p) => System.IO.Directory.Exists(p);
        static long Size(string p) => System.IO.File.Exists(p) ? new System.IO.FileInfo(p).Length : -1;
        typeName ??= p => Native.ShellInfo.Describe(p).TypeName;
        var list = items.ToList();
        IOrderedEnumerable<string> ordered = by switch
        {
            GardenSort.TimesOpened => list.OrderByDescending(p => openCounts is null ? 0 : OpenCounts.Of(openCounts, p)),
            GardenSort.Type => list.OrderBy(p => IsFolder(p) ? 0 : 1).ThenBy(p => IsFolder(p) ? "" : typeName(p), StringComparer.CurrentCultureIgnoreCase),
            GardenSort.Extension => list.OrderBy(p => IsFolder(p) ? 0 : 1).ThenBy(p => IsFolder(p) ? "" : System.IO.Path.GetExtension(p).ToLowerInvariant(), StringComparer.Ordinal),
            GardenSort.Size => list.OrderByDescending(Size),
            GardenSort.Date => list.OrderByDescending(p => System.IO.File.GetLastWriteTimeUtc(p).Ticks),
            GardenSort.Created => list.OrderByDescending(p => System.IO.File.GetCreationTimeUtc(p).Ticks),
            GardenSort.Label => list.OrderBy(p => labels?.GetValueOrDefault(p) is { } l and not ItemLabel.None ? (int)l : int.MaxValue),
            _ => list.OrderBy(_ => 0),
        };
        return ordered.ThenBy(Name, StringComparer.Ordinal).ToList();
    }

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

    /// <summary>Corner styles: radius in DIPs (0: square).</summary>
    public static readonly (string Key, int Value)[] Corners =
        { ("CornersSquare", 0), ("CornersSlight", 4), ("CornersRounded", 8), ("CornersRound", 14), ("CornersVeryRound", 20) };

    public static readonly (string Key, GardenFade Value)[] Fades =
        { ("FadeOff", GardenFade.Off), ("FadeIcons", GardenFade.Icons), ("FadeGarden", GardenFade.Garden) };

    /// <summary>Icon tint colors offered (besides the wallpaper's own color and any picked from the screen).</summary>
    public static readonly (string Key, string Value)[] TintColors =
    {
        ("TintSilver", "#C8CDD2"), ("TintSlate", "#5A6B7D"), ("TintSky", "#4FA3E0"), ("TintMint", "#5CC8A0"),
        ("TintGold", "#E0B04F"), ("TintCoral", "#E07A5F"), ("TintRose", "#D9719B"), ("TintViolet", "#9479D9"),
    };

    public static readonly (string Key, IconTintScope Value)[] TintScopes =
        { ("TintScopeAll", IconTintScope.All), ("TintScopeGardens", IconTintScope.InGardens), ("TintScopeLoose", IconTintScope.Loose) };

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
