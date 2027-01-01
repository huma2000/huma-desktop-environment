using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Huma.DungeonGuard.Tests;

/// <summary>
/// A store and throwaway programs in a folder of their own: two versions of a small program compiled
/// here (with .NET Framework's compiler, which every Windows has), one of them also the launchers'
/// template. <c>wait &lt;ms&gt;</c> keeps it running; it prints its version and ends with 7 otherwise.
/// Whoever runs the tests stands in for SYSTEM.
/// </summary>
internal sealed class Kit : IDisposable
{
    public const string Pass = "correct horse", MasterPass = "the master one";
    public static readonly string Me = WindowsIdentity.GetCurrent().User!.Value;
    /// <summary>The program, and a new version of it.</summary>
    public static readonly string Ping = Compiled("v1"), Whoami = Compiled("v2");

    private static string Compiled(string version)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "huma-dungeons-programs")).FullName;
        // Kept between runs, named by what it's made from: a changed program is compiled again.
        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Source)))[..12];
        var exe = Path.Combine(folder, $"{version}-{hash}.exe");
        if (File.Exists(exe)) return exe;
        var source = Path.Combine(folder, $"target-{hash}.cs");
        File.WriteAllText(source, Source);
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var compile = Process.Start(new ProcessStartInfo(csc, $"/nologo {(version == "v2" ? "/define:V2 " : "")}/out:\"{exe}.new\" \"{source}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        var said = compile.StandardOutput.ReadToEnd();
        compile.WaitForExit();
        if (compile.ExitCode != 0) throw new InvalidOperationException($"Compiling the test program failed ({compile.ExitCode}): {said}");
        File.Move(exe + ".new", exe, overwrite: true);
        return exe;
    }

    private const string Source = """
            using System; using System.Threading;
            [assembly: System.Reflection.AssemblyTitle("Dungeon test program")]
            static class Target
            {
                static int Main(string[] a)
                {
                    if (a.Length == 2 && a[0] == "wait") { Thread.Sleep(int.Parse(a[1])); return 0; }
            #if V2
                    Console.WriteLine("version two");
            #else
                    Console.WriteLine("version one");
            #endif
                    return 7;
                }
            }
            """;

    public string Folder { get; } = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "huma-dungeons-" + Guid.NewGuid().ToString("N")[..8])).FullName;
    public Store Store { get; }
    public string Recovery { get; }

    public Kit()
    {
        Acl.Guard = Me;
        Fault.Hook = null;
        File.Copy(Ping, In("template.exe"));
        Store = new Store(In("store"), In("template.exe"));
        Recovery = Vault.Create(Store, Pass, MasterPass).Recovery;
        Directory.CreateDirectory(In("apps"));
    }

    public string In(string name) => Path.Combine(Folder, name);
    public Vault Vault => Vault.Load(Store);
    public RSA Key => Vault.Open(Pass, Huma.Core.DungeonProtocol.Password)!;

    /// <summary>A fresh copy of <paramref name="of"/> in the apps folder.</summary>
    public string Program(string name = "app.exe", string? of = null)
    {
        var path = Path.Combine(In("apps"), name);
        File.Copy(of ?? Ping, path, overwrite: true);
        return Server.Normal(path)!;
    }

    public static bool Same(string a, string b) => File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    /// <summary>The files beside a program (launchers just moved away left out).</summary>
    public static string Names(string program) => string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(program)!)
        .Where(f => !f.Contains(".ended-")).Select(Path.GetFileName).Order());

    /// <summary>Its permissions, as SDDL.</summary>
    public static string Dacl(string path) => new FileInfo(path).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    /// <summary>After whatever happened, recovered: the original comes back byte for byte.</summary>
    public bool Whole(string program, string original)
    {
        var cell = new Cell(Store, program);
        cell.Recover(Vault);
        if (cell.State() == CellState.NotLocked) return Same(program, original) && Names(program) == Path.GetFileName(program);
        if (cell.State() != CellState.Locked) return false;
        var back = In("whole.bin");
        using (var key = Key) Sealed.Read(cell.SealedPath, back, key);
        return Same(back, original);
    }

    public static Process Begin(string exe, string arguments) => Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;

    public static void Wait(Func<bool> until, int ms = 5000)
    {
        for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < ms && !until(); Thread.Sleep(20)) { }
    }

    public void Dispose()
    {
        Fault.Hook = null;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { if (process.MainModule?.FileName.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) == true) process.Kill(); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
        Thread.Sleep(100);
        foreach (var file in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories))
        {
            try { Acl.Inherit(file); } catch (System.ComponentModel.Win32Exception) { }
        }
        try { Directory.Delete(Folder, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
