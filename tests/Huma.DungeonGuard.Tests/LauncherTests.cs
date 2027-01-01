namespace Huma.DungeonGuard.Tests;

/// <summary>Launchers made from programs whose resources or header are broken, or made to break readers.</summary>
public class LauncherTests
{
    [Fact]
    public void An_icon_group_that_lies_about_its_count_is_read_only_as_far_as_it_goes()
    {
        Assert.Empty(Launchers.IconsOf([]));
        Assert.Empty(Launchers.IconsOf([0, 0, 1, 0, 0xFF, 0xFF])); // 65535 icons, none there
        var two = new byte[6 + 14 + 10]; // one whole entry, then part of another
        two[4] = 0xFF;
        two[6 + 12] = 7;
        Assert.Equal([(ushort)7], Launchers.IconsOf(two));
    }

    [Fact]
    public void A_program_that_cant_be_read_gets_a_plain_launcher()
    {
        var folder = Directory.CreateTempSubdirectory("huma-launchers-").FullName;
        try
        {
            var template = Path.Combine(folder, "template.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), template);
            var broken = Path.Combine(folder, "broken.exe");
            File.WriteAllBytes(broken, [(byte)'M', (byte)'Z', 0, 0]); // its header stops before it says where the rest is
            var to = Path.Combine(folder, "launcher.exe");

            Launchers.Make(template, broken, to);

            Assert.True(Launchers.IsOne(to));
            Assert.False(File.Exists(to + "-new"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
