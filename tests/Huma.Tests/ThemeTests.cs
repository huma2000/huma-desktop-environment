using System.Windows.Media;

namespace Huma.Tests;

/// <summary>HUMA's theme: one description of the whole look, kept, shared and kept within what works.</summary>
[Collection("Theme")]
public class ThemeTests
{
    [Fact]
    public void A_new_theme_is_humas_own_look_and_missing_colours_come_from_it()
    {
        var spec = new ThemeSpec();
        Assert.Equal(Color.FromRgb(0x2B, 0x2B, 0x2B), spec.Get(ThemeColor.Menu, dark: true));
        Assert.Equal(Color.FromRgb(0xF9, 0xF9, 0xF9), spec.Get(ThemeColor.Menu, dark: false));
        foreach (var color in Enum.GetValues<ThemeColor>())
        {
            Assert.True(ThemePresets.HumaDark.ContainsKey(color), $"dark {color}");
            Assert.True(ThemePresets.HumaLight.ContainsKey(color), $"light {color}");
        }

        spec.Dark[ThemeColor.Menu] = "#102030";
        Assert.Equal(Color.FromRgb(0x10, 0x20, 0x30), spec.Get(ThemeColor.Menu, dark: true));
        Assert.Equal(Color.FromRgb(0xF9, 0xF9, 0xF9), spec.Get(ThemeColor.Menu, dark: false)); // light untouched
        spec.Dark[ThemeColor.Text] = "not a colour";
        Assert.Equal(Color.FromRgb(0xF2, 0xF2, 0xF2), spec.Get(ThemeColor.Text, dark: true));
    }

    [Fact]
    public void A_theme_goes_to_json_and_back_whole_and_an_unreadable_one_is_refused()
    {
        var spec = new ThemeSpec
        {
            Name = "Mine", Mode = AppTheme.Dark, AccentFrom = ThemeAccent.Windows, Font = "Georgia", FontSize = 14,
            Corners = new ThemeCorners { Small = 0, Menu = 2, Surface = 20 },
            Light = { [ThemeColor.Accent] = "#AA5500" }, Dark = { [ThemeColor.Surface] = "#80102030" },
        };
        var back = ThemeSpec.FromJson(spec.ToJson())!;
        Assert.Equal(spec.ToJson(), back.ToJson());
        Assert.Contains("\"Surface\": \"#80102030\"", spec.ToJson()); // names, not numbers: readable and shareable
        Assert.Equal(Color.FromArgb(0x80, 0x10, 0x20, 0x30), back.Get(ThemeColor.Surface, dark: true));

        Assert.Null(ThemeSpec.FromJson("{ not json"));
        var odd = ThemeSpec.FromJson("""{"FontSize": 300, "Corners": {"Small": -5, "Menu": 99, "Surface": 7}, "Dark": {"Menu": "nope", "Text": "#ABC"}, "Name": "  "}""")!;
        Assert.Equal(20, odd.FontSize);
        Assert.Equal((0.0, 16.0, 7.0), (odd.Corners.Small, odd.Corners.Menu, odd.Corners.Surface));
        Assert.False(odd.Dark.ContainsKey(ThemeColor.Menu));
        Assert.Equal("#AABBCC", odd.Dark[ThemeColor.Text]);
        Assert.Equal("HDE", odd.Name);
    }

    [Fact]
    public void The_theme_is_kept_in_theme_json_and_humas_own_is_used_without_one()
    {
        File.Delete(ThemeSpec.FilePath);
        Assert.False(ThemeSpec.Saved);
        Assert.Equal("HDE", ThemeSpec.Load().Name);
        new ThemeSpec { Name = "Kept", FontSize = 15 }.Save();
        Assert.True(ThemeSpec.Saved);
        Assert.Equal(("Kept", 15.0), (ThemeSpec.Load().Name, ThemeSpec.Load().FontSize));
        File.WriteAllText(ThemeSpec.FilePath, "garbage");
        Assert.Equal("HDE", ThemeSpec.Load().Name);
        File.Delete(ThemeSpec.FilePath);
    }

