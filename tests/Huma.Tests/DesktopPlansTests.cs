using Huma.Core;

namespace Huma.Tests;

/// <summary>v0.35: the plans HDE keeps for its desktops (names, rules, sets), read and saved.</summary>
public class DesktopPlansTests
{
    private static readonly Guid Home = Guid.NewGuid(), Work = Guid.NewGuid();
    private static readonly List<VirtualDesktops.Desktop> Desktops = [new(Home, "Home"), new(Work, "Work")];

    [Fact]
    public void A_saved_desktop_is_found_by_its_id_then_its_name()
    {
        Assert.Equal(1, DesktopPlans.Resolve(Desktops, Work, "Home")); // the ID wins
        Assert.Equal(1, DesktopPlans.Resolve(Desktops, Guid.NewGuid(), "work")); // gone: by name
        Assert.Equal(0, DesktopPlans.Resolve(Desktops, null, "Home"));
        Assert.Equal(-1, DesktopPlans.Resolve(Desktops, Guid.NewGuid(), "Games"));
        Assert.Equal(-1, DesktopPlans.Resolve(Desktops, null, null));
    }

    [Theory]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", null, "microsoft.windowsnotepad_8wekyb3d8bbwe!app", @"C:\x.exe", true)]
    [InlineData("App.Id", null, "Other.Id", null, false)]
    [InlineData("App.Id", @"C:\a.exe", null, @"C:\a.exe", false)] // saved by ID: the ID must match
    [InlineData(null, @"C:\Tools\a.exe", "Some.Id", @"c:\tools\A.EXE", true)]
    [InlineData(null, null, "Some.Id", @"C:\a.exe", false)]
    public void Apps_are_matched_by_id_else_program(string? savedId, string? savedProgram, string? appId, string? program, bool same) =>
        Assert.Equal(same, DesktopPlans.SameApp(savedId, savedProgram, appId, program));

    [Fact]
    public void Plans_are_saved_and_read_back()
    {
        var path = DesktopPlans.FilePath;
        var file = Path.Combine(Path.GetTempPath(), $"huma-desktops-{Guid.NewGuid():N}.json");
        try
        {
            DesktopPlans.FilePath = file;
            var plans = new DesktopPlans { HdeNames = ["Home", "Work"] };
            plans.Rules.Add(new WindowRule { AppId = "Mail", Title = "Mail", DesktopId = Work, DesktopName = "Work" });
            plans.Sets.Add(new AppSet { Name = "Coding", Keys = "Win+Alt+1", Apps = [new AppSetItem { Program = @"C:\a.exe", Frame = new ScreenRect(1, 2, 3, 4), State = SetWindowState.Maximized, Screen = @"\\.\DISPLAY2" }] });
            DesktopPlans.Reset(plans);
            DesktopPlans.Save();
            var read = DesktopPlans.Load();
            Assert.Equal(["Home", "Work"], read.HdeNames);
            Assert.Equal(Work, read.Rules.Single().DesktopId);
            var item = read.Sets.Single().Apps.Single();
            Assert.Equal(new ScreenRect(1, 2, 3, 4), item.Frame);
            Assert.Equal(SetWindowState.Maximized, item.State);
            Assert.Equal("Win+Alt+1", read.Sets.Single().Keys);
            Assert.Contains("\"Maximized\"", File.ReadAllText(file)); // readable by people
        }
        finally
        {
            DesktopPlans.FilePath = path;
            DesktopPlans.Reset();
            File.Delete(file);
        }
    }

    [Fact]
    public void A_file_that_cant_be_read_is_kept_aside_before_it_is_saved_over()
    {
        var path = DesktopPlans.FilePath;
        var folder = Directory.CreateTempSubdirectory("huma-desktops-").FullName;
        try
        {
            DesktopPlans.FilePath = Path.Combine(folder, "desktops.json");
            File.WriteAllText(DesktopPlans.FilePath, "{ \"Rules\": [ { \"State\": \"FromAFutureVersion\" ");
            DesktopPlans.Reset();
            Assert.Empty(DesktopPlans.Current.Rules);
            DesktopPlans.Current.HdeNames = ["Home"];
            DesktopPlans.Save();
            var aside = Assert.Single(Directory.GetFiles(folder, "desktops.unread *.json"));
            Assert.Contains("FromAFutureVersion", File.ReadAllText(aside));
            Assert.Equal(["Home"], DesktopPlans.Load().HdeNames);
        }
        finally
        {
            DesktopPlans.FilePath = path;
            DesktopPlans.Reset();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_file_held_by_another_program_is_never_saved_over()
    {
        var path = DesktopPlans.FilePath;
        var folder = Directory.CreateTempSubdirectory("huma-desktops-").FullName;
        try
        {
            DesktopPlans.FilePath = Path.Combine(folder, "desktops.json");
            File.WriteAllText(DesktopPlans.FilePath, "{ \"HdeNames\": [ \"Mine\" ] }");
            using (new FileStream(DesktopPlans.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                DesktopPlans.Reset();
                Assert.Empty(DesktopPlans.Current.HdeNames);
                DesktopPlans.Save();
            }
            Assert.Equal(["Mine"], DesktopPlans.Load().HdeNames);
        }
        finally
        {
            DesktopPlans.FilePath = path;
            DesktopPlans.Reset();
            Directory.Delete(folder, recursive: true);
        }
    }
}
