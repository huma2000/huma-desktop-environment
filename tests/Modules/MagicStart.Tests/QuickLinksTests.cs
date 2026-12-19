using System.Xml.Linq;
using MagicStart.Services;

namespace MagicStart.Tests;

/// <summary>v0.33: HDE's Win+X menu: Windows' entries, each with a letter of its own.</summary>
public class QuickLinksTests
{
    [Fact]
    public void Has_Windows_entries_in_its_order()
    {
        var groups = QuickLinks.Groups(canHibernate: false);
        Assert.Equal(3, groups.Count);
        Assert.Equal("devmgmt.msc", groups[0].Single(l => l.Key == "StartQlDevices").Target);
        Assert.Equal(QuickLinkKind.TerminalAdmin, groups[0][^1].Kind);
        Assert.Equal(QuickLinkKind.Desktop, groups[2][^1].Kind);
        var power = groups[2][0].Sub!;
        Assert.DoesNotContain(power, l => l.Kind == QuickLinkKind.Hibernate);
        Assert.Contains(QuickLinks.Groups(canHibernate: true)[2][0].Sub!, l => l.Kind == QuickLinkKind.Hibernate);
    }

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.es.resx")]
    public void Every_entry_has_a_letter_of_its_own(string file)
    {
        var strings = XDocument.Load(Path.Combine(Root(), @"src\Modules\MagicStart\Resources", file)).Root!
            .Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
        void Check(IEnumerable<QuickLink> level)
        {
            var letters = level.Select(l =>
            {
                Assert.True(strings.TryGetValue(l.Key, out var text), $"{l.Key} missing in {file}");
                var at = text!.IndexOf('_');
                Assert.True(at >= 0 && at + 1 < text.Length, $"{l.Key} has no letter in {file}");
                return char.ToLowerInvariant(text[at + 1]);
            }).ToList();
            Assert.Equal(letters.Count, letters.Distinct().Count());
        }
        var groups = QuickLinks.Groups(canHibernate: true);
        Check(groups.SelectMany(g => g));
        Check(groups[2][0].Sub!);
    }

    [Fact]
    public void The_terminal_is_one_that_exists() => Assert.True(File.Exists(QuickLinks.Terminal()));

    private static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Huma.sln"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }
}
