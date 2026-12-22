using System.Security.Cryptography;

namespace Huma.DungeonGuard;

internal enum CellState { NotLocked, Locked, Open, Updated, Missing }

/// <summary>
/// One locked program. Its encrypted original is in the store, made and checked before anything of
/// the program is touched, and stays there while the program is open: closing it only puts the
/// launcher back. At every moment there's a whole original, encrypted or not, and <see cref="Recover"/>
/// tells from the files alone what was going on, whatever the moment it stopped.
/// </summary>
/// <remarks>
/// The program's folder may be one its users can change (a program installed for one account), and
/// the guard is SYSTEM: everything there is done through <see cref="ProgramFolder"/>, which follows no
/// link. What's built from the program (its launcher) is built in the store, from a copy, and only
/// then copied beside it.
/// </remarks>
internal sealed class Cell(Store store, string program)
{
    public string Program { get; } = Path.GetFullPath(program);
    public string SealedPath => store.SealedOf(Program);
    private string SealedNew => SealedPath + "-new";
    private string SealedBefore => SealedPath + "-before";
    private string Spare => store.SpareOf(Program);
    private string Folder => Path.GetDirectoryName(Program)!;
    private string Name => Path.GetFileName(Program);
    // Names beside the program, as the swaps need the same disk.
    private string Opening => Name + ".opening";
    /// <summary>A copy of the launcher, to be put back: a running one can be moved away, not put back.</summary>
    private string Launcher => Name + ".launcher";
    /// <summary>Launchers moved away while running: deleted the next time.</summary>
    private const string Ended = ".ended-";
    /// <summary>The program itself, moved away on closing: deleted at once, or as soon as what still runs of it ends.</summary>
    private const string Left = ".leaving-";

    private ProgramFolder OpenFolder() => ProgramFolder.Open(Folder);

    /// <summary>
    /// What it is now. Missing also when what has its name is a link (put there by someone: it's
    /// replaced). Throws <see cref="RedirectedException"/> if the folder is reached through a link.
    /// </summary>
    public CellState State()
    {
        if (!File.Exists(SealedPath)) return CellState.NotLocked;
        ProgramFolder folder;
        try { folder = OpenFolder(); }
        catch (DirectoryNotFoundException) { return CellState.Missing; }
        using (folder) return StateIn(folder);
    }

    private CellState StateIn(ProgramFolder folder)
    {
        if (!File.Exists(SealedPath)) return CellState.NotLocked;
        if (!folder.Exists(Name) || folder.IsLinked(Name)) return CellState.Missing;
        using var file = folder.OpenRead(Name);
        if (Launchers.IsOne(file)) return CellState.Locked;
        file.Position = 0;
        return SHA256.HashData(file).AsSpan().SequenceEqual(Sealed.ReadHeader(SealedPath).Hash) ? CellState.Open : CellState.Updated;
    }

    public void Lock(Vault vault)
    {
        using var folder = OpenFolder(); // first: refused if it's reached through a link, before anything is noted
        using (var file = folder.OpenRead(Name))
            if (Launchers.IsOne(file)) throw new InvalidOperationException("It's locked already");
        store.Add(Program); // first: so whatever happens next is found by Recover
        Seal(folder, vault);
        MakeLauncher(folder);
        Fault.At("launcher-made");
        Close(folder);
    }

    /// <summary>The program encrypted, and only then under its name.</summary>
    private void Seal(ProgramFolder folder, Vault vault)
    {
        using (var key = vault.PublicKey())
        using (var source = folder.OpenRead(Name))
            Sealed.Write(source, SealedNew, key);
        Fault.At("encrypted");
        if (!HashIn(folder).AsSpan().SequenceEqual(Sealed.ReadHeader(SealedNew).Hash)) throw new IOException("The program changed while it was being locked");
        if (File.Exists(SealedPath)) File.Move(SealedPath, SealedBefore, overwrite: true); // an update: the last version is kept
        Fault.At("last-version-kept");
        File.Move(SealedNew, SealedPath, overwrite: true);
        Fault.At("sealed");
    }

    /// <summary>
    /// The original in its place, readable only by <paramref name="users"/> (SIDs), and a copy of the
    /// launcher beside it to be put back. The decrypted file is closed to others from its first byte.
    /// </summary>
    public void Open(RSA key, IEnumerable<string> users)
    {
        using var folder = OpenFolder();
        folder.Delete(Opening); // whatever was left there goes, as a name
        using (var target = folder.Create(Opening, Acl.OpenProgram(users)))
            Sealed.Read(SealedPath, target, key);
        Fault.At("decrypted");
        folder.Delete(Launcher + "-new");
        using (var from = folder.OpenRead(Name))
        using (var to = folder.Create(Launcher + "-new", Acl.GuardOnly))
            from.CopyTo(to);
        folder.Move(Launcher + "-new", Launcher, replace: true);
        Fault.At("launcher-kept");
        folder.Swap(Name, Opening, Name + Ended + Guid.NewGuid().ToString("N")); // each keeps its own permissions
        Fault.At("opened");
    }

