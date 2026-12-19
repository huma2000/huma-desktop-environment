using System.Globalization;
using System.Resources;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Spells.Models;
using Spells.Views;

namespace Spells.Tests;

/// <summary>The spell trail's styles: kept in the settings, named in both languages, and drawn.</summary>
public class TrailTests
{
    [Fact]
    public void The_trail_is_a_line_at_first_and_an_unknown_style_goes_back_to_it()
    {
        Assert.Equal(TrailStyle.Line, new SpellSettings().Normalize().Trail);
        Assert.Equal(TrailStyle.Line, new SpellSettings { Trail = (TrailStyle)99 }.Normalize().Trail);
        Assert.Equal(TrailStyle.Bubbles, new SpellSettings { Trail = TrailStyle.Bubbles }.Normalize().Trail);
    }

    [Fact]
    public void Every_style_has_a_name_in_both_languages()
    {
        var strings = new ResourceManager("Spells.Resources.Strings", typeof(SpellSettings).Assembly);
        foreach (var look in Enum.GetValues<TrailStyle>())
        {
            var english = strings.GetString("SpellsTrail" + look, CultureInfo.InvariantCulture);
            var spanish = strings.GetString("SpellsTrail" + look, new CultureInfo("es"));
            Assert.False(string.IsNullOrEmpty(english), look.ToString());
            Assert.False(string.IsNullOrEmpty(spanish), look.ToString());
        }
        Assert.Equal("Hechizos", strings.GetString("SpellsPageTitle", new CultureInfo("es")));
    }

    [Fact]
    public void Only_the_line_style_draws_a_line_and_the_others_keep_their_particles_in_bounds()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var look in Enum.GetValues<TrailStyle>())
                {
                    var painter = new TrailPainter { Look = look, Accent = Colors.Red };
                    painter.Reset();
                    // A long zigzag: far more than the particles allowed at once.
                    for (var i = 0; i < 3000; i++) painter.Add(new Point(20 + i % 260, 20 + (i / 260 % 2 == 0 ? i % 160 : 160 - i % 160)));
                    Assert.True(painter.PointCount > 0, look.ToString());
                    Assert.InRange(painter.ParticleCount, 0, 400);
                    if (look != TrailStyle.Line) Assert.True(painter.ParticleCount > 0, look.ToString());
                    else Assert.Equal(0, painter.ParticleCount);

                    painter.Measure(new Size(300, 200));
                    painter.Arrange(new Rect(0, 0, 300, 200));
                    var bitmap = new RenderTargetBitmap(300, 200, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(painter);
                    var pixels = new byte[300 * 200 * 4];
                    bitmap.CopyPixels(pixels, 300 * 4, 0);
                    Assert.True(pixels.Where((_, i) => i % 4 == 3).Any(a => a > 0), $"{look} drew nothing");

                    // Two points far apart and nothing between them yet but what the style leaves: an unbroken
                    // run along the path is a line, and only Line may have one.
                    painter.Reset();
                    for (var x = 20; x <= 280; x += 4) painter.Add(new Point(x, 100));
                    painter.InvalidateVisual();
                    painter.UpdateLayout();
                    bitmap.Clear();
                    bitmap.Render(painter);
                    bitmap.CopyPixels(pixels, 300 * 4, 0);
                    if (Environment.GetEnvironmentVariable("HUMA_TRAIL_OUT") is { } folder)
                    {
                        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
                        using var file = System.IO.File.Create(System.IO.Path.Combine(folder, look + ".png"));
                        png.Save(file);
                    }
                    if (look is TrailStyle.Line) Assert.True(Enumerable.Range(40, 200).All(x => pixels[(100 * 300 + x) * 4 + 3] > 0), "the line has gaps");
                    if (look is TrailStyle.Glow or TrailStyle.Comet or TrailStyle.Rainbow) // apart: no line
                        Assert.True(Enumerable.Range(40, 200).Count(x => Enumerable.Range(0, 200).All(y => pixels[(y * 300 + x) * 4 + 3] < 8)) >= 8, look + " joins up in a line");

                    painter.Reset();
                    Assert.Equal(0, painter.PointCount);
                    Assert.Equal(0, painter.ParticleCount);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    public void Moving_the_window_moves_what_was_drawn_the_other_way()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var painter = new TrailPainter { Look = TrailStyle.Line };
                painter.Add(new Point(10, 10));
                painter.Add(new Point(50, 10));
                painter.Offset(100, 0); // the window's corner went 100 to the left
                painter.Measure(new Size(200, 40));
                painter.Arrange(new Rect(0, 0, 200, 40));
                var bitmap = new RenderTargetBitmap(200, 40, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(painter);
                byte Alpha(int x, int y)
                {
                    var px = new byte[4];
                    bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
                    return px[3];
                }
                Assert.Equal(0, Alpha(30, 10));    // no longer where it was drawn
                Assert.True(Alpha(130, 10) > 0); // but 100 to the right of it
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
