using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Huma.DungeonGuard;

/// <summary>
/// Where the guard keeps everything: the vault, the list of locked programs, each one's encrypted
/// original and a spare launcher, and its log. In the SYSTEM account's own folder, which no user
/// can create or change (one in ProgramData could be made first by any user, and owned by them), and
/// only SYSTEM may read it: whoever can read the vault can try passwords against it without limit.
/// </summary>
internal sealed class Store
{
    public string Root { get; }

    /// <summary>The launchers' template: the guard's own folder's, or another in tests.</summary>
    public string Template { get; }

    private readonly object _gate = new();

    public Store(string root, string template)
    {
        Root = root;
        Template = template;
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Path.Combine(Root, "cells"));
        Directory.CreateDirectory(Path.Combine(Root, "launchers"));
    }

    /// <summary>The service's store, closed to all but SYSTEM.</summary>
    public static Store ForService()
    {
        var root = Huma.Core.DungeonProtocol.StoreFolder(); // where HDE's uninstall looks for it too
        var store = new Store(root, Path.Combine(AppContext.BaseDirectory, Huma.Core.DungeonProtocol.Launcher));
        Acl.Set(root, "D:P(A;OICI;FA;;;SY)");
        return store;
    }

    public string VaultPath => Path.Combine(Root, "vault.json");
    private string CellsPath => Path.Combine(Root, "cells.json");

    /// <summary>A program's name in the store: from its full path, case aside.</summary>
    public static string IdOf(string program) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(program).ToUpperInvariant())))[..32];

    public string SealedOf(string program) => Path.Combine(Root, "cells", IdOf(program) + ".dungeon");
    public string SpareOf(string program) => Path.Combine(Root, "launchers", IdOf(program) + ".exe");

    /// <summary>The locked programs' paths.</summary>
    public List<string> Programs()
    {
        lock (_gate)
            return File.Exists(CellsPath) ? JsonSerializer.Deserialize(File.ReadAllText(CellsPath), StoreJson.Default.ListString) ?? [] : [];
    }

    public void Add(string program) => Change(list => { if (!list.Contains(program, StringComparer.OrdinalIgnoreCase)) list.Add(program); });
    public void Remove(string program) => Change(list => list.RemoveAll(p => string.Equals(p, program, StringComparison.OrdinalIgnoreCase)));

    private void Change(Action<List<string>> change)
    {
        lock (_gate)
        {
            var list = Programs();
            change(list);
            WriteWhole(CellsPath, JsonSerializer.SerializeToUtf8Bytes(list, StoreJson.Default.ListString));
        }
    }

    /// <summary>Written beside, then put in place: there's always a whole file, the old one or the new.</summary>
    public static void WriteWhole(string path, byte[] contents)
    {
        var fresh = path + ".new";
        using (var file = new FileStream(fresh, FileMode.Create))
        {
            file.Write(contents);
            file.Flush(flushToDisk: true);
        }
        File.Move(fresh, path, overwrite: true);
    }

    /// <summary>What happened, never a secret. Kept under a megabyte: the last one is kept beside.</summary>
    public void Note(string what)
    {
        lock (_gate)
        {
            try
            {
                var log = Path.Combine(Root, "log.txt");
                if (File.Exists(log) && new FileInfo(log).Length > 1 << 20) File.Move(log, log + ".old", overwrite: true);
                File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {what}\r\n");
            }
            catch (IOException) { /* a log can't stop the guard */ }
        }
    }
}

[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(Vault.Contents))]
[JsonSerializable(typeof(Dictionary<string, Throttle.Count>))]
internal sealed partial class StoreJson : JsonSerializerContext;