    [Fact]
    public void Every_preset_is_a_whole_readable_theme()
    {
        Loc.AddStrings(new System.Resources.ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly)); // as Program does
        foreach (var (key, make) in ThemePresets.All)
        {
            var spec = make();
            Assert.True(Loc.Get(key) != key, $"{key} has a name");
            Assert.Equal(spec.ToJson(), spec.Copy().Normalize().ToJson()); // already within limits
            foreach (var color in Enum.GetValues<ThemeColor>())
            {
                spec.Get(color, dark: true);
                spec.Get(color, dark: false);
            }
        }
    }

    [Fact]
    public void Bevels_and_title_tabs_are_kept_and_a_bevel_is_lit_from_the_top_left()
    {
        // The look (light or dark) as it is: switching it would reach for windows other tests' application owns.
        var spec = new ThemeSpec
        {
            Mode = Theme.Spec.Mode, Bevel = true, TitleTabs = true,
            Light = { [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#808080" },
            Dark = { [ThemeColor.BevelLight] = "#FFFFFF", [ThemeColor.BevelShadow] = "#808080" },
        };
        var back = ThemeSpec.FromJson(spec.ToJson())!;
        Assert.True(back.Bevel && back.TitleTabs && spec.Copy().Bevel && spec.Copy().TitleTabs);
        Assert.False(ThemeSpec.FromJson("{}")!.Bevel); // themes from before: flat
        var grey = Color.FromRgb(0x80, 0x80, 0x80);
        var before = Theme.Spec;
        try
        {
            Theme.Set(spec, save: false);
            static (Color TopLeft, Color BottomRight) Sides(Brush edge)
            {
                var parts = ((DrawingGroup)((DrawingBrush)edge).Drawing).Children.Cast<GeometryDrawing>().ToList();
                Color At(double x, double y) => ((SolidColorBrush)parts.First(p => p.Geometry.FillContains(new System.Windows.Point(x, y))).Brush).Color;
                return (At(0.3, 0.01), At(0.99, 0.7)); // the top and the right, near the corner they share
            }
            Assert.Equal((Colors.White, grey), Sides(Theme.Edge()));
            Assert.Equal((grey, Colors.White), Sides(Theme.Edge(sunken: true)));
            Assert.Equal(Stretch.Fill, ((DrawingBrush)Theme.Edge()).Stretch); // corner to corner, whatever the shape
            Assert.IsType<DrawingBrush>(Theme.Outline(ThemeColor.SurfaceBorder));
            Assert.True(Theme.Bevelled && Theme.TitleTabs);
            Theme.Set(new ThemeSpec { Mode = spec.Mode }, save: false);
            Assert.IsType<SolidColorBrush>(Theme.Outline(ThemeColor.SurfaceBorder));
        }
        finally
        {
            Theme.Set(before, save: false);
        }
    }

    [Fact]
    public void Each_colour_has_its_own_resource_and_the_old_names_stay()
    {
        var keys = Enum.GetValues<ThemeColor>().Select(Theme.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Equal("Huma.MenuBackground", Theme.Key(ThemeColor.Menu));
        Assert.Equal("Huma.MenuForeground", Theme.Key(ThemeColor.Text));
        Assert.Equal("Huma.Accent", Theme.Key(ThemeColor.Accent));
    }

    [Fact]
    public void Text_sizes_grow_with_the_themes_size_and_errors_have_a_color_of_their_own()
    {
        var before = Theme.Spec;
        try
        {
            Theme.Set(new ThemeSpec(), save: false);
            Assert.Equal(11, Theme.Scaled(11)); // the default size: as given
            Theme.Set(new ThemeSpec { FontSize = 18 }, save: false);
            Assert.Equal(21, Theme.Scaled(14)); // half again
            Assert.Equal(16.5, Theme.Scaled(11));
            Assert.Equal("Huma.Error", Theme.Key(ThemeColor.Error));
            Assert.NotEqual(new ThemeSpec().Get(ThemeColor.Error, dark: true), new ThemeSpec().Get(ThemeColor.Error, dark: false));
        }
        finally
        {
            Theme.Set(before, save: false);
        }
    }
}
