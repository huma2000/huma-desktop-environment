using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MagicDungeons.Services;
using MagicDungeons.Views;
using P = Huma.Core.DungeonProtocol;

namespace MagicDungeons.Tests;

/// <summary>Magic dungeons' settings page as the guard's answers have it, with a stand-in for the guard.</summary>
public class DungeonsPageTests
{
    private sealed class FakeGuard : IDungeonGuard
    {
        public bool Installed { get; set; } = true;
        public GuardStatus? Answer { get; set; } = new(true, false);
        public List<(string, string)> Locked { get; } = [];
        public List<string> Asked { get; } = [];
        public GuardStatus? Status() { Asked.Add(P.Status); return Answer; }
        public IReadOnlyList<(string Program, string State)>? List() { Asked.Add(P.List); return Locked; }
        public (string? Code, string? Why) Setup(string everyday, string master) => ("CODE", null);
        public Answer Reset(string secret, string everyday, bool byHello) => new(P.Ok);
        public byte[]? HelloSalt() => null;
        public void RemoveHello() { }
        public (Stream? Pipe, string? Why) Begin(string verb, string program) => (null, "no");
        public Task<int> AsAdministratorAsync(string job) => Task.FromResult(AdminProtocol.Done);
    }

    private static void OnSta(Action work)
    {
        // WPF knows pack:// addresses (the theme's controls) once its Application class has been used, which HDE always has by then.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
        Exception? failed = null;
        var thread = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
    }

    /// <summary>Every text and button on the page, in order.</summary>
    private static List<string> Texts(DependencyObject root)
    {
        var found = new List<string>();
        void Walk(object node)
        {
            switch (node)
            {
                case TextBlock t: found.Add(t.Text); break;
                case Button { Content: string s }: found.Add(s); break;
            }
            if (node is DependencyObject d) foreach (var child in LogicalTreeHelper.GetChildren(d)) Walk(child);
        }
        Walk(root);
        return found;
    }

