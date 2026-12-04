using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// The pixel work behind icon tint, fade and privacy, kept free of windows so it can be tested:
/// recoloring icon pixels, finding a wallpaper's main color, and deciding what a setting covers.
/// </summary>
public static class IconLooks
{
    /// <summary>How much faded icons keep of themselves (the rest is the wallpaper behind them).</summary>
    public const double FadedOpacity = 0.22;

    /// <summary>
    /// Tints premultiplied BGRA pixels in place: each pixel takes the tint color at its own
    /// brightness (dark stays dark, highlights stay light), mixed with its own color by
    /// <paramref name="strength"/> (0..1). Transparency is kept.
    /// </summary>
    public static void Tint(byte[] pbgra, byte tintR, byte tintG, byte tintB, double strength)
    {
        var k = Math.Clamp(strength, 0, 1);
        if (k <= 0) return;
        for (var i = 0; i + 3 < pbgra.Length; i += 4)
        {
            int a = pbgra[i + 3];
            if (a == 0) continue;
            // Unpremultiply.
            var b = pbgra[i] * 255.0 / a;
            var g = pbgra[i + 1] * 255.0 / a;
            var r = pbgra[i + 2] * 255.0 / a;
            var lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
            var (cr, cg, cb) = (Colorize(tintR, lum), Colorize(tintG, lum), Colorize(tintB, lum));
            r += (cr - r) * k;
            g += (cg - g) * k;
            b += (cb - b) * k;
            pbgra[i] = (byte)Math.Round(Math.Clamp(b, 0, 255) * a / 255.0);
            pbgra[i + 1] = (byte)Math.Round(Math.Clamp(g, 0, 255) * a / 255.0);
            pbgra[i + 2] = (byte)Math.Round(Math.Clamp(r, 0, 255) * a / 255.0);
        }
    }

    /// <summary>One channel of the tint at brightness <paramref name="lum"/> (0..1): black → tint at mid-grey → white.</summary>
    private static double Colorize(byte tint, double lum) =>
        lum < 0.5 ? tint * lum * 2 : tint + (255 - tint) * (lum - 0.5) * 2;

    /// <summary>
    /// The main color of an image (BGRA, alpha ignored): the hue most of the colorful pixels share,
    /// at their average color, made a little more vivid so it reads as a tint. Images with hardly
    /// any color (grey wallpapers) give their average color.
    /// </summary>
    public static (byte R, byte G, byte B) MainColor(byte[] bgra)
    {
        const int buckets = 12;
        var weight = new double[buckets];
        var sum = new double[buckets, 3];
        double ar = 0, ag = 0, ab = 0;
        var n = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            double b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            ar += r; ag += g; ab += b; n++;
            var (h, s, v) = Hsv(r, g, b);
            var w = s * v; // vivid, not dark: the colors people see as "the wallpaper's color"
            if (w < 0.04) continue;
            var k = (int)(h / 360 * buckets) % buckets;
            weight[k] += w;
            sum[k, 0] += r * w; sum[k, 1] += g * w; sum[k, 2] += b * w;
        }
        if (n == 0) return (128, 128, 128);

        var best = 0;
        for (var k = 1; k < buckets; k++) if (weight[k] > weight[best]) best = k;
        // Too little color anywhere: the plain average.
        if (weight[best] < n * 0.02) return ((byte)(ar / n), (byte)(ag / n), (byte)(ab / n));

        var (bh, bs, bv) = Hsv(sum[best, 0] / weight[best], sum[best, 1] / weight[best], sum[best, 2] / weight[best]);
        return FromHsv(bh, Math.Min(1, Math.Max(bs, 0.45)), Math.Clamp(bv, 0.55, 0.95));
    }

    /// <summary>Whether the icon tint covers an icon that is (or isn't) in a garden.</summary>
    public static bool TintCovers(IconTintSettings tint, bool inGarden) =>
        tint.Enabled && tint.Scope switch
        {
            IconTintScope.InGardens => inGarden,
            IconTintScope.Loose => !inGarden,
            _ => true,
        };

    /// <summary>Parses "#RRGGBB" (or "RRGGBB"); null for anything else.</summary>
    public static (byte R, byte G, byte B)? ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 8) h = h[2..]; // #AARRGGBB: the alpha doesn't matter for a tint
        if (h.Length != 6 || !int.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var v)) return null;
        return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    private static (double H, double S, double V) Hsv(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        var v = max / 255;
        var s = max <= 0 ? 0 : d / max;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, s, v);
    }

    private static (byte, byte, byte) FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (h % 360) switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return ((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
