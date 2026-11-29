using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Jardines.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Jardines.Services;

/// <summary>
/// Light/dark look. Drives Jardines' own menus and dialogs (through the brushes in the
/// application resources, which the styles in App.xaml use) and the "Automatic" garden color.
/// Text on a garden always picks the color that contrasts with that garden's background.
/// </summary>
public static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static AppTheme _preference = AppTheme.Auto;

    public static bool IsDark { get; private set; } = true;

    /// <summary>Raised on the UI thread after the theme changed.</summary>
    public static event Action? Changed;

    public static void Initialize(AppTheme preference)
    {
        _preference = preference;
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
        if (changed) Changed?.Invoke();
    }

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
            Set("Jardines.MenuBackground", 0xFF2B2B2B);
            Set("Jardines.MenuBorder", 0xFF454545);
            Set("Jardines.MenuForeground", 0xFFF2F2F2);
            Set("Jardines.MenuDisabled", 0xFF8A8A8A);
            Set("Jardines.MenuHighlight", 0xFF3D3D3D);
            Set("Jardines.MenuSeparator", 0xFF454545);
            Set("Jardines.DialogBackground", 0xFF202020);
            Set("Jardines.InputBackground", 0xFF2D2D2D);
        }
        else
        {
            Set("Jardines.MenuBackground", 0xFFF9F9F9);
            Set("Jardines.MenuBorder", 0xFFD5D5D5);
            Set("Jardines.MenuForeground", 0xFF1B1B1B);
            Set("Jardines.MenuDisabled", 0xFF9A9A9A);
            Set("Jardines.MenuHighlight", 0xFFE8E8E8);
            Set("Jardines.MenuSeparator", 0xFFDDDDDD);
            Set("Jardines.DialogBackground", 0xFFF3F3F3);
            Set("Jardines.InputBackground", 0xFFFFFFFF);
        }
    }

    private static SolidColorBrush Frozen(uint argb)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        b.Freeze();
        return b;
    }

    /// <summary>Colors the tray menu (WinForms) to match.</summary>
    public static void StyleTrayMenu(Forms.ContextMenuStrip menu)
    {
        menu.Renderer = new Forms.ToolStripProfessionalRenderer(new TrayColors(IsDark)) { RoundedEdges = false };
        var fore = IsDark ? Drawing.Color.FromArgb(0xF2, 0xF2, 0xF2) : Drawing.Color.FromArgb(0x1B, 0x1B, 0x1B);
        void Paint(Forms.ToolStripItemCollection items)
        {
            foreach (Forms.ToolStripItem item in items)
            {
                item.ForeColor = item.Enabled ? fore : Drawing.Color.Gray;
                if (item is Forms.ToolStripMenuItem mi && mi.HasDropDownItems)
                {
                    mi.DropDown.Renderer = menu.Renderer;
                    Paint(mi.DropDownItems);
                }
            }
        }
        Paint(menu.Items);
    }

    private sealed class TrayColors : Forms.ProfessionalColorTable
    {
        private readonly Drawing.Color _bg, _hi, _border, _sep;

        public TrayColors(bool dark)
        {
            UseSystemColors = false;
            _bg = dark ? Drawing.Color.FromArgb(0x2B, 0x2B, 0x2B) : Drawing.Color.FromArgb(0xF9, 0xF9, 0xF9);
            _hi = dark ? Drawing.Color.FromArgb(0x3D, 0x3D, 0x3D) : Drawing.Color.FromArgb(0xE8, 0xE8, 0xE8);
            _border = dark ? Drawing.Color.FromArgb(0x45, 0x45, 0x45) : Drawing.Color.FromArgb(0xD5, 0xD5, 0xD5);
            _sep = _border;
        }

        public override Drawing.Color ToolStripDropDownBackground => _bg;
        public override Drawing.Color ImageMarginGradientBegin => _bg;
        public override Drawing.Color ImageMarginGradientMiddle => _bg;
        public override Drawing.Color ImageMarginGradientEnd => _bg;
        public override Drawing.Color MenuBorder => _border;
        public override Drawing.Color MenuItemBorder => _hi;
        public override Drawing.Color MenuItemSelected => _hi;
        public override Drawing.Color MenuItemSelectedGradientBegin => _hi;
        public override Drawing.Color MenuItemSelectedGradientEnd => _hi;
        public override Drawing.Color MenuItemPressedGradientBegin => _hi;
        public override Drawing.Color MenuItemPressedGradientEnd => _hi;
        public override Drawing.Color SeparatorDark => _sep;
        public override Drawing.Color SeparatorLight => _sep;
        public override Drawing.Color CheckBackground => _hi;
        public override Drawing.Color CheckSelectedBackground => _hi;
        public override Drawing.Color CheckPressedBackground => _hi;
    }
}
