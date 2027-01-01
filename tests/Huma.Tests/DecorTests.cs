using System.IO;
using System.Windows.Media;
using System.Xml.Linq;

namespace Huma.Tests;

/// <summary>Decors: how controls and menus are drawn, swapped as a whole with the theme.</summary>
[Collection("Theme")]
public class DecorTests
{
    [Fact]
    public void Haiku_tints_lighten_towards_white_and_darken_towards_black()
    {
        var panel = Color.FromRgb(216, 216, 216);
        Assert.Equal(Color.FromRgb(255, 255, 255), Theme.Tint(panel, Theme.LightenMax));
        Assert.Equal(Color.FromRgb(240, 240, 240), Theme.Tint(panel, Theme.Lighten2));
        Assert.Equal(panel, Theme.Tint(panel, 1));
        Assert.Equal(Color.FromRgb(152, 152, 152), Theme.Tint(panel, Theme.Darken2));
        Assert.Equal(Color.FromRgb(0, 0, 0), Theme.Tint(panel, 2));
    }

    [Fact]
    public void The_decor_is_kept_and_the_beos_preset_wears_haiku()
    {
        var spec = new ThemeSpec { Decor = ThemeDecor.Haiku };
        Assert.Equal(ThemeDecor.Haiku, spec.Copy().Decor);
        Assert.Equal(ThemeDecor.Modern, new ThemeSpec { Decor = (ThemeDecor)42 }.Normalize().Decor);
        Assert.Equal(ThemeDecor.Modern, new ThemeSpec().Decor);
        var beos = ThemePresets.All.Single(p => p.Key == "ThemePresetBeOS").Make();
        Assert.Equal(ThemeDecor.Haiku, beos.Decor);
    }

    [Fact]
    public void Other_apps_title_bars_take_colours_as_windows_wants_them_and_the_choice_is_kept()
    {
        Assert.Equal(0x0000CBFFu, TitleBarTint.ColorRef(Color.FromRgb(0xFF, 0xCB, 0x00))); // 0x00BBGGRR
        Assert.Equal(0x00986633u, TitleBarTint.ColorRef(Color.FromRgb(0x33, 0x66, 0x98)));
        Assert.True(new ThemeSpec { TintAppTitleBars = true }.Copy().TintAppTitleBars);
        Assert.False(new ThemeSpec().TintAppTitleBars);
        var (front, _, _) = TitleBarTint.Colours(active: true);
        var (back, _, _) = TitleBarTint.Colours(active: false);
        Assert.Equal(Theme.Color(ThemeColor.TitleTab), front);
        Assert.NotEqual(front, back);
    }

    [Fact]
    public void Every_decor_has_every_template_the_styles_ask_for()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Huma.sln"))) root = root.Parent;
        Assert.NotNull(root);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var themes = Path.Combine(root!.FullName, "src", "Core", "Huma.Core", "Themes");
        var asked = new[] { Path.Combine(themes, "Controls.xaml"), Path.Combine(root.FullName, "src", "Huma", "App.xaml") }
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"DynamicResource (Huma\.T\.\w+|Huma\.ScrollBarSize)").Select(m => m.Groups[1].Value))
            .ToHashSet();
        Assert.Contains("Huma.T.MenuItem", asked);
        foreach (var decor in Enum.GetValues<ThemeDecor>())
        {
            var keys = XDocument.Load(Path.Combine(themes, $"Decor.{decor}.xaml")).Root!.Elements().Select(e => (string?)e.Attribute(x + "Key")).ToHashSet();
            foreach (var key in asked) Assert.True(keys.Contains(key), $"{decor} has no {key}");
        }
    }
}
