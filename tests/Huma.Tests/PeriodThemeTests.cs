using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Huma.Tests;

/// <summary>The looks of earlier Windows and Macs, and what a theme from somebody else may hold.</summary>
[Collection("Theme")]
public class PeriodThemeTests
{
    private static void OnSta(Action work)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
        Exception? failed = null;
        var thread = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
    }

    [Theory]
    [InlineData("ThemePresetWindows3", ThemeFrame.Windows3)]
    [InlineData("ThemePresetWindows95", ThemeFrame.Windows95)]
    [InlineData("ThemePresetWindowsXP", ThemeFrame.WindowsXP)]
    [InlineData("ThemePresetWindowsVista", ThemeFrame.WindowsVista)]
    [InlineData("ThemePresetWindows7", ThemeFrame.Windows7)]
    [InlineData("ThemePresetWindows8", ThemeFrame.Windows8)]
    [InlineData("ThemePresetSystem7", ThemeFrame.System7)]
    [InlineData("ThemePresetMacOS9", ThemeFrame.MacOS9)]
    [InlineData("ThemePresetMacOSX", ThemeFrame.MacOSX)]
    [InlineData("ThemePresetMacOS", ThemeFrame.MacOS)]
    public void Each_period_has_its_own_frame_and_readable_text(string key, ThemeFrame frame)
    {
        var spec = ThemePresets.All.Single(p => p.Key == key).Make();
        Assert.Equal(frame, spec.Frame);
        Assert.Equal(frame, spec.Copy().Frame);
        foreach (var dark in new[] { false, true })
        {
            Assert.True(Contrast(spec.Get(ThemeColor.Text, dark), spec.Get(ThemeColor.Menu, dark)) >= 4.5, $"text on menus, dark {dark}");
            Assert.True(Contrast(spec.Get(ThemeColor.Text, dark), spec.Get(ThemeColor.Dialog, dark)) >= 4.5, $"text on windows, dark {dark}");
        }
    }

    private static double Contrast(Color a, Color b)
    {
        static double Of(Color c)
        {
            static double Part(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }
        var (x, y) = (Of(a), Of(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [Fact]
    public void An_unknown_frame_is_the_automatic_one() =>
        Assert.Equal(ThemeFrame.Automatic, new ThemeSpec { Frame = (ThemeFrame)99 }.Normalize().Frame);

    [Fact]
    public void A_windows_frame_follows_the_theme_and_gives_the_content_back() => OnSta(() =>
    {
        var before = Theme.Spec.Copy();
        try
        {
            var content = new TextBlock { Text = "inside" };
            var window = new Window { Title = "HDE", Content = content, Width = 300, Height = 200 };
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle(); // as when it loads
            foreach (var (_, make) in ThemePresets.All)
            {
                Theme.Set(make(), save: false);
                OwnFrame.Update(window);
                if (Theme.Frame == ThemeFrame.Windows) Assert.Same(content, window.Content);
                else
                {
                    var frame = Assert.IsAssignableFrom<OwnFrame>(window.Content);
                    frame.Measure(new Size(300, 200));
                    frame.Arrange(new Rect(0, 0, 300, 200));
                    Assert.True(content.ActualWidth > 0); // the content is inside, smaller than the window
                    Assert.True(content.TransformToAncestor(frame).Transform(new Point(0, 0)).Y >= 15);
                }
            }
            Theme.Set(new ThemeSpec(), save: false);
            OwnFrame.Update(window);
            Assert.Same(content, window.Content);
            window.Close();
        }
        finally { Theme.Set(before, save: false); }
    });

    [Theory]
    [InlineData("ContextColor http://example.com/p.icc 1,1,1,1")] // WPF would fetch the profile
    [InlineData("  contextcolor file://server/share/p.icc 1,1,1")]
    public void A_colour_never_names_a_place(string text) => Assert.Null(ThemeSpec.Parse(text));

    [Theory]
    [InlineData("Georgia", "Georgia")]
    [InlineData("Segoe UI Variable Text", "Segoe UI Variable Text")]
    [InlineData("http://example.com/#Georgia", null)]
    [InlineData(@"\\server\share\#Georgia", null)]
    [InlineData("file:///C:/fonts/#Georgia", null)]
    [InlineData("./#Georgia", null)]
    public void A_font_is_a_name_never_a_place(string text, string? name)
    {
        Assert.Equal(name, ThemeSpec.FontName(text));
        Assert.Equal(name ?? "Segoe UI", new ThemeSpec { Font = text }.Normalize().Font);
    }

    [Fact]
    public void Shell_questions_from_many_threads_are_all_answered_by_a_few()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Parallel.For(0, 60, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ => Assert.True(Huma.Core.Native.ShellInfo.Describe(explorer).IconIndex >= 0));
        Assert.InRange(Huma.Core.Native.ShellInfo.Answering, 1, 6);
    }
}