    /// <summary>Laid out and drawn as it would be shown (and kept as a picture where HUMA_TEST_PICTURES says, for looking at by hand).</summary>
    private static void Draw(ScrollViewer page, string name)
    {
        var content = (FrameworkElement)page.Content; // a scroll viewer outside a window draws nothing
        page.Content = null;
        var border = new Border { Background = Brushes.White, Child = content, Width = 640 };
        // Stand-ins for the theme's brushes (HDE's theme isn't loaded here).
        border.Resources["Huma.InputBackground"] = Brushes.White;
        border.Resources["Huma.InputBorder"] = Brushes.Gray;
        border.Resources["Huma.MenuForeground"] = Brushes.Black;
        border.Resources["Huma.Error"] = Brushes.Firebrick;
        border.Measure(new Size(640, double.PositiveInfinity));
        border.Arrange(new Rect(border.DesiredSize));
        var picture = new RenderTargetBitmap(640, Math.Max(1, (int)border.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        picture.Render(border);
        border.Child = null;
        page.Content = content;
        if (Environment.GetEnvironmentVariable("HUMA_TEST_PICTURES") is { Length: > 0 } folder)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using var file = File.Create(Path.Combine(folder, $"dungeons-{name}.png"));
            png.Save(file);
        }
    }

    [Fact]
    public void Setting_up_needs_both_passwords_twice_long_enough_and_different()
    {
        Assert.Equal("DungeonsEmpty", DungeonsPage.SetupProblem("", "", "m", "m"));
        Assert.Equal("DungeonsEmpty", DungeonsPage.SetupProblem("e", "e", "", ""));
        Assert.Equal("DungeonsMismatch", DungeonsPage.SetupProblem("e", "x", "m", "m"));
        Assert.Equal("DungeonsMismatch", DungeonsPage.SetupProblem("e", "e", "m", "x"));
        Assert.Equal("DungeonsShort", DungeonsPage.SetupProblem("every day", "every day", "master", "master")); // the guard refuses fewer than 8
        Assert.Equal("DungeonsShort", DungeonsPage.SetupProblem("   short    ", "   short    ", "the master one", "the master one"));
        Assert.Equal("DungeonsSame", DungeonsPage.SetupProblem("the same one", "the same one", "the same one", "the same one"));
        Assert.Null(DungeonsPage.SetupProblem("every day", "every day", "the master one", "the master one"));
    }

    [Fact]
    public void Long_waits_are_told_in_minutes()
    {
        Assert.Equal("45 s", DungeonPrompt.WaitLength(45));
        Assert.Equal("2 min", DungeonPrompt.WaitLength(120));
        Assert.Equal("14 min 59 s", DungeonPrompt.WaitLength(899));
        Assert.Equal("15 min", DungeonPrompt.WaitLength(900));
    }

    [Fact]
    public void Only_what_is_there_is_asked_for()
    {
        var off = new FakeGuard { Installed = false };
        Assert.False(DungeonsPage.Gather(off).Installed);
        Assert.Empty(off.Asked); // no service: nothing to ask (and nothing started)

        var empty = new FakeGuard { Answer = new(false, false) };
        Assert.Null(DungeonsPage.Gather(empty).Status!.Vault ? "vault" : null);
        Assert.Equal([P.Status], empty.Asked); // no vault: no list

        var on = new FakeGuard();
        on.Locked.Add((@"C:\Tools\App.exe", "Open"));
        var facts = DungeonsPage.Gather(on);
        Assert.Equal([P.Status, P.List], on.Asked);
        Assert.Single(facts.Locked);
    }

    [Fact]
    public void Each_state_shows_what_can_be_done_in_it()
    {
        OnSta(() =>
        {
            var guard = new FakeGuard();
            var page = new DungeonsPage(guard, refresh: false);

            page.Build(new DungeonsPage.Facts(false, null, [], false));
            Draw(page, "off");
            Assert.Contains(Loc.Get("DungeonsTurnOn"), Texts(page));
            Assert.DoesNotContain(Loc.Get("DungeonsSetUp"), Texts(page));

            page.Build(new DungeonsPage.Facts(true, null, [], false));
            Assert.Contains(Loc.Get("DungeonNoGuard"), Texts(page));

            page.Build(new DungeonsPage.Facts(true, new GuardStatus(false, false), [], false));
            Draw(page, "setup");
            Assert.Contains(Loc.Get("DungeonsSetUp"), Texts(page));
            Assert.DoesNotContain(Loc.Get("DungeonsLock"), Texts(page));

            page.ShowRecovery("ABCD-EFGH");
            Draw(page, "recovery");
            Assert.Contains(Loc.Get("DungeonsKept"), Texts(page));

            page.Build(new DungeonsPage.Facts(true, new GuardStatus(true, false), [(@"C:\Tools\Paint.exe", "Locked"), (@"C:\Games\Chess.exe", "Open")], true));
            Draw(page, "on");
            var texts = Texts(page);
            Assert.Contains(Loc.Get("DungeonsLock"), texts);
            Assert.Equal(2, texts.Count(t => t == Loc.Get("DungeonsFree")));
            Assert.Contains("Chess · " + Loc.Get("DungeonsOpenNow"), texts);
            Assert.True(texts.IndexOf("Chess · " + Loc.Get("DungeonsOpenNow")) < texts.IndexOf("Paint")); // by name
            Assert.Contains(Loc.Get("DungeonsHelloUse"), texts);
            Assert.Contains(Loc.Get("DungeonsTurnOff"), texts);

            page.Build(new DungeonsPage.Facts(true, new GuardStatus(true, true), [], false));
            texts = Texts(page);
            Assert.Contains(Loc.Get("DungeonsNoneLocked"), texts);
            Assert.Contains(Loc.Get("DungeonsHelloStop"), texts);
            Assert.Contains(Loc.Get("DungeonsChangeWithHello"), texts);

            page.Build(new DungeonsPage.Facts(true, new GuardStatus(true, false), [], false));
            Assert.Contains(Loc.Get("DungeonsHelloMissing"), Texts(page));
        });
    }

    [Fact]
    public void Every_string_is_there_in_both_languages()
    {
        var english = new System.Resources.ResourceManager("MagicDungeons.Resources.Strings", typeof(MagicDungeonsModule).Assembly);
        var keys = new[] { "DungeonsPageTitle", "DungeonsIntro", "DungeonsTurnOn", "DungeonsRecoveryText", "DungeonsOffHint", "DungeonsWelcome" };
        foreach (var culture in new[] { System.Globalization.CultureInfo.InvariantCulture, new System.Globalization.CultureInfo("es") })
            Assert.All(keys, k => Assert.False(string.IsNullOrEmpty(english.GetString(k, culture)), k));
        Assert.NotEqual(english.GetString("DungeonsIntro", System.Globalization.CultureInfo.InvariantCulture), english.GetString("DungeonsIntro", new System.Globalization.CultureInfo("es")));
    }
}
