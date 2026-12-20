using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Huma.Core;

/// <summary>A colour of the theme, by what it paints. Each has a light and a dark value.</summary>
public enum ThemeColor
{
    /// <summary>Gardens', docks' and desktop widgets' background when theirs is "Automatic".</summary>
    Surface,
    /// <summary>Their outline when "Automatic".</summary>
    SurfaceBorder,
    /// <summary>Menus, flyouts, popups and previews.</summary>
    Menu,
    /// <summary>Menus' and dialogs' outlines and input boxes' borders.</summary>
    MenuBorder,
    /// <summary>Text in menus, dialogs and settings.</summary>
    Text,
    /// <summary>Hints, disabled entries, faint text.</summary>
    Hint,
    /// <summary>What's under the pointer or chosen.</summary>
    Highlight,
    /// <summary>Lines between menu entries.</summary>
    Separator,
    /// <summary>Dialogs and the settings window.</summary>
    Dialog,
    /// <summary>Text boxes, lists, buttons.</summary>
    Input,
    /// <summary>The accent when the theme's accent isn't Windows' (selected tabs, today, links, levels).</summary>
    Accent,
    /// <summary>Text on the accent.</summary>
    AccentText,
    /// <summary>A window asking for attention.</summary>
    Attention,
    /// <summary>Errors and warnings in settings and dialogs.</summary>
    Error,
    /// <summary>A program's progress on its dock icon (a download, a copy).</summary>
    Progress,
    /// <summary>That progress, paused.</summary>
    ProgressPaused,
    /// <summary>That progress, stopped by an error.</summary>
    ProgressError,
    /// <summary>The bar under the progress.</summary>
    ProgressTrack,
    /// <summary>With bevelled edges: the lit side (top and left of what's raised).</summary>
    BevelLight,
    /// <summary>With bevelled edges: the side in shadow (bottom and right).</summary>
    BevelShadow,
    /// <summary>With titles as tabs: a garden's title tab.</summary>
    TitleTab,
    /// <summary>The text on it.</summary>
    TitleTabText,
}

/// <summary>Where the accent colour comes from.</summary>
/// <summary>How controls, menus and HUMA's own window frames are drawn.</summary>
public enum ThemeDecor
{
    /// <summary>HUMA's own: flat, rounded as the corners say.</summary>
    Modern,

    /// <summary>After BeOS and Haiku: raised grey buttons, etched menus, yellow window tabs.</summary>
    Haiku,

    /// <summary>After Windows 11 (Microsoft's Fluent controls): soft fills, an accent pill on what's chosen.</summary>
    Fluent,

    /// <summary>After Windows 95 and 3.1 (and, without bevels, the first Macs): grey buttons raised by two lines, square boxes, the accent on the menu row pointed at.</summary>
    Classic,

    /// <summary>After Windows XP, Vista and 7 and Mac OS X's Aqua: buttons of glass or gel, shining at the top.</summary>
    Glossy,
}

/// <summary>The title bar and edges of HDE's own windows (settings, dialogs).</summary>
public enum ThemeFrame
{
    /// <summary>The decor's own: BeOS's tab with its decor, Windows' frame with the others.</summary>
    Automatic,
    /// <summary>Windows' own.</summary>
    Windows,
    BeOS,
    Windows3,
    Windows95,
    WindowsXP,
    WindowsVista,
    Windows7,
    Windows8,
    System7,
    MacOS9,
    MacOSX,
    MacOS,
}

public enum ThemeAccent
{
    /// <summary>The theme's own (its <see cref="ThemeColor.Accent"/>).</summary>
    Theme,
    /// <summary>Windows' accent colour (Settings → Personalization → Colors), followed as it changes.</summary>
    Windows,
}

/// <summary>Corner roundness, in device-independent pixels.</summary>
public sealed class ThemeCorners
{
    /// <summary>Buttons, boxes, list entries, calendar days.</summary>
    public double Small { get; set; } = 4;
    /// <summary>Menus, flyouts, popups, previews.</summary>
    public double Menu { get; set; } = 6;
    /// <summary>New docks, and desktop widgets (each dock can have its own).</summary>
    public double Surface { get; set; } = 10;
    /// <summary>New gardens (each can have its own).</summary>
    public double Garden { get; set; } = 8;

    public ThemeCorners Copy() => (ThemeCorners)MemberwiseClone();
}

