using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// How a garden looks, without what it is or where it is: copied from one garden and pasted onto
/// others (garden menu → Copy style / Paste style, or the settings window).
/// </summary>
public sealed record GardenStyle(
    string Color, double Opacity, bool Blur,
    string TitleFont, double TitleSize, bool TitleBold, TitleAlignment TitleAlign, bool HideTitle, double? TitleOpacity,
    GardenIconStyle IconStyle, PortalView View, int IconSize, bool ShowLabels, int LabelLines,
    bool Mica = false, int CornerRadius = 8, GardenFade Fade = GardenFade.Off, bool PrivateNames = false, bool PrivateTitle = false,
    TabStyle TabStyle = TabStyle.Flat, bool Thumbnails = true, string? Picture = null, PictureFit PictureFit = PictureFit.Fill)
{
    /// <summary>The style copied last (kept while Jardines runs).</summary>
    public static GardenStyle? Copied { get; set; }

    public static GardenStyle Of(GardenModel g) => new(
        g.Color, g.Opacity, g.Blur,
        g.TitleFont, g.TitleSize, g.TitleBold, g.TitleAlign, g.HideTitle, g.TitleOpacity,
        g.IconStyle, g.View, g.IconSize, g.ShowLabels, g.LabelLines,
        g.Mica, g.CornerRadius, g.Fade, g.PrivateNames, g.PrivateTitle, g.TabStyle, g.Thumbnails, g.Picture, g.PictureFit);

    /// <summary>
    /// Gives <paramref name="g"/> this look. The icon style (real or drawn icons) only applies to
    /// standard gardens; portals always draw their folder.
    /// </summary>
    public void ApplyTo(GardenModel g)
    {
        g.Color = Color;
        g.Opacity = Opacity;
        g.Blur = Blur;
        g.TitleFont = TitleFont;
        g.TitleSize = TitleSize;
        g.TitleBold = TitleBold;
        g.TitleAlign = TitleAlign;
        g.HideTitle = HideTitle;
        g.TitleOpacity = TitleOpacity;
        if (g.Kind == GardenKind.Standard) g.IconStyle = IconStyle;
        g.View = View;
        g.IconSize = IconSize;
        g.ShowLabels = ShowLabels;
        g.LabelLines = LabelLines;
        g.Mica = Mica;
        g.CornerRadius = CornerRadius;
        g.Fade = Fade;
        g.PrivateNames = PrivateNames;
        g.PrivateTitle = PrivateTitle;
        g.TabStyle = TabStyle;
        g.Thumbnails = Thumbnails;
        g.Picture = Picture;
        g.PictureFit = PictureFit;
    }
}
