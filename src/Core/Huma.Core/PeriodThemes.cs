namespace Huma.Core;

/// <summary>
/// Themes after Windows' and the Mac's versions, oldest first. Only their look: colours, type, edges
/// and how controls and frames are drawn; no picture, sound or font of theirs is used.
/// </summary>
internal static class PeriodThemes
{
    private static ThemeCorners Round(double small, double menu, double surface, double garden) => new() { Small = small, Menu = menu, Surface = surface, Garden = garden };

    public static readonly (string Key, Func<ThemeSpec> Make)[] All =
    [
        ("ThemePresetWindows3", () => new ThemeSpec
        {
            Name = "Windows 3.1 style", Mode = AppTheme.Light, Font = "Arial", Bevel = true, TitleTabs = true,
            Decor = ThemeDecor.Classic, Frame = ThemeFrame.Windows3, Corners = Round(0, 0, 0, 0),
            Light =
            {
                [ThemeColor.Surface] = "#FFFFFF", [ThemeColor.SurfaceBorder] = "#000000", [ThemeColor.Menu] = "#C0C0C0", [ThemeColor.MenuBorder] = "#000000",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#5A5A5A", [ThemeColor.Highlight] = "#A8B4D8", [ThemeColor.Separator] = "#808080",
                [ThemeColor.Dialog] = "#FFFFFF", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#000080", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#808080", [ThemeColor.TitleTab] = "#000080", [ThemeColor.TitleTabText] = "#FFFFFF",
            },
            Dark = { [ThemeColor.TitleTab] = "#000080", [ThemeColor.TitleTabText] = "#FFFFFF" },
        }),
        ("ThemePresetWindows95", () => new ThemeSpec
        {
            Name = "Windows 95 style", Mode = AppTheme.Light, Font = "Tahoma", Bevel = true, TitleTabs = true,
            Decor = ThemeDecor.Classic, Frame = ThemeFrame.Windows95, Corners = Round(0, 0, 0, 0),
            Light =
            {
                [ThemeColor.Surface] = "#C0C0C0", [ThemeColor.SurfaceBorder] = "#808080", [ThemeColor.Menu] = "#C0C0C0", [ThemeColor.MenuBorder] = "#808080",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#505050", [ThemeColor.Highlight] = "#A6B4D6", [ThemeColor.Separator] = "#808080",
                [ThemeColor.Dialog] = "#C0C0C0", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#000080", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#606060", [ThemeColor.TitleTab] = "#000080", [ThemeColor.TitleTabText] = "#FFFFFF",
            },
            Dark = { [ThemeColor.TitleTab] = "#000080", [ThemeColor.TitleTabText] = "#FFFFFF" },
        }),
        ("ThemePresetWindowsXP", () => new ThemeSpec
        {
            Name = "Windows XP style", Mode = AppTheme.Light, Font = "Tahoma", TitleTabs = true,
            Decor = ThemeDecor.Glossy, Frame = ThemeFrame.WindowsXP, Corners = Round(3, 2, 0, 7),
            Light =
            {
                [ThemeColor.Surface] = "#2A63DC", [ThemeColor.SurfaceBorder] = "#0F3FA8", [ThemeColor.Menu] = "#FFFFFF", [ThemeColor.MenuBorder] = "#ACA899",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#646256", [ThemeColor.Highlight] = "#C1D2EE", [ThemeColor.Separator] = "#D6D2C2",
                [ThemeColor.Dialog] = "#ECE9D8", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#316AC5", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.Attention] = "#F0932B", [ThemeColor.Progress] = "#3BB143", [ThemeColor.TitleTab] = "#0A5BE6", [ThemeColor.TitleTabText] = "#FFFFFF",
            },
            Dark = { [ThemeColor.TitleTab] = "#1E4FA8", [ThemeColor.TitleTabText] = "#FFFFFF", [ThemeColor.Accent] = "#4C84DB" },
        }),
        ("ThemePresetWindowsVista", () => new ThemeSpec
        {
            Name = "Windows Vista style", Mode = AppTheme.Light, Decor = ThemeDecor.Glossy, Frame = ThemeFrame.WindowsVista, Corners = Round(3, 2, 0, 6),
            Light =
            {
                [ThemeColor.Surface] = "#1B262E", [ThemeColor.SurfaceBorder] = "#05090C", [ThemeColor.Menu] = "#F1F1F1", [ThemeColor.MenuBorder] = "#979797",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#5C6368", [ThemeColor.Highlight] = "#CDEBF8", [ThemeColor.Separator] = "#D6DADD",
                [ThemeColor.Dialog] = "#F4F6F7", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#1C7BA8", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.Progress] = "#1DB52E", [ThemeColor.TitleTab] = "#34586B", [ThemeColor.TitleTabText] = "#FFFFFF",
            },
            Dark = { [ThemeColor.TitleTab] = "#1B303C", [ThemeColor.TitleTabText] = "#FFFFFF", [ThemeColor.Surface] = "#0E1519", [ThemeColor.Accent] = "#2C93C4" },
        }),
        ("ThemePresetWindows7", () => new ThemeSpec
        {
            Name = "Windows 7 style", Mode = AppTheme.Light, Decor = ThemeDecor.Glossy, Frame = ThemeFrame.Windows7, Corners = Round(3, 3, 0, 6),
            Light =
            {
                [ThemeColor.Surface] = "#B3CBE4", [ThemeColor.SurfaceBorder] = "#5F7C9A", [ThemeColor.Menu] = "#F5F7FA", [ThemeColor.MenuBorder] = "#979797",
                [ThemeColor.Text] = "#111111", [ThemeColor.Hint] = "#5F6A75", [ThemeColor.Highlight] = "#D3E7FA", [ThemeColor.Separator] = "#D9DEE4",
                [ThemeColor.Dialog] = "#F3F6FA", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#2D7FC8", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.Progress] = "#1FB634", [ThemeColor.TitleTab] = "#AFC9E6", [ThemeColor.TitleTabText] = "#000000",
            },
            Dark = { [ThemeColor.TitleTab] = "#3A4A5E", [ThemeColor.TitleTabText] = "#FFFFFF", [ThemeColor.Surface] = "#1D2733", [ThemeColor.Accent] = "#3E93DD" },
        }),
        ("ThemePresetWindows8", () => new ThemeSpec
        {
            Name = "Windows 8 style", Mode = AppTheme.Light, Frame = ThemeFrame.Windows8, Corners = Round(0, 0, 0, 0),
            Light =
            {
                [ThemeColor.Surface] = "#2D6E9E", [ThemeColor.SurfaceBorder] = "#2D6E9E", [ThemeColor.Menu] = "#FFFFFF", [ThemeColor.MenuBorder] = "#9A9A9A",
                [ThemeColor.Text] = "#1A1A1A", [ThemeColor.Hint] = "#6E6E6E", [ThemeColor.Highlight] = "#D1E8FF", [ThemeColor.Separator] = "#D9D9D9",
                [ThemeColor.Dialog] = "#FFFFFF", [ThemeColor.Input] = "#F4F4F4", [ThemeColor.Accent] = "#2672EC", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.TitleTab] = "#6BADF6", [ThemeColor.TitleTabText] = "#000000",
            },
            Dark = { [ThemeColor.TitleTab] = "#1F4E79", [ThemeColor.TitleTabText] = "#FFFFFF", [ThemeColor.Surface] = "#1B2A38", [ThemeColor.Accent] = "#3B86F0" },
        }),
        ("ThemePresetWindows10", () => new ThemeSpec
        {
            Name = "Windows 10 style", AccentFrom = ThemeAccent.Windows, Frame = ThemeFrame.Windows, Corners = Round(0, 0, 0, 0),
            Light =
            {
                [ThemeColor.Surface] = "#E6E6E6", [ThemeColor.SurfaceBorder] = "#CCCCCC", [ThemeColor.Menu] = "#F2F2F2", [ThemeColor.MenuBorder] = "#B8B8B8",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#666666", [ThemeColor.Highlight] = "#DADADA", [ThemeColor.Separator] = "#C8C8C8",
                [ThemeColor.Dialog] = "#FFFFFF", [ThemeColor.Input] = "#F2F2F2", [ThemeColor.Accent] = "#0078D7",
            },
            Dark =
            {
                [ThemeColor.Surface] = "#101010", [ThemeColor.SurfaceBorder] = "#303030", [ThemeColor.Menu] = "#2B2B2B", [ThemeColor.MenuBorder] = "#4A4A4A",
                [ThemeColor.Text] = "#FFFFFF", [ThemeColor.Hint] = "#A0A0A0", [ThemeColor.Highlight] = "#414141", [ThemeColor.Separator] = "#5A5A5A",
                [ThemeColor.Dialog] = "#1A1A1A", [ThemeColor.Input] = "#333333", [ThemeColor.Accent] = "#0078D7",
            },
        }),
        ("ThemePresetSystem7", () => new ThemeSpec
        {
            Name = "Mac System 7 style", Mode = AppTheme.Light, Font = "Verdana", FontSize = 11, TitleTabs = true,
            Decor = ThemeDecor.Classic, Frame = ThemeFrame.System7, Corners = Round(5, 0, 0, 0),
            Light =
            {
                [ThemeColor.Surface] = "#FFFFFF", [ThemeColor.SurfaceBorder] = "#000000", [ThemeColor.Menu] = "#FFFFFF", [ThemeColor.MenuBorder] = "#000000",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#666666", [ThemeColor.Highlight] = "#D0D0D0", [ThemeColor.Separator] = "#A0A0A0",
                [ThemeColor.Dialog] = "#FFFFFF", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#000000", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.TitleTab] = "#FFFFFF", [ThemeColor.TitleTabText] = "#000000",
            },
            Dark =
            {
                [ThemeColor.Surface] = "#000000", [ThemeColor.SurfaceBorder] = "#FFFFFF", [ThemeColor.Menu] = "#000000", [ThemeColor.MenuBorder] = "#FFFFFF",
                [ThemeColor.Text] = "#FFFFFF", [ThemeColor.Hint] = "#A8A8A8", [ThemeColor.Highlight] = "#404040", [ThemeColor.Separator] = "#707070",
                [ThemeColor.Dialog] = "#000000", [ThemeColor.Input] = "#000000", [ThemeColor.Accent] = "#FFFFFF", [ThemeColor.AccentText] = "#000000",
                [ThemeColor.TitleTab] = "#FFFFFF", [ThemeColor.TitleTabText] = "#000000",
            },
        }),
        ("ThemePresetMacOS9", () => new ThemeSpec
        {
            Name = "Mac OS 9 style", Mode = AppTheme.Light, Font = "Verdana", FontSize = 11, Bevel = true, TitleTabs = true,
            Decor = ThemeDecor.Haiku, Frame = ThemeFrame.MacOS9, Corners = Round(3, 0, 0, 0),
            Light =
            {
                [ThemeColor.Surface] = "#DDDDDD", [ThemeColor.SurfaceBorder] = "#777777", [ThemeColor.Menu] = "#DDDDDD", [ThemeColor.MenuBorder] = "#555555",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#606060", [ThemeColor.Highlight] = "#B5B5F0", [ThemeColor.Separator] = "#AAAAAA",
                [ThemeColor.Dialog] = "#DDDDDD", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#5C5CC4", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#888888", [ThemeColor.TitleTab] = "#CCCCCC", [ThemeColor.TitleTabText] = "#000000",
            },
            Dark = { [ThemeColor.TitleTab] = "#CCCCCC", [ThemeColor.TitleTabText] = "#000000", [ThemeColor.Accent] = "#8484E0" },
        }),
        ("ThemePresetMacOSX", () => new ThemeSpec
        {
            Name = "Mac OS X style", Mode = AppTheme.Light, Font = "Lucida Sans Unicode",
            Decor = ThemeDecor.Glossy, Frame = ThemeFrame.MacOSX, Corners = Round(11, 5, 6, 8),
            Light =
            {
                [ThemeColor.Surface] = "#EDEFF2", [ThemeColor.SurfaceBorder] = "#A9AEB6", [ThemeColor.Menu] = "#F7F7F7", [ThemeColor.MenuBorder] = "#A8A8A8",
                [ThemeColor.Text] = "#000000", [ThemeColor.Hint] = "#646464", [ThemeColor.Highlight] = "#CFE0F7", [ThemeColor.Separator] = "#D0D0D0",
                [ThemeColor.Dialog] = "#ECECEC", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#3D80DF", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.TitleTab] = "#D9D9DC", [ThemeColor.TitleTabText] = "#000000",
            },
            Dark = { [ThemeColor.TitleTab] = "#5A5A5E", [ThemeColor.TitleTabText] = "#FFFFFF", [ThemeColor.Accent] = "#4A8DEB" },
        }),
        ("ThemePresetMacOS", () => new ThemeSpec
        {
            Name = "macOS style", Frame = ThemeFrame.MacOS, Corners = Round(6, 9, 18, 14),
            Light =
            {
                [ThemeColor.Surface] = "#F2F2F4", [ThemeColor.SurfaceBorder] = "#D2D2D7", [ThemeColor.Menu] = "#F6F6F6", [ThemeColor.MenuBorder] = "#CFCFD4",
                [ThemeColor.Text] = "#1D1D1F", [ThemeColor.Hint] = "#6E6E73", [ThemeColor.Highlight] = "#DCE9FB", [ThemeColor.Separator] = "#DADADE",
                [ThemeColor.Dialog] = "#F5F5F7", [ThemeColor.Input] = "#FFFFFF", [ThemeColor.Accent] = "#007AFF", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.TitleTab] = "#ECECEE", [ThemeColor.TitleTabText] = "#3A3A3C",
            },
            Dark =
            {
                [ThemeColor.Surface] = "#28282B", [ThemeColor.SurfaceBorder] = "#4A4A4E", [ThemeColor.Menu] = "#2C2C2E", [ThemeColor.MenuBorder] = "#48484A",
                [ThemeColor.Text] = "#F5F5F7", [ThemeColor.Hint] = "#98989D", [ThemeColor.Highlight] = "#2F4465", [ThemeColor.Separator] = "#48484A",
                [ThemeColor.Dialog] = "#1E1E20", [ThemeColor.Input] = "#3A3A3C", [ThemeColor.Accent] = "#0A84FF", [ThemeColor.AccentText] = "#FFFFFF",
                [ThemeColor.TitleTab] = "#323235", [ThemeColor.TitleTabText] = "#E5E5EA",
            },
        }),
    ];
}