/// <summary>
/// The whole look of HUMA in one place: light or dark, the accent, the type, the corners and every
/// colour for both light and dark. Everything set to "Automatic" (a garden's colour, a dock's
/// background…) follows it, so changing it changes everything at once; anything can still have its
/// own look. Kept in theme.json, and shared as .humatheme files (the same JSON).
/// </summary>
public sealed class ThemeSpec
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Shown in the settings and in shared files.</summary>
    public string Name { get; set; } = "HDE";

    /// <summary>Light, dark, or as Windows' apps are.</summary>
    public AppTheme Mode { get; set; } = AppTheme.Auto;

    public ThemeAccent AccentFrom { get; set; } = ThemeAccent.Theme;

    /// <summary>The font of menus, dialogs, settings and widgets' text (not of icons).</summary>
    public string Font { get; set; } = "Segoe UI";

    /// <summary>Menus' and flyouts' text size; the settings are one point larger.</summary>
    public double FontSize { get; set; } = DefaultFontSize;

    /// <summary>The size every other text size is given for (see <see cref="Theme.Scaled"/>).</summary>
    public const double DefaultFontSize = 12;

    public ThemeCorners Corners { get; set; } = new();

    /// <summary>
    /// Edges drawn raised, lit from the top left (<see cref="ThemeColor.BevelLight"/> above and left,
    /// <see cref="ThemeColor.BevelShadow"/> below and right), and boxes sunk: menus, buttons, docks,
    /// desktop widgets, and gardens following the theme.
    /// </summary>
    public bool Bevel { get; set; }

    /// <summary>Gardens following the theme wear their title as a tab as wide as it, on top of the garden.</summary>
    public bool TitleTabs { get; set; }

    /// <summary>How controls, menus and HUMA's window frames are drawn.</summary>
    public ThemeDecor Decor { get; set; }

    /// <summary>The title bar and edges of HDE's own windows.</summary>
    public ThemeFrame Frame { get; set; }

    /// <summary>
    /// Other apps' title bars in the tab colours too (the one in front in <see cref="ThemeColor.TitleTab"/>,
    /// the others grey, square corners), as far as Windows lets any app's frame be coloured.
    /// </summary>
    public bool TintAppTitleBars { get; set; }

    /// <summary>With the tint on: other apps' windows get a Haiku tab instead of their title bar (experimental, see AppTabs).</summary>
    public bool AppTabs { get; set; }

    /// <summary>Colours for the light look (#RRGGBB or #AARRGGBB); those left out are the HUMA preset's.</summary>
    public Dictionary<ThemeColor, string> Light { get; set; } = new();

    /// <summary>Colours for the dark look.</summary>
    public Dictionary<ThemeColor, string> Dark { get; set; } = new();

    /// <summary>The colour for <paramref name="dark"/> or light: this theme's, or the HUMA preset's.</summary>
    public Color Get(ThemeColor color, bool dark)
    {
        var own = dark ? Dark : Light;
        if (own.TryGetValue(color, out var text) && Parse(text) is { } c) return c;
        return Parse((dark ? ThemePresets.HumaDark : ThemePresets.HumaLight)[color])!.Value;
    }

    /// <summary>A colour as text: #RRGGBB, or #AARRGGBB when it isn't opaque.</summary>
    public static string Format(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>#RGB, #RRGGBB or #AARRGGBB (or a colour name); null if it isn't one.</summary>
    public static Color? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Themes are shared: WPF's "ContextColor <address> …" would fetch a colour profile from wherever it says.
        if (text.Contains("ContextColor", StringComparison.OrdinalIgnoreCase)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text.Trim()); }
        catch (FormatException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    /// <summary>
    /// A font setting as names of installed fonts; null if it says a place instead ("//server/fonts/#Name"):
    /// WPF would load the font from there, and settings come in shared files.
    /// </summary>
    public static string? FontName(string? text) =>
        string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['#', '/', '\\', ':']) >= 0 ? null : text.Trim();

    public ThemeSpec Copy() => new()
    {
        Name = Name, Mode = Mode, AccentFrom = AccentFrom, Font = Font, FontSize = FontSize, Corners = Corners.Copy(),
        Bevel = Bevel, TitleTabs = TitleTabs, Decor = Decor, Frame = Frame, TintAppTitleBars = TintAppTitleBars, AppTabs = AppTabs,
        Light = new Dictionary<ThemeColor, string>(Light), Dark = new Dictionary<ThemeColor, string>(Dark),
    };

    /// <summary>Kept within what still works: a readable size, corners from square to very round, real colours only.</summary>
    public ThemeSpec Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "HDE" : Name.Trim()[..Math.Min(60, Name.Trim().Length)];
        Font = FontName(Font) ?? "Segoe UI";
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, 9, 20) : 12;
        Corners ??= new ThemeCorners();
        Corners.Small = Clamp(Corners.Small, 0, 12, 4);
        Corners.Menu = Clamp(Corners.Menu, 0, 16, 6);
        Corners.Surface = Clamp(Corners.Surface, 0, 32, 10);
        Corners.Garden = Clamp(Corners.Garden, 0, 24, 8);
        if (!Enum.IsDefined(Decor)) Decor = ThemeDecor.Modern;
        if (!Enum.IsDefined(Frame)) Frame = ThemeFrame.Automatic;
        Light = Clean(Light);
        Dark = Clean(Dark);
        return this;

        static double Clamp(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        static Dictionary<ThemeColor, string> Clean(Dictionary<ThemeColor, string>? colors) =>
            (colors ?? new()).Where(p => Enum.IsDefined(p.Key) && Parse(p.Value) is not null)
                             .ToDictionary(p => p.Key, p => Format(Parse(p.Value)!.Value));
    }

    // ------------------------------------------------------------ files

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>A theme from JSON (theme.json or a shared file); null if it can't be read.</summary>
    public static ThemeSpec? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<ThemeSpec>(json, Json)?.Normalize(); }
        catch (JsonException) { return null; }
    }

    /// <summary>Where HUMA keeps the theme in use.</summary>
    public static string FilePath { get; set; } = Path.Combine(HumaPaths.DataFolder, "theme.json");

    /// <summary>The theme in use; the HUMA preset if there's none (or it can't be read).</summary>
    public static ThemeSpec Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                if (FromJson(File.ReadAllText(FilePath)) is { } spec) return spec;
                Log.Error($"The theme ({FilePath}) could not be read; HUMA's own is used");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Reading the theme failed ({FilePath})", ex);
        }
        return ThemePresets.Huma();
    }

    /// <summary>Whether a theme was ever saved (before that, an older setting may say light or dark).</summary>
    public static bool Saved => File.Exists(FilePath);

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath + ".tmp", ToJson());
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error($"Saving the theme failed ({FilePath})", ex);
        }
    }
}

