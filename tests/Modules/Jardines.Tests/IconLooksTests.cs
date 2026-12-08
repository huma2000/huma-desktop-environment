using System.Text.Json;
using Jardines.Models;
using Jardines.Services;

namespace Jardines.Tests;

/// <summary>Icon tint, the wallpaper's main color, and the v0.13 look settings.</summary>
public class IconLooksTests
{
    private static byte[] Pixel(byte r, byte g, byte b, byte a = 255) =>
        new[] { (byte)(b * a / 255), (byte)(g * a / 255), (byte)(r * a / 255), a };

    [Fact]
    public void A_full_tint_turns_mid_grey_into_the_tint_color()
    {
        var p = Pixel(128, 128, 128);
        IconLooks.Tint(p, 200, 40, 40, 1);
        Assert.InRange(p[2], 195, 205); // red
        Assert.InRange(p[1], 35, 45);
        Assert.InRange(p[0], 35, 45);
    }

    [Fact]
    public void Tinting_keeps_dark_dark_light_light_and_transparency()
    {
        var black = Pixel(0, 0, 0);
        var white = Pixel(255, 255, 255);
        var clear = new byte[] { 0, 0, 0, 0 };
        IconLooks.Tint(black, 200, 40, 40, 1);
        IconLooks.Tint(white, 200, 40, 40, 1);
        IconLooks.Tint(clear, 200, 40, 40, 1);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, black);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, white);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, clear);
    }

    [Fact]
    public void A_half_transparent_pixel_stays_premultiplied()
    {
        var p = Pixel(128, 128, 128, 128);
        IconLooks.Tint(p, 255, 255, 255, 1);
        Assert.Equal(128, p[3]);
        Assert.All(p.Take(3), c => Assert.True(c <= 128)); // a premultiplied channel never exceeds alpha
    }

    [Fact]
    public void Strength_mixes_the_icon_color_with_the_tint()
    {
        var none = Pixel(10, 200, 10);
        IconLooks.Tint(none, 200, 40, 40, 0);
        Assert.Equal(Pixel(10, 200, 10), none);

        var half = Pixel(10, 200, 10);
        IconLooks.Tint(half, 200, 40, 40, 0.5);
        Assert.InRange(half[2], 11, 199); // between its own red and the tint's
    }

    private static byte[] Image(int n, Func<int, (byte R, byte G, byte B)> color)
    {
        var bytes = new byte[n * 4];
        for (var i = 0; i < n; i++)
        {
            var (r, g, b) = color(i);
            bytes[i * 4] = b;
            bytes[i * 4 + 1] = g;
            bytes[i * 4 + 2] = r;
            bytes[i * 4 + 3] = 255;
        }
        return bytes;
    }

    [Fact]
    public void The_main_color_of_a_mostly_blue_wallpaper_is_blue()
    {
        // 70% blue sky, 30% dark ground.
        var (r, g, b) = IconLooks.MainColor(Image(100, i => i < 70 ? ((byte)40, (byte)110, (byte)200) : ((byte)30, (byte)25, (byte)20)));
        Assert.True(b > r + 60 && b > g, $"{r},{g},{b}");
    }

    [Fact]
    public void A_grey_wallpaper_gives_its_average_color()
    {
        var (r, g, b) = IconLooks.MainColor(Image(100, i => i % 2 == 0 ? ((byte)100, (byte)100, (byte)100) : ((byte)140, (byte)140, (byte)140)));
        Assert.Equal((120, 120, 120), ((int)r, (int)g, (int)b));
    }

    [Theory]
    [InlineData(IconTintScope.All, true, true)]
    [InlineData(IconTintScope.All, false, true)]
    [InlineData(IconTintScope.InGardens, true, true)]
    [InlineData(IconTintScope.InGardens, false, false)]
    [InlineData(IconTintScope.Loose, true, false)]
    [InlineData(IconTintScope.Loose, false, true)]
    public void The_tint_covers_the_icons_its_scope_says(IconTintScope scope, bool inGarden, bool covered) =>
        Assert.Equal(covered, IconLooks.TintCovers(new IconTintSettings { Color = "#336699", Scope = scope }, inGarden));

    [Fact]
    public void No_color_means_no_tint() =>
        Assert.False(IconLooks.TintCovers(new IconTintSettings { Color = null }, true));

    [Theory]
    [InlineData("#336699", 0x33, 0x66, 0x99)]
    [InlineData("336699", 0x33, 0x66, 0x99)]
    [InlineData("#FF336699", 0x33, 0x66, 0x99)]
    public void Hex_colors_parse(string hex, int r, int g, int b) =>
        Assert.Equal(((byte)r, (byte)g, (byte)b), IconLooks.ParseHex(hex));

    [Theory]
    [InlineData("wallpaper")]
    [InlineData("#12")]
    [InlineData("")]
    public void Other_text_is_not_a_color(string text) => Assert.Null(IconLooks.ParseHex(text));

    [Fact]
    public void Older_settings_files_get_rounded_corners_and_nothing_faded_or_hidden()
    {
        var g = JsonSerializer.Deserialize<GardenModel>("""{"Title":"Old"}""")!;
        Assert.Equal(8, g.CornerRadius);
        Assert.False(g.Mica);
        Assert.Equal(GardenFade.Off, g.Fade);
        Assert.False(g.PrivateNames || g.PrivateTitle);

        var c = JsonSerializer.Deserialize<AppConfig>("""{"Version":8}""")!;
        c.Normalize();
        Assert.False(c.IconTint.Enabled);
        Assert.False(c.FadeLooseIcons || c.PrivateLooseNames);
    }

    [Fact]
    public void Corner_radius_and_tint_strength_are_kept_in_range()
    {
        var c = new AppConfig { IconTint = new IconTintSettings { Color = "#fff", Strength = 3 } };
        c.Gardens.Add(new GardenModel { CornerRadius = 500 });
        c.Normalize();
        Assert.Equal(GardenModel.MaxCornerRadius, c.Gardens[0].CornerRadius);
        Assert.Equal(1, c.IconTint.Strength);
    }

    [Fact]
    public void Copying_a_style_copies_corners_material_fade_and_privacy()
    {
        var from = new GardenModel { CornerRadius = 0, Blur = true, Mica = true, Fade = GardenFade.Garden, PrivateNames = true, PrivateTitle = true };
        var to = new GardenModel();
        GardenStyle.Of(from).ApplyTo(to);
        Assert.Equal((0, true, true, GardenFade.Garden, true, true), (to.CornerRadius, to.Blur, to.Mica, to.Fade, to.PrivateNames, to.PrivateTitle));
    }
}
