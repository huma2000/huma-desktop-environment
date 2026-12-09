using System.Windows.Media;

namespace Huma.Tests;

/// <summary>The color picker: any color, through hue, saturation and brightness, and the ones used lately.</summary>
public class ColorPickerTests
{
    [Theory]
    [InlineData("#FFCB00")]
    [InlineData("#336698")]
    [InlineData("#D8D8D8")]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#12AB7F")]
    [InlineData("#80FF0000")]
    public void A_color_comes_back_the_same_from_hue_saturation_and_brightness(string text)
    {
        var color = ThemeSpec.Parse(text)!.Value;
        var (h, s, v) = ColorMath.ToHsv(color);
        Assert.Equal(color, ColorMath.FromHsv(h, s, v, color.A));
    }

    [Fact]
    public void Hue_saturation_and_brightness_mean_what_they_say()
    {
        var (h, s, v) = ColorMath.ToHsv(Colors.Red);
        Assert.Equal((0d, 1d, 1d), (h, s, v));
        Assert.Equal(120, ColorMath.ToHsv(Color.FromRgb(0, 255, 0)).H, 3);
        Assert.Equal(240, ColorMath.ToHsv(Colors.Blue).H, 3);
        Assert.Equal(0, ColorMath.ToHsv(Colors.Gray).S, 3);
        Assert.Equal(Colors.Red, ColorMath.FromHsv(360, 1, 1)); // the hue goes round
        Assert.Equal(Color.FromRgb(0, 255, 255), ColorMath.FromHsv(-180, 1, 1));
    }

    [Fact]
    public void The_latest_color_goes_first_once_and_only_a_few_are_kept()
    {
        var recent = ColorPicker.WithRecent(new[] { "#111111", "#222222" }, "#222222");
        Assert.Equal(new[] { "#222222", "#111111" }, recent);
        Assert.Equal(new[] { "#aaaaaa", "#111111" }, ColorPicker.WithRecent(new[] { "#AAAAAA", "#111111" }, "#aaaaaa"));
        var many = Enumerable.Range(0, 40).Select(i => $"#0000{i:X2}");
        Assert.Equal(16, ColorPicker.WithRecent(many, "#FFFFFF").Count);
    }
}