/// <summary>Themes to start from. "HDE" is the default; the others only change what makes them different.</summary>
public static class ThemePresets
{
    public static readonly IReadOnlyDictionary<ThemeColor, string> HumaDark = new Dictionary<ThemeColor, string>
    {
        [ThemeColor.Surface] = "#202020", [ThemeColor.SurfaceBorder] = "#454545", [ThemeColor.Menu] = "#2B2B2B",
        [ThemeColor.MenuBorder] = "#454545", [ThemeColor.Text] = "#F2F2F2", [ThemeColor.Hint] = "#8A8A8A",
        [ThemeColor.Highlight] = "#3D3D3D", [ThemeColor.Separator] = "#454545", [ThemeColor.Dialog] = "#202020",
        [ThemeColor.Input] = "#2D2D2D", [ThemeColor.Accent] = "#4A90E2", [ThemeColor.AccentText] = "#FFFFFF",
        [ThemeColor.Attention] = "#F2A03C", [ThemeColor.Error] = "#E06C6C",
        [ThemeColor.Progress] = "#3CB371", [ThemeColor.ProgressPaused] = "#E8B500", [ThemeColor.ProgressError] = "#E81123",
        [ThemeColor.ProgressTrack] = "#90202020",
        [ThemeColor.BevelLight] = "#5A5A5A", [ThemeColor.BevelShadow] = "#0E0E0E",
        [ThemeColor.TitleTab] = "#3D3D3D", [ThemeColor.TitleTabText] = "#F2F2F2",
    };

