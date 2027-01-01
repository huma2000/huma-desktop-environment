using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Huma.Tests;

[Collection("Theme")]
public class SplashTests
{
    private static void OnSta(Action work)
    {
        // WPF knows pack:// addresses (the logo's) once its Application class has been used, which HDE always has by then.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
        Exception? failed = null;
        var thread = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
    }

    [Fact]
    public void Every_module_and_settings_page_has_an_icon_of_its_own()
    {
        OnSta(() =>
        {
            var ids = ModuleCatalog.Known.Select(e => e.Id).Concat(["appearance", "shortcuts", "modules", "huma"]).ToList();
            Assert.All(ids, id => Assert.True(HumaIcons.Has(id), id));
            var icons = ids.Select(HumaIcons.Of).ToList();
            Assert.Equal(ids.Count, icons.Distinct().Count());
            Assert.All(icons, i => Assert.True(i.IsFrozen)); // the splash shows them on its own thread
            Assert.All(icons, i => Assert.Equal(i.Width, i.Height, 3));
            Assert.Same(HumaIcons.Of("huma"), HumaIcons.Of("a module from elsewhere"));
        });
    }

    [Fact]
    public void A_modules_name_is_its_description_up_to_the_colon()
    {
        Assert.All(ModuleCatalog.Known, e => Assert.DoesNotContain(':', ModuleCatalog.NameOf(e.Id)));
        Assert.Equal("elsewhere", ModuleCatalog.NameOf("elsewhere"));
    }

    [Fact]
    public void Its_look_is_the_themes_and_can_be_used_on_another_thread()
    {
        OnSta(() =>
        {
            var look = Splash.Look.Now();
            Assert.All(new[] { look.Back, look.Edge, look.Text, look.Hint, look.Accent, look.Track, look.TrackEdge }, b => Assert.True(b.IsFrozen));
            Assert.Equal(Theme.Color(ThemeColor.Dialog), ((SolidColorBrush)look.Back).Color);
            Assert.Equal(Theme.Color(ThemeColor.Accent), ((SolidColorBrush)look.Accent).Color);
        });
    }

    [Fact]
    public void The_splash_screen_and_the_language_are_kept()
    {
        var read = System.Text.Json.JsonSerializer.Deserialize<HostSettings>("{}")!;
        Assert.True(read.SplashScreen); // settings from before it
        Assert.Equal(Loc.Automatic, read.Language);
        read = System.Text.Json.JsonSerializer.Deserialize<HostSettings>(System.Text.Json.JsonSerializer.Serialize(new HostSettings { SplashScreen = false, Language = "es" }))!;
        Assert.Equal((false, "es"), (read.SplashScreen, read.Language));
    }
}
