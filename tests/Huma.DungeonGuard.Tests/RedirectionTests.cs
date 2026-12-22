using System.Diagnostics;
using System.Runtime.InteropServices;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard.Tests;

/// <summary>
/// A locked program's folder may be one its users can change, and the guard is SYSTEM: whatever they
/// put there (a junction in the folder's place, links and hard links under the names the guard uses)
/// never makes it read, write, delete or give permissions to anything else.
/// </summary>
[Collection("Guard")]
public class RedirectionTests
{
    /// <summary>A file someone wants the guard to change for them: it must stay as it is.</summary>
    private sealed class Victim
    {
        public string Folder { get; }
        public string File { get; }
        private readonly byte[] _bytes = "nothing may change this"u8.ToArray();
        private readonly string _dacl;

        public Victim(Kit kit, string name)
        {
            Folder = Directory.CreateDirectory(kit.In("victim")).FullName;
            File = Path.Combine(Folder, name);
            System.IO.File.WriteAllBytes(File, _bytes);
            _dacl = Kit.Dacl(File);
        }

        public void Untouched()
        {
            Assert.True(System.IO.File.Exists(File), "the victim was deleted");
            Assert.Equal(_bytes, System.IO.File.ReadAllBytes(File));
            Assert.Equal(_dacl, Kit.Dacl(File));
        }
    }

    private static void Junction(string link, string target)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.StandardOutput.ReadToEnd();
        made.WaitForExit();
        Assert.True(Directory.Exists(link), "the junction wasn't made");
    }

    private static void HardLink(string link, string target)
    {
        if (!CreateHardLinkW(link, target, 0)) throw new System.ComponentModel.Win32Exception();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateHardLinkW(string link, string target, nint security);

    [Fact]
    public void The_folder_replaced_by_a_junction_nothing_is_done_there()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        var victim = new Victim(kit, "app.exe.opening");
        File.Copy(Kit.Whoami, Path.Combine(victim.Folder, "app.exe")); // so it looks updated, as well as each name the guard uses
        File.WriteAllBytes(Path.Combine(victim.Folder, "app.exe.leaving-1"), [1]);

        // The user owns the folder: they move it away and put a junction in its place.
        var apps = Path.GetDirectoryName(app)!;
        Directory.Move(apps, apps + "-moved");
        Junction(apps, victim.Folder);

        Assert.Throws<RedirectedException>(() => cell.State());
        Assert.Throws<RedirectedException>(() => cell.Recover(kit.Vault));
        using (var key = kit.Key) Assert.Throws<RedirectedException>(() => cell.Open(key, [Kit.Me]));
        Assert.Throws<RedirectedException>(() => cell.Close());
        victim.Untouched();
        Assert.True(File.Exists(Path.Combine(victim.Folder, "app.exe.leaving-1")));
        Assert.True(Kit.Same(Path.Combine(victim.Folder, "app.exe"), Kit.Whoami));

        // Told to clients as missing, and the guard's own checks leave it alone.
        var keys = new Keys(kit.Store);
        var server = new Server(kit.Store, new Guard(kit.Store, () => kit.Vault, keys), keys, "unused");
        var list = new ListClient();
        server.Handle(list);
        Assert.Equal([app, nameof(CellState.Missing)], list.Fields);

        // Put back, it's set right as usual.
        Directory.Delete(apps);
        Directory.Move(apps + "-moved", apps);
        Assert.Equal(CellState.Locked, cell.State());
    }

    [Fact]
    public void Nothing_is_locked_through_a_junction()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var through = kit.In("through");
        Junction(through, Path.GetDirectoryName(app)!);
        var linked = Path.Combine(through, "app.exe");
        Assert.True(File.Exists(linked));
        Assert.Throws<RedirectedException>(() => new Cell(kit.Store, linked).Lock(kit.Vault));
        Assert.Empty(kit.Store.Programs());
        Assert.True(Kit.Same(app, Kit.Ping));
    }

    [Fact]
    public void A_junction_under_a_name_the_guard_uses_is_only_deleted_as_itself()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        var victim = new Victim(kit, "inside.txt");
        foreach (var name in new[] { "app.exe.opening", "app.exe.launcher-new", "app.exe.leaving-x", "app.exe.ended-x" })
            Junction(Path.Combine(Path.GetDirectoryName(app)!, name), victim.Folder);

        using (var key = kit.Key) cell.Open(key, [Kit.Me]);
        Assert.Equal(CellState.Open, cell.State());
        Assert.True(Kit.Same(app, Kit.Ping));
        cell.Close();
        Assert.Equal(CellState.Locked, cell.State());
        Assert.Equal("app.exe", Kit.Names(app)); // the junctions went, as names
        victim.Untouched();
        Assert.Equal(["inside.txt"], Directory.GetFiles(victim.Folder).Select(Path.GetFileName));
    }

    [Fact]
    public void A_hard_link_in_the_programs_place_is_replaced_and_what_it_shares_is_untouched()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        var victim = new Victim(kit, "secret.bin");
        File.Delete(app);
        HardLink(app, victim.File); // another file's name: neither encrypted as an update nor given permissions

        Assert.Equal(CellState.Missing, cell.State());
        Assert.Equal(CellState.Missing, cell.Recover(kit.Vault));
        Assert.Equal(CellState.Locked, cell.State());
        Assert.True(kit.Whole(app, Kit.Ping));
        victim.Untouched();
    }

    [Fact]
    public void A_hard_link_under_the_launchers_name_is_replaced_not_written_through()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        var victim = new Victim(kit, "secret.bin");
        foreach (var name in new[] { "app.exe.launcher", "app.exe.opening" }) HardLink(Path.Combine(Path.GetDirectoryName(app)!, name), victim.File);

        using (var key = kit.Key) cell.Open(key, [Kit.Me]);
        cell.Close();
        Assert.Equal(CellState.Locked, cell.State());
        victim.Untouched();
    }

    [Fact]
    public void The_folders_real_path_must_be_the_one_expected()
    {
        Assert.True(ProgramFolder.SamePath(@"\\?\C:\Users\me\apps", @"C:\Users\Me\apps\"));
        Assert.True(ProgramFolder.SamePath(@"\\?\C:\", @"C:\"));
        Assert.False(ProgramFolder.SamePath(@"\\?\C:\Windows\System32", @"C:\Users\me\apps"));
        Assert.False(ProgramFolder.SamePath(@"\\?\UNC\server\share\apps", @"C:\apps"));
        Assert.False(ProgramFolder.SamePath(@"C:\apps", @"C:\apps"));
    }

    [Fact]
    public void Only_names_in_the_folder_itself_are_taken()
    {
        using var kit = new Kit();
        using var folder = ProgramFolder.Open(kit.In("apps"));
        foreach (var name in new[] { "..", @"..\x.exe", "a/b", "app.exe:hidden", "" })
            Assert.Throws<ArgumentException>(() => folder.Exists(name));
    }

    /// <summary>Asks for the list once.</summary>
    private sealed class ListClient : Server.IClient
    {
        private bool _asked;
        public string[] Fields { get; private set; } = [];
        public int Pid => 1;
        public string? User => Kit.Me;
        public bool IsAdministrator => false;
        public int Session => 1;
        public (string Verb, string[] Fields)? Read()
        {
            if (_asked) return null;
            _asked = true;
            return (P.List, []);
        }
        public void Write(string verb, params string[] fields) => Fields = fields;
        public bool CouldChange(string path) => false;
    }
}
