using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Drawing = System.Drawing;

namespace Huma.Core;

/// <summary>Light or dark look for HUMA's menus, dialogs and "Automatic" colors.</summary>
public enum AppTheme
{
    /// <summary>Follow the Windows app theme (Settings → Personalization → Colors).</summary>
    Auto,
    Light,
    Dark,
}

/// <summary>
/// HUMA's look, the same for every module, from one <see cref="ThemeSpec"/> (theme.json): light or
/// dark, the accent, the type, the corners and every colour. It's put in the application's resources
/// (the Huma.* keys below), which every style and window refers to dynamically, so a change shows at
/// once everywhere; code that paints by hand asks <see cref="Color(ThemeColor)"/> and redraws on
/// <see cref="Changed"/>. Things set to "Automatic" follow it; anything can still have its own look.
/// <para>
/// Resource keys: brushes Huma.MenuBackground, Huma.MenuBorder, Huma.MenuForeground, Huma.MenuDisabled,
/// Huma.MenuHighlight, Huma.MenuSeparator, Huma.DialogBackground, Huma.InputBackground, Huma.Accent,
/// Huma.AccentText, Huma.Attention, Huma.Surface, Huma.SurfaceBorder (Huma.MenuBorder and
/// Huma.SurfaceBorder are bevels when the theme is bevelled; Huma.InputBorder is sunk then, and
/// Huma.MenuBorderSolid is always the plain colour); Huma.FontFamily (FontFamily),
/// Huma.FontSize and Huma.SettingsFontSize (double); Huma.CornerSmall and Huma.CornerMenu (CornerRadius).
/// </para>
/// </summary>
public static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static ThemeSpec _spec = ThemePresets.Huma();
    private static bool _initialized;

    public static bool IsDark { get; private set; } = true;

    /// <summary>The theme in use (a copy: change it with <see cref="Set"/>).</summary>
    public static ThemeSpec Spec => _spec.Copy();

    /// <summary>Raised on the UI thread after anything of the look changed (light or dark, a colour, the type…).</summary>
    public static event Action? Changed;

    /// <summary>Started by the host with the saved theme; follows Windows' light/dark and accent where the theme says so. Once only.</summary>
    public static void Initialize(ThemeSpec spec)
    {
        if (_initialized)
        {
            Set(spec, save: false);
            return;
        }
        _initialized = true;
        _spec = spec.Copy().Normalize();
        // Every window's title bar in the theme (Windows draws it light unless told otherwise).
        // And its text in the theme's font, unless it chose one itself.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                var window = (Window)sender;
                TitleBar(window);
                if (window.ReadLocalValue(Control.FontFamilyProperty) == DependencyProperty.UnsetValue)
                    window.SetResourceReference(Control.FontFamilyProperty, "Huma.FontFamily");
            }));
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            // Switching the Windows app theme arrives as "General"; the accent colour as "General" or "Color".
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color
                && (_spec.Mode == AppTheme.Auto || _spec.AccentFrom == ThemeAccent.Windows))
                Application.Current?.Dispatcher.InvokeAsync(() => Refresh(force: _spec.AccentFrom == ThemeAccent.Windows));
        };
        Refresh(force: true);
    }

    /// <summary>The older way of choosing: only light, dark or automatic (kept in the theme).</summary>
    public static void Apply(AppTheme mode)
    {
        var spec = Spec;
        spec.Mode = mode;
        Set(spec);
    }

    /// <summary>
    /// A setting from before themes existed (Jardines kept light/dark): taken over once, if no
    /// theme was saved yet.
    /// </summary>
    public static void Adopt(AppTheme mode)
    {
        if (ThemeSpec.Saved || mode == _spec.Mode) return;
        Apply(mode);
    }

    /// <summary>A new theme: shown everywhere at once, and kept (unless <paramref name="save"/> is false).</summary>
    public static void Set(ThemeSpec spec, bool save = true)
    {
        _spec = spec.Copy().Normalize();
        if (save) _spec.Save();
        Refresh(force: true);
    }

    private static void Refresh(bool force)
    {
        var dark = _spec.Mode switch
        {
            AppTheme.Light => false,
            AppTheme.Dark => true,
            _ => WindowsUsesDarkApps(),
        };
        var darkChanged = dark != IsDark;
        IsDark = dark;
        if (!darkChanged && !force) return;
        UpdateResources();
        if (darkChanged && Application.Current is { } app)
            foreach (Window window in app.Windows) TitleBar(window);
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ what it is now

    /// <summary>A colour of the theme, for the current light or dark look (the accent from Windows if the theme says so).</summary>
    public static Color Color(ThemeColor color)
    {
        if (color == ThemeColor.Accent && _spec.AccentFrom == ThemeAccent.Windows && WindowsAccent() is { } windows) return windows;
        return _spec.Get(color, IsDark);
    }

    /// <summary>The same as a frozen brush.</summary>
    public static SolidColorBrush Brush(ThemeColor color) => Frozen(Color(color));

    /// <summary>The theme's font for text (icons keep their symbol font).</summary>
    public static FontFamily Font => new(_spec.Font + ", Segoe UI");

    /// <summary>Menus' and flyouts' text size.</summary>
    public static double FontSize => _spec.FontSize;

    public static ThemeCorners Corners => _spec.Corners.Copy();

    /// <summary>
    /// A text size given for the default size (12), grown or shrunk with the theme's size, so
    /// titles, labels and hints keep their proportions (to the half point).
    /// </summary>
    public static double Scaled(double size) => Math.Round(size * _spec.FontSize / ThemeSpec.DefaultFontSize * 2) / 2;

    /// <summary>
    /// Text that must be dark (<paramref name="dark"/>) or light to read on what's behind it: the
    /// theme's text colour if it is that, otherwise near-black or white.
    /// </summary>
    public static Color ReadableText(bool dark)
    {
        var text = Color(ThemeColor.Text);
        if (dark == Luminance(text) < 0.5) return text;
        return dark ? System.Windows.Media.Color.FromRgb(0x1B, 0x1B, 0x1B) : Colors.White;
    }

    /// <summary>A font setting: "auto" (or none) is the theme's font.</summary>
    public static FontFamily FontOf(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting) || setting.Equals("auto", StringComparison.OrdinalIgnoreCase)) return Font;
        try { return new FontFamily(setting); }
        catch (ArgumentException) { return Font; }
    }

    /// <summary>Edges are bevelled (raised and sunk) in this theme.</summary>
    public static bool Bevelled => _spec.Bevel;

    /// <summary>Gardens following the theme wear their title as a tab.</summary>
    public static bool TitleTabs => _spec.TitleTabs;

    /// <summary>
    /// A bevelled edge as one brush for a border: lit on the top and left, in shadow on the bottom
    /// and right (the other way round when <paramref name="sunken"/>). The split runs from corner to
    /// corner, as a bevel's mitre does.
    /// </summary>
    public static Brush Edge(bool sunken = false)
    {
        var light = Color(ThemeColor.BevelLight);
        var shadow = Color(ThemeColor.BevelShadow);
        var (first, second) = sunken ? (shadow, light) : (light, shadow);
        // Two triangles of a unit square, stretched to the border's box: the split stays on its
        // corners whatever its shape (a gradient's wouldn't: it's square to the box's real diagonal).
        var brush = new DrawingBrush(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Frozen(first), null, Geometry.Parse("M0,0 L1,0 L0,1 Z")),
                new GeometryDrawing(Frozen(second), null, Geometry.Parse("M1,0 L1,1 L0,1 Z")),
            },
        })
        { Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }

    /// <summary>An outline of the theme's: bevelled when the theme is, otherwise <paramref name="color"/>.</summary>
    public static Brush Outline(ThemeColor color) => _spec.Bevel ? Edge() : Brush(color);

    /// <summary>The "Automatic" background of gardens, docks and desktop widgets.</summary>
    public static Color AutoGardenColor => Color(ThemeColor.Surface);

    private static Color? WindowsAccent() =>
        SystemParameters.WindowGlassBrush is SolidColorBrush { } glass ? System.Windows.Media.Color.FromRgb(glass.Color.R, glass.Color.G, glass.Color.B) : null;

    // ------------------------------------------------------------ title bars

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>A window's title bar, dark or light as the theme is.</summary>
    public static void TitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static bool WindowsUsesDarkApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------ garden colors

    /// <summary>A garden's color setting ("auto" or hex) as a color.</summary>
    public static Color GardenColor(string? setting)
    {
        if (string.IsNullOrEmpty(setting) || setting.Equals("auto", StringComparison.OrdinalIgnoreCase)) return AutoGardenColor;
        return ThemeSpec.Parse(setting) ?? AutoGardenColor;
    }

    public static Drawing.Color GardenColorGdi(string? setting)
    {
        var c = GardenColor(setting);
        return Drawing.Color.FromArgb(c.R, c.G, c.B);
    }

    /// <summary>
    /// Whether text on this garden should be dark. A light color only makes a light background
    /// when it's fairly opaque (or blurred); otherwise the wallpaper shows through and white text
    /// with a shadow reads best.
    /// </summary>
    public static bool UseDarkText(Color background, double opacity, bool blur) =>
        Luminance(background) > 0.6 && (opacity >= 0.45 || blur);

    public static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    // ------------------------------------------------------------ resources

    /// <summary>The resource key each colour is published under.</summary>
    public static string Key(ThemeColor color) => color switch
    {
        ThemeColor.Menu => "Huma.MenuBackground",
        ThemeColor.MenuBorder => "Huma.MenuBorder",
        ThemeColor.Text => "Huma.MenuForeground",
        ThemeColor.Hint => "Huma.MenuDisabled",
        ThemeColor.Highlight => "Huma.MenuHighlight",
        ThemeColor.Separator => "Huma.MenuSeparator",
        ThemeColor.Dialog => "Huma.DialogBackground",
        ThemeColor.Input => "Huma.InputBackground",
        _ => "Huma." + color,
    };

    private static void UpdateResources()
    {
        if (Application.Current?.Resources is not { } res) return;
        foreach (var color in Enum.GetValues<ThemeColor>()) res[Key(color)] = Brush(color);
        // Bevelled: outlines raised, boxes one types in sunk; a thin track keeps the plain colour.
        res["Huma.MenuBorderSolid"] = Brush(ThemeColor.MenuBorder);
        res["Huma.InputBorder"] = _spec.Bevel ? Edge(sunken: true) : Brush(ThemeColor.MenuBorder);
        if (_spec.Bevel)
        {
            res["Huma.MenuBorder"] = Edge();
            res["Huma.SurfaceBorder"] = Edge();
        }
        res["Huma.FontFamily"] = Font;
        res["Huma.FontSize"] = _spec.FontSize;
        res["Huma.SettingsFontSize"] = Scaled(13);
        res["Huma.FontSizeSmall"] = Scaled(11);
        res["Huma.FontSizeHint"] = Scaled(12);
        res["Huma.FontSizeHeading"] = Scaled(14);
        res["Huma.FontSizeLarge"] = Scaled(17);
        res["Huma.FontSizeTitle"] = Scaled(20);
        res["Huma.LabelWidth"] = Scaled(190);
        res["Huma.LabelWidthNarrow"] = Scaled(150);
        res["Huma.CornerSmall"] = new CornerRadius(_spec.Corners.Small);
        res["Huma.CornerMenu"] = new CornerRadius(_spec.Corners.Menu);
        res["Huma.CornerPopup"] = new CornerRadius(_spec.Corners.Menu + 4);
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