    /// <summary>Who may read and run it while it's open.</summary>
    public void Allow(IEnumerable<string> users)
    {
        using var folder = OpenFolder();
        folder.SetDacl(Name, Acl.OpenProgram(users));
    }

    /// <summary>The launcher back in the program's place. Nothing is encrypted again: it already is.</summary>
    public void Close()
    {
        using var folder = OpenFolder();
        Close(folder);
    }

    private void Close(ProgramFolder folder)
    {
        if (!folder.Exists(Launcher)) MakeLauncher(folder);
        folder.Swap(Name, Launcher, Name + Left + Guid.NewGuid().ToString("N"));
        Fault.At("launcher-back");
        folder.Inherit(Name);
        for (var tries = 0; !Sweep(folder) && tries < 10; tries++) Thread.Sleep(50); // just closed: let go of in a moment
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
        ProgramFolder folder;
        try { folder = OpenFolder(); }
        catch (DirectoryNotFoundException) when (was == CellState.NotLocked)
        {
            store.Remove(Program); // stopped before anything was locked, and its folder has gone since
            return was;
        }
        using (folder)
        {
            folder.Delete(Opening);
            folder.Delete(Launcher + "-new");
            Sweep(folder);
            if (was is CellState.Locked or CellState.NotLocked) folder.Delete(Launcher);
            if (was is CellState.Locked) folder.Inherit(Name); // stopped while opening: the launcher had been closed to others
            if (was is CellState.NotLocked) store.Remove(Program); // stopped before anything was locked
            if (was is CellState.Missing)
            {
                if (folder.IsLinked(Name)) folder.Delete(Name); // a link put in its name goes, as a name
                if (!folder.Exists(Launcher))
                {
                    if (!File.Exists(Spare)) Launchers.Make(store.Template, null, Spare);
                    CopySpare(folder);
                }
                folder.Move(Launcher, Name);
                folder.Inherit(Name);
            }
            if (was is CellState.Updated)
            {
                Seal(folder, vault);
                folder.Delete(Launcher); // the icon may be another
            }
            if (was is CellState.Open or CellState.Updated) Close(folder);
        }
        return was;
    }

    /// <summary>A launcher looking like the program: made in the store from a copy of it, kept there as the spare, and copied beside it.</summary>
    private void MakeLauncher(ProgramFolder folder)
    {
        var like = Path.ChangeExtension(Spare, null) + "-like.exe";
        try
        {
            using (var from = folder.OpenRead(Name))
            using (var to = new FileStream(like, FileMode.Create, FileAccess.Write, FileShare.None))
                from.CopyTo(to);
            Launchers.Make(store.Template, like, Spare);
        }
        finally { File.Delete(like); }
        CopySpare(folder);
    }

    /// <summary>The spare launcher beside the program, closed to all but the guard and administrators.</summary>
    private void CopySpare(ProgramFolder folder)
    {
        folder.Delete(Launcher + "-new");
        using (var from = new FileStream(Spare, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var to = folder.Create(Launcher + "-new", Acl.GuardOnly))
            from.CopyTo(to);
        folder.Move(Launcher + "-new", Launcher, replace: true);
    }

    /// <summary>Deletes what was moved away; false if any of the program itself is still in use.</summary>
    public bool Sweep()
    {
        ProgramFolder folder;
        try { folder = OpenFolder(); }
        catch (DirectoryNotFoundException) { return true; }
        using (folder) return Sweep(folder);
    }

    private bool Sweep(ProgramFolder folder)
    {
        var all = true;
        foreach (var (kind, matters) in new[] { (Ended, false), (Left, true) })
            foreach (var name in folder.Names(Name + kind))
            {
                try { folder.Delete(name); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all &= !matters; }
            }
        return all;
    }

    /// <summary>The program as it was, for good.</summary>
    public void Free(RSA key, IEnumerable<string> users)
    {
        if (State() != CellState.Open) Open(key, users);
        using var folder = OpenFolder();
        foreach (var left in new[] { SealedPath, SealedBefore, Spare }) File.Delete(left);
        folder.Delete(Launcher);
        folder.Inherit(Name);
        Sweep(folder);
        store.Remove(Program);
    }

    private byte[] HashIn(ProgramFolder folder)
    {
        using var file = folder.OpenRead(Name);
        return SHA256.HashData(file);
    }
}
