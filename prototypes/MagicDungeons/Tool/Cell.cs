using System.IO;
using System.Security.Cryptography;

namespace Dungeons;

internal enum CellState { NotLocked, Locked, Open, Updated, Missing }

/// <summary>
/// One locked program. <c>app.exe.dungeon</c>, the encrypted original, is made and checked before
/// anything of the original is touched, and stays there while the program is open: closing it only
/// puts the launcher back. At every moment there's a whole original, encrypted or not, and
/// <see cref="Recover"/> tells from the files alone what was going on, whatever the moment it stopped.
/// </summary>
internal sealed class Cell(string program)
{
    public string Program { get; } = Path.GetFullPath(program);
    public string SealedPath => Program + ".dungeon";
    private string SealedNew => Program + ".dungeon-new";
    private string SealedBefore => Program + ".dungeon-before";
    private string Opening => Program + ".opening";
    private string Launcher => Program + ".launcher";
    /// <summary>Launchers that were running when they were moved away: deleted the next time.</summary>
    private const string Ended = ".ended-";
    /// <summary>The launcher with the program's look, kept for when someone deletes it.</summary>
    private string Spare => Path.Combine(Vault.Home, "launchers", Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Program.ToUpperInvariant())))[..32] + ".exe");
    /// <summary>The program itself, moved away on closing: deleted at once, or as soon as what still runs of it ends.</summary>
    private const string Left = ".leaving-";

    public CellState State()
    {
        if (!File.Exists(SealedPath)) return CellState.NotLocked;
        if (!File.Exists(Program)) return CellState.Missing;
        if (Launchers.IsOne(Program)) return CellState.Locked;
        return HashOf(Program).AsSpan().SequenceEqual(Sealed.ReadHeader(SealedPath).Hash) ? CellState.Open : CellState.Updated;
    }

    public void Lock(Vault vault)
    {
        if (Launchers.IsOne(Program)) throw new InvalidOperationException("It's locked already");
        Seal(vault);
        MakeLauncher();
        Fault.At("launcher-made");
        Close();
    }

    /// <summary>The program encrypted next to it, and only then under its name.</summary>
    private void Seal(Vault vault)
    {
        using (var key = vault.PublicKey()) Sealed.Write(Program, SealedNew, key);
        Fault.At("encrypted");
        if (!HashOf(Program).AsSpan().SequenceEqual(Sealed.ReadHeader(SealedNew).Hash)) throw new IOException("The program changed while it was being locked");
        if (File.Exists(SealedPath)) File.Move(SealedPath, SealedBefore, overwrite: true); // an update: the last version is kept
        Fault.At("last-version-kept");
        File.Move(SealedNew, SealedPath, overwrite: true);
        Fault.At("sealed");
    }

    /// <summary>
    /// The original in its place, and a copy of the launcher beside it to be put back: the launcher
    /// itself is running (it waits for the program), and Windows lets that be moved away, not put back.
    /// </summary>
    public void Open(RSA key)
    {
        Sealed.Read(SealedPath, Opening, key);
        Fault.At("decrypted");
        File.Copy(Program, Launcher + "-new", overwrite: true);
        File.Move(Launcher + "-new", Launcher, overwrite: true);
        Fault.At("launcher-kept");
        Native.Swap(Program, Opening, Program + Ended + Guid.NewGuid().ToString("N"));
        Fault.At("opened");
    }

    /// <summary>The launcher back in the program's place. Nothing is encrypted again: it already is.</summary>
    public void Close()
    {
        if (!File.Exists(Launcher)) MakeLauncher();
        Native.Swap(Program, Launcher, Program + Left + Guid.NewGuid().ToString("N"));
        Fault.At("launcher-back");
        for (var tries = 0; !Sweep() && tries < 40; tries++) Thread.Sleep(50); // just closed: let go of in a moment
    }

    /// <summary>After a crash, a power cut or an update: locked again, without any password.</summary>
    public CellState Recover(Vault vault)
    {
        var was = State();
        if (was == CellState.NotLocked && File.Exists(SealedBefore))
        {
            // Between the two names of an update being locked: the program itself is still the new one.
            File.Move(SealedBefore, SealedPath);
            was = State();
        }
        File.Delete(SealedNew);
        File.Delete(Opening);
        File.Delete(Launcher + "-new");
        Sweep();
        if (was is CellState.Locked or CellState.NotLocked) File.Delete(Launcher);
        if (was is CellState.Missing)
        {
            if (!File.Exists(Launcher) && File.Exists(Spare)) File.Copy(Spare, Launcher);
            if (!File.Exists(Launcher)) Launchers.Make(null, Launcher);
            File.Move(Launcher, Program);
        }
        if (was is CellState.Updated)
        {
            Seal(vault);
            File.Delete(Launcher); // the icon may be another
        }
        if (was is CellState.Open or CellState.Updated) Close();
        return was;
    }

    private void MakeLauncher()
    {
        Launchers.Make(Program, Launcher);
        Directory.CreateDirectory(Path.GetDirectoryName(Spare)!);
        File.Copy(Launcher, Spare, overwrite: true);
    }

    /// <summary>Deletes what was moved away; false if any of the program itself is still in use.</summary>
    public bool Sweep()
    {
        var all = true;
        foreach (var (kind, matters) in new[] { (Ended, false), (Left, true) })
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(Program)!, Path.GetFileName(Program) + kind + "*"))
            {
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all &= !matters; }
            }
        return all;
    }

    /// <summary>The program as it was, for good.</summary>
    public void Free(RSA key)
    {
        if (State() != CellState.Open) Open(key);
        foreach (var left in new[] { SealedPath, SealedBefore, Launcher }) File.Delete(left);
        Sweep();
    }

    public static byte[] HashOf(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return SHA256.HashData(file);
    }
}