    public static readonly IReadOnlyDictionary<ThemeColor, string> HumaLight = new Dictionary<ThemeColor, string>
    {
        [ThemeColor.Surface] = "#F3F3F3", [ThemeColor.SurfaceBorder] = "#D5D5D5", [ThemeColor.Menu] = "#F9F9F9",
        [ThemeColor.MenuBorder] = "#D5D5D5", [ThemeColor.Text] = "#1B1B1B", [ThemeColor.Hint] = "#9A9A9A",
        [ThemeColor.Highlight] = "#E8E8E8", [ThemeColor.Separator] = "#DDDDDD", [ThemeColor.Dialog] = "#F3F3F3",
        [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#2F78C8", [ThemeColor.AccentText] = "#FFFFFF",
        [ThemeColor.Attention] = "#E08A1E", [ThemeColor.Error] = "#C42B1C",
        [ThemeColor.Progress] = "#2E9E5B", [ThemeColor.ProgressPaused] = "#C99A00", [ThemeColor.ProgressError] = "#C42B1C",
        [ThemeColor.ProgressTrack] = "#90D0D0D0",
        [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#9A9A9A",
        [ThemeColor.TitleTab] = "#E0E0E0", [ThemeColor.TitleTabText] = "#1B1B1B",
    };

    /// <summary>The presets offered, by name (each a fresh copy).</summary>
    public static IReadOnlyList<(string Key, Func<ThemeSpec> Make)> All => [.. Own, .. PeriodThemes.All];

    private static readonly (string Key, Func<ThemeSpec> Make)[] Own =
    {
        ("ThemePresetHuma", Huma),
        ("ThemePresetWindows", () => new ThemeSpec
        {
            Name = "Windows", AccentFrom = ThemeAccent.Windows, Font = "Segoe UI Variable Text", Decor = ThemeDecor.Fluent,
            Corners = new ThemeCorners { Small = 4, Menu = 8, Surface = 8, Garden = 8 },
            Dark = { [ThemeColor.Menu] = "#2C2C2C", [ThemeColor.Highlight] = "#383838" },
        }),
        ("ThemePresetGraphite", () => new ThemeSpec
        {
            Name = "Graphite", Mode = AppTheme.Dark, Corners = new ThemeCorners { Small = 2, Menu = 3, Surface = 4, Garden = 3 },
            Dark =
            {
                [ThemeColor.Surface] = "#141414", [ThemeColor.SurfaceBorder] = "#2E2E2E", [ThemeColor.Menu] = "#1C1C1C",
                [ThemeColor.MenuBorder] = "#333333", [ThemeColor.Highlight] = "#2A2A2A", [ThemeColor.Separator] = "#2E2E2E",
                [ThemeColor.Dialog] = "#161616", [ThemeColor.Input] = "#202020", [ThemeColor.Accent] = "#9AA5B1",
                [ThemeColor.AccentText] = "#111111",
            },
        }),
        ("ThemePresetMidnight", () => new ThemeSpec
        {
            Name = "Midnight", Mode = AppTheme.Dark, Corners = new ThemeCorners { Small = 6, Menu = 10, Surface = 14, Garden = 12 },
            Dark =
            {
                [ThemeColor.Surface] = "#141B2D", [ThemeColor.SurfaceBorder] = "#2A3654", [ThemeColor.Menu] = "#1A2238",
                [ThemeColor.MenuBorder] = "#2E3A5C", [ThemeColor.Text] = "#E6ECFF", [ThemeColor.Hint] = "#8792B0",
                [ThemeColor.Highlight] = "#26314F", [ThemeColor.Separator] = "#2E3A5C", [ThemeColor.Dialog] = "#121829",
                [ThemeColor.Input] = "#1E2740", [ThemeColor.Accent] = "#7AA2F7",
            },
        }),
        ("ThemePresetPaper", () => new ThemeSpec
        {
            Name = "Paper", Mode = AppTheme.Light, Font = "Georgia", Corners = new ThemeCorners { Small = 3, Menu = 4, Surface = 6, Garden = 6 },
            Light =
            {
                [ThemeColor.Surface] = "#F4EFE6", [ThemeColor.SurfaceBorder] = "#D8CDBA", [ThemeColor.Menu] = "#FBF8F2",
                [ThemeColor.MenuBorder] = "#D8CDBA", [ThemeColor.Text] = "#2B2620", [ThemeColor.Hint] = "#8C8273",
                [ThemeColor.Highlight] = "#EDE4D3", [ThemeColor.Separator] = "#E2D8C6", [ThemeColor.Dialog] = "#F4EFE6",
                [ThemeColor.Input] = "#FFFDF8", [ThemeColor.Accent] = "#A0522D",
            },
        }),
        ("ThemePresetBeOS", () => new ThemeSpec
        {
            // After BeOS: grey panels raised in bevels, square corners, and the yellow title tab.
            Name = "BeOS style", Mode = AppTheme.Light, Font = "Arial", Bevel = true, TitleTabs = true, Decor = ThemeDecor.Haiku,
            Corners = new ThemeCorners { Small = 0, Menu = 0, Surface = 0, Garden = 0 },
            Light =
            {
                [ThemeColor.Surface] = "#D8D8D8", [ThemeColor.SurfaceBorder] = "#8C8C8C", [ThemeColor.Menu] = "#D8D8D8",
                [ThemeColor.MenuBorder] = "#6C6C6C", [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#7A7A7A",
                [ThemeColor.Highlight] = "#999999", [ThemeColor.Separator] = "#989898", [ThemeColor.Dialog] = "#D8D8D8",
                [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#336698", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.Attention] = "#E89A00", [ThemeColor.Error] = "#CC0000",
                [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#8C8C8C",
                [ThemeColor.TitleTab] = "#FFCB00", [ThemeColor.TitleTabText] = "#000000",
            },
            Dark =
            {
                [ThemeColor.TitleTab] = "#FFCB00", [ThemeColor.TitleTabText] = "#000000",
            },
        }),
    };

    public static ThemeSpec Huma() => new();
}
