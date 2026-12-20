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
        TouchScroll.Start();
        _spec = spec.Copy().Normalize();
        // Every window's title bar in the theme (Windows draws it light unless told otherwise).
        // And its text in the theme's font, unless it chose one itself.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                var window = (Window)sender;
                TitleBar(window);
                OwnFrame.Update(window);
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
    /// A setting from before themes existed (Gardens kept light/dark): taken over once, if no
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
        if (Application.Current is { } app && app.Dispatcher.CheckAccess())
        {
            foreach (Window window in app.Windows)
            {
                if (darkChanged) TitleBar(window);
                if (window.IsLoaded) OwnFrame.Update(window); // the decor's frame, or Windows' again
            }
            TitleBarTint.Update(_spec.TintAppTitleBars);
            AppTabs.Update(_spec.TintAppTitleBars && _spec.AppTabs);
        }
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
        if (ThemeSpec.FontName(setting) is not { } name || name.Equals("auto", StringComparison.OrdinalIgnoreCase)) return Font;
        try { return new FontFamily(name); }
        catch (ArgumentException) { return Font; }
    }

    /// <summary>Edges are bevelled (raised and sunk) in this theme.</summary>
    public static bool Bevelled => _spec.Bevel;

    /// <summary>How controls, menus and HUMA's window frames are drawn.</summary>
    public static ThemeDecor Decor => _spec.Decor;

    /// <summary>The frame of HDE's own windows: the theme's, or its decor's.</summary>
    public static ThemeFrame Frame => _spec.Frame != ThemeFrame.Automatic ? _spec.Frame : _spec.Decor == ThemeDecor.Haiku ? ThemeFrame.BeOS : ThemeFrame.Windows;

    /// <summary>
    /// A Haiku tint of <paramref name="c"/>: below 1 towards white (0 is white), above 1 towards
    /// black (2 is black), as Haiku's tint_color does.
    /// </summary>
    public static Color Tint(Color c, double tint)
    {
        static byte Lighter(byte x, double t) => (byte)Math.Round(255 - (255 - x) * t);
        static byte Darker(byte x, double t) => (byte)Math.Round(x * (2 - t));
        return tint < 1
            ? System.Windows.Media.Color.FromArgb(c.A, Lighter(c.R, tint), Lighter(c.G, tint), Lighter(c.B, tint))
            : System.Windows.Media.Color.FromArgb(c.A, Darker(c.R, tint), Darker(c.G, tint), Darker(c.B, tint));
    }

    /// <summary>Haiku's tints, by name.</summary>
    public const double LightenMax = 0, Lighten2 = 0.385, Lighten1 = 0.59, Darken1 = 1.147, Darken2 = 1.295, Darken3 = 1.407, Darken4 = 1.555;

    private static ResourceDictionary? _decor;
    private static ThemeDecor? _decorShown;

    /// <summary>The decor's control templates, in the application's resources.</summary>
    private static void ShowDecor(ResourceDictionary res)
    {
        if (_decorShown == _spec.Decor && _decor is not null && res.MergedDictionaries.Contains(_decor)) return;
        var next = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Huma.Core;component/Themes/Decor.{_spec.Decor}.xaml") };
        if (_decor is not null) res.MergedDictionaries.Remove(_decor);
        res.MergedDictionaries.Add(next);
        _decor = next;
        _decorShown = _spec.Decor;
    }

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
        return Split(first, second);
    }

    /// <summary>An edge in <paramref name="first"/> on the top and left and <paramref name="second"/> on the bottom and right.</summary>
    public static Brush Split(Color first, Color second)
    {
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

    /// <summary>Between <paramref name="a"/> (0) and <paramref name="b"/> (1).</summary>
    public static Color Mix(Color a, Color b, double amount)
    {
        byte Part(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
        return System.Windows.Media.Color.FromArgb(Part(a.A, b.A), Part(a.R, b.R), Part(a.G, b.G), Part(a.B, b.B));
    }

    /// <summary>
    /// The Fluent decor's colours, worked out from this theme's the way Windows 11 works out its
    /// own: fills and strokes are the text colour laid thinly over the boxes' and menus' colours
    /// (white over dark, black over light), the accent's states are the accent a little see-through.
    /// The numbers are Windows' (WinUI's light and dark theme resources).
    /// </summary>
    private static void FluentBrushes(ResourceDictionary res)
    {
        var text = Color(ThemeColor.Text);
        var menu = Color(ThemeColor.Menu);
        var input = Color(ThemeColor.Input);
        var accent = Color(ThemeColor.Accent);
        var dark = Luminance(menu) < 0.5;
        Color Thin(Color c, double opacity) => System.Windows.Media.Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B);
        var black = Colors.Black;

        res["Huma.Fluent.Fill"] = Frozen(input);
        res["Huma.Fluent.FillHover"] = Frozen(Mix(input, text, 0.035));
        res["Huma.Fluent.FillPressed"] = Frozen(Mix(input, menu, 0.6));
        res["Huma.Fluent.FillTyping"] = Frozen(dark ? Mix(input, black, 0.3) : Mix(input, Colors.White, 0.8));
        // What a slider's thumb and a check box's empty box sit on.
        res["Huma.Fluent.Solid"] = Frozen(dark ? Mix(menu, text, 0.17) : Mix(input, Colors.White, 0.8));
        res["Huma.Fluent.Box"] = Frozen(dark ? Mix(menu, black, 0.1) : Mix(menu, black, 0.025));
        res["Huma.Fluent.BoxHover"] = Frozen(Mix(menu, text, 0.05));
        res["Huma.Fluent.BoxPressed"] = Frozen(Mix(menu, text, 0.08));
        // Lists' and menus' rows: the text colour, barely there.
        res["Huma.Fluent.Subtle"] = Frozen(Thin(text, dark ? 0.06 : 0.04));
        res["Huma.Fluent.SubtlePressed"] = Frozen(Thin(text, dark ? 0.04 : 0.025));
        res["Huma.Fluent.Strong"] = Frozen(Thin(text, dark ? 0.55 : 0.45));
        res["Huma.Fluent.Divider"] = Frozen(Thin(text, dark ? 0.08 : 0.06));
        res["Huma.Fluent.Flyout"] = Frozen(Thin(black, dark ? 0.2 : 0.06));
        res["Huma.Fluent.TextSecondary"] = Frozen(Thin(text, 0.75));
        res["Huma.Fluent.AccentHover"] = Frozen(Thin(accent, 0.9));
        res["Huma.Fluent.AccentPressed"] = Frozen(Thin(accent, 0.8));
        res["Huma.Fluent.AccentTextPressed"] = Frozen(Thin(Color(ThemeColor.AccentText), 0.7));
        // Edges: one pixel a little darker (light) or lighter (dark) on the side away from the light.
        res["Huma.Fluent.Stroke"] = Elevation(Thin(text, dark ? 0.09 : 0.16), Thin(text, dark ? 0.07 : 0.06), 3, bottom: !dark);
        res["Huma.Fluent.AccentStroke"] = Elevation(Thin(black, dark ? 0.14 : 0.4), Thin(Colors.White, 0.08), 3, bottom: true);
        res["Huma.Fluent.TextStroke"] = Elevation(Thin(text, dark ? 0.55 : 0.45), Thin(text, dark ? 0.07 : 0.06), 2, bottom: true);
        res["Huma.Fluent.TextStrokeTyping"] = Elevation(accent, Thin(text, dark ? 0.07 : 0.06), 2, bottom: true);
    }

    /// <summary>
    /// A border brush in <paramref name="rest"/> with <paramref name="edge"/> along the top (or the
    /// bottom) for the first third of <paramref name="pixels"/>: Windows 11's "elevation" border.
    /// </summary>
    private static Brush Elevation(Color edge, Color rest, double pixels, bool bottom)
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, pixels),
            GradientStops = { new GradientStop(edge, 1 / pixels), new GradientStop(rest, 1 / pixels) },
        };
        // Turned over (about the box's middle) for an edge along the bottom.
        if (bottom) brush.RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// The Classic decor's edges: two lines, white and black outside, the face and a grey inside (and
    /// the other way round pressed). Without bevels, as on the first Macs: one plain line, and what's pressed turns grey.
    /// </summary>
    private static void ClassicBrushes(ResourceDictionary res)
    {
        var panel = Color(ThemeColor.Menu);
        var (grey, dark) = (Tint(panel, 1.333), Tint(panel, 1.95));
        var line = Brush(ThemeColor.MenuBorder);
        Brush Edges(Color first, Color second, Brush flat) => _spec.Bevel ? Split(first, second) : flat;
        res["Huma.Classic.Out"] = Edges(Colors.White, dark, line);
        res["Huma.Classic.In"] = Edges(panel, grey, Brushes.Transparent);
        res["Huma.Classic.OutPressed"] = Edges(dark, Colors.White, line);
        res["Huma.Classic.InPressed"] = Edges(grey, panel, Brushes.Transparent);
        res["Huma.Classic.Sunk"] = Edges(grey, Colors.White, line);
        res["Huma.Classic.SunkIn"] = Edges(dark, panel, Brushes.Transparent);
        res["Huma.Classic.Face"] = _spec.Bevel ? Frozen(panel) : Brush(ThemeColor.Input);
        res["Huma.Classic.Pressed"] = _spec.Bevel ? Frozen(panel) : Brush(ThemeColor.Highlight);
        res["Huma.Classic.Track"] = Frozen(Mix(panel, Luminance(panel) < 0.2 ? Colors.Black : Colors.White, 0.5));
    }

    /// <summary>The Glossy decor's gels: light at the top, a step in the middle, light again at the bottom.</summary>
    private static void GlossBrushes(ResourceDictionary res)
    {
        var input = Color(ThemeColor.Input);
        var menu = Color(ThemeColor.Menu);
        var accent = Color(ThemeColor.Accent);
        var dark = Luminance(menu) < 0.5;
        var face = dark ? Mix(input, Colors.White, 0.08) : Mix(input, Colors.Black, 0.1);
        res["Huma.Gloss.Face"] = Gel(face);
        res["Huma.Gloss.FaceHover"] = Gel(Mix(face, accent, 0.28));
        res["Huma.Gloss.FacePressed"] = Gel(Mix(face, accent, 0.55));
        res["Huma.Gloss.Accent"] = Gel(accent);
        res["Huma.Gloss.AccentAcross"] = Gel(accent, upright: true);
        res["Huma.Gloss.Edge"] = Frozen(dark ? Mix(menu, Colors.White, 0.28) : Mix(menu, Colors.Black, 0.42));
        res["Huma.Gloss.AccentEdge"] = Frozen(Tint(accent, 1.4));
        // The row pointed at: the accent, or (Windows Vista's and 7's) a pale glass.
        var pale = _spec.Frame is ThemeFrame.WindowsVista or ThemeFrame.Windows7;
        res["Huma.Gloss.Row"] = pale ? Gel(Color(ThemeColor.Highlight)) : Gradient(Mix(accent, Colors.White, 0.15), accent);
        res["Huma.Gloss.RowText"] = pale ? Brush(ThemeColor.Text) : Brush(ThemeColor.AccentText);
    }

    /// <summary>A colour as glass or gel: shining down to its middle, deeper from there, lit again at the far side. <paramref name="upright"/>: across instead of down.</summary>
    public static LinearGradientBrush Gel(Color c, bool upright = false, double opacity = 1)
    {
        var light = Luminance(c) > 0.75 ? 1 : 0.8; // white glass shines whiter, a deep colour keeps its depth
        Color At(double white)
        {
            var mixed = Mix(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B), Colors.White, white * light);
            return System.Windows.Media.Color.FromArgb((byte)Math.Round(c.A * opacity), mixed.R, mixed.G, mixed.B);
        }
        var b = new LinearGradientBrush(new GradientStopCollection { new(At(0.62), 0), new(At(0.25), 0.48), new(At(0), 0.52), new(At(0.4), 1) }, upright ? 0 : 90);
        b.Freeze();
        return b;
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

    private static bool _textMenus;

    /// <summary>
    /// Gives every text box the theme's right-click menu. WPF's own Cut/Copy/Paste menu is a private
    /// kind of menu that our menu style can't reach, so it stayed Windows' light one in every decor.
    /// A box that already has a menu (or was told to have none) keeps it.
    /// </summary>
    private static void ThemeTextMenus()
    {
        if (_textMenus) return;
        _textMenus = true;
        RoutedEventHandler give = (sender, _) =>
        {
            if (sender is Control box && box.ReadLocalValue(FrameworkElement.ContextMenuProperty) == DependencyProperty.UnsetValue && box.ContextMenu == null)
                box.ContextMenu = TextMenu();
        };
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.TextBoxBase), FrameworkElement.LoadedEvent, give);
        EventManager.RegisterClassHandler(typeof(PasswordBox), FrameworkElement.LoadedEvent, give);
    }

    /// <summary>Cut, Copy and Paste; each item takes its words and shortcut from the command, in the user's language.</summary>
    private static ContextMenu TextMenu()
    {
        var menu = new ContextMenu();
        foreach (var command in new[] { System.Windows.Input.ApplicationCommands.Cut, System.Windows.Input.ApplicationCommands.Copy, System.Windows.Input.ApplicationCommands.Paste })
            menu.Items.Add(new MenuItem { Command = command });
        return menu;
    }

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
        // Shades of the menus' grey, for decors that draw raised and etched edges (Haiku's tints).
        var panel = Color(ThemeColor.Menu);
        foreach (var (name, tint) in new[] { ("LightenMax", LightenMax), ("Lighten2", Lighten2), ("Lighten1", Lighten1), ("Darken1", Darken1), ("Darken2", Darken2), ("Darken3", Darken3), ("Darken4", Darken4) })
            res["Huma.Shade." + name] = Frozen(Tint(panel, tint));
        res["Huma.ButtonFace"] = Gradient(Tint(panel, Lighten1), Tint(panel, 1.02));
        res["Huma.ButtonFacePressed"] = Gradient(Tint(panel, Darken1), Tint(panel, 1.05));
        res["Huma.TitleTabFace"] = Gradient(Tint(Color(ThemeColor.TitleTab), 0.1925), Color(ThemeColor.TitleTab));
        res["Huma.EdgeRaised"] = Split(Tint(panel, LightenMax), Tint(panel, Darken2));
        res["Huma.EdgeSunken"] = Split(Tint(panel, Darken1), Tint(panel, LightenMax));
        res["Huma.EdgeSunkenInner"] = Split(Tint(panel, Darken4), panel);
        FluentBrushes(res);
        ClassicBrushes(res);
        GlossBrushes(res);
        ShowDecor(res);
        ThemeTextMenus();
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

    /// <summary>From <paramref name="top"/> down to <paramref name="bottom"/>.</summary>
    public static LinearGradientBrush Gradient(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
