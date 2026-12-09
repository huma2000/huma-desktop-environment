using System.Runtime.InteropServices;
using System.Windows;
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
/// Light/dark look, the same for every module: menus and dialogs (through the Huma.* brushes in the
/// application resources, which the styles in App.xaml and Controls.xaml use), windows' title bars,
/// and "Automatic" colors. Text on a garden always picks the color that contrasts with that garden's
/// background.
/// </summary>
public static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static AppTheme _preference = AppTheme.Auto;

    public static bool IsDark { get; private set; } = true;

    /// <summary>Raised on the UI thread after the theme changed.</summary>
    public static event Action? Changed;

    private static bool _initialized;

    /// <summary>Started by the host; follows Windows' setting until a preference is applied. Once only.</summary>
    public static void Initialize(AppTheme preference)
    {
        if (_initialized)
        {
            Apply(preference);
            return;
        }
        _initialized = true;
        _preference = preference;
        // Every window's title bar in the theme (Windows draws it light unless told otherwise).
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => TitleBar((Window)sender)));
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            // Switching the Windows app theme arrives as a "General" preference change.
            if (e.Category == UserPreferenceCategory.General && _preference == AppTheme.Auto)
                Application.Current?.Dispatcher.InvokeAsync(() => Apply(_preference));
        };
        Apply(preference);
    }

    public static void Apply(AppTheme preference)
    {
        _preference = preference;
        var dark = preference switch
        {
            AppTheme.Light => false,
            AppTheme.Dark => true,
            _ => WindowsUsesDarkApps(),
        };
        var changed = dark != IsDark;
        IsDark = dark;
        UpdateResources();
        if (changed && Application.Current is { } app)
            foreach (Window window in app.Windows) TitleBar(window);
        if (changed) Changed?.Invoke();
    }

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

    /// <summary>The "Automatic" garden color for the current theme.</summary>
    public static Color AutoGardenColor => IsDark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);

    /// <summary>A garden's color setting ("auto" or hex) as a color.</summary>
    public static Color GardenColor(string? setting)
    {
        if (string.IsNullOrEmpty(setting) || setting.Equals("auto", StringComparison.OrdinalIgnoreCase)) return AutoGardenColor;
        try { return (Color)ColorConverter.ConvertFromString(setting); }
        catch { return AutoGardenColor; }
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

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    // ------------------------------------------------------------ menus and dialogs

    private static void UpdateResources()
    {
        if (Application.Current?.Resources is not { } res) return;
        void Set(string key, uint argb) => res[key] = Frozen(argb);

        if (IsDark)
        {
            Set("Huma.MenuBackground", 0xFF2B2B2B);
            Set("Huma.MenuBorder", 0xFF454545);
            Set("Huma.MenuForeground", 0xFFF2F2F2);
            Set("Huma.MenuDisabled", 0xFF8A8A8A);
            Set("Huma.MenuHighlight", 0xFF3D3D3D);
            Set("Huma.MenuSeparator", 0xFF454545);
            Set("Huma.DialogBackground", 0xFF202020);
            Set("Huma.InputBackground", 0xFF2D2D2D);
            Set("Huma.Accent", 0xFF4A90E2);
        }
        else
        {
            Set("Huma.MenuBackground", 0xFFF9F9F9);
            Set("Huma.MenuBorder", 0xFFD5D5D5);
            Set("Huma.MenuForeground", 0xFF1B1B1B);
            Set("Huma.MenuDisabled", 0xFF9A9A9A);
            Set("Huma.MenuHighlight", 0xFFE8E8E8);
            Set("Huma.MenuSeparator", 0xFFDDDDDD);
            Set("Huma.DialogBackground", 0xFFF3F3F3);
            Set("Huma.InputBackground", 0xFFFFFFFF);
            Set("Huma.Accent", 0xFF2F78C8); // a little darker: readable as text on the light background
        }
    }

    private static SolidColorBrush Frozen(uint argb)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        b.Freeze();
        return b;
    }
}
