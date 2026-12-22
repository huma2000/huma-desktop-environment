using System.Security.Cryptography;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard.Tests;

/// <summary>The vault, the encrypted files, and a locked program's files through locking, opening, closing, crashes and updates.</summary>
[Collection("Guard")]
public class CellTests
{
    [Fact]
    public void The_vault_opens_with_its_secrets_only()
    {
        using var kit = new Kit();
        Assert.NotNull(kit.Vault.Open(Kit.Pass, P.Password));
        Assert.NotNull(kit.Vault.Open(Kit.MasterPass, P.Master));
        Assert.Null(kit.Vault.Open("correct horsf", P.Password));
        Assert.Null(kit.Vault.Open(Kit.MasterPass, P.Password)); // each opens only its own kinds
        Assert.False(kit.Vault.Reset(Kit.Pass, "other"));
        Assert.True(kit.Vault.Reset(Kit.MasterPass, "other"));
        Assert.NotNull(kit.Vault.Open("other", P.Password));
        Assert.Null(kit.Vault.Open(Kit.Pass, P.Password));
        Assert.True(kit.Vault.Reset(kit.Recovery.ToLowerInvariant().Replace("-", " "), Kit.Pass));
        var kept = File.ReadAllText(kit.Store.VaultPath);
        Assert.DoesNotContain(Kit.Pass, kept);
        Assert.DoesNotContain(Kit.MasterPass, kept);
        Assert.DoesNotContain(kit.Recovery, kept);
        Assert.Throws<InvalidOperationException>(() => Vault.Create(kit.Store, "a", "b"));
    }

    [Fact]
    public void Windows_Hello_opens_it_once_the_master_password_allowed_it()
    {
        using var kit = new Kit();
        var salt = RandomNumberGenerator.GetBytes(32);
        var signature = RandomNumberGenerator.GetBytes(256); // what the account's Hello key signs of the salt
        Assert.Null(kit.Vault.HelloSalt(Kit.Me));
        Assert.False(kit.Vault.AddHello(Kit.Pass, Kit.Me, salt, signature)); // the everyday password doesn't allow it
        Assert.True(kit.Vault.AddHello(Kit.MasterPass, Kit.Me, salt, signature));
        Assert.Equal(salt, kit.Vault.HelloSalt(Kit.Me));
        Assert.NotNull(kit.Vault.OpenHello(Kit.Me, signature));
        Assert.Null(kit.Vault.OpenHello(Kit.Me, RandomNumberGenerator.GetBytes(256)));
        Assert.Null(kit.Vault.OpenHello("S-1-5-21-1-2-3-1001", signature)); // only for its own account
        Assert.DoesNotContain(Convert.ToBase64String(signature), File.ReadAllText(kit.Store.VaultPath));

        Assert.True(kit.Vault.ResetByHello(Kit.Me, signature, "by hello"));
        Assert.NotNull(kit.Vault.Open("by hello", P.Password));
        Assert.False(kit.Vault.ResetByHello(Kit.Me, RandomNumberGenerator.GetBytes(256), "no"));

        Assert.True(kit.Vault.RemoveHello(Kit.Me));
        Assert.Null(kit.Vault.OpenHello(Kit.Me, signature));
        Assert.False(kit.Vault.AddHello(Kit.MasterPass, Kit.Me, salt[..8], signature)); // too little to sign
    }

    [Fact]
    public void Encrypted_files_come_back_whole_and_refuse_changes()
    {
        using var kit = new Kit();
        string plain = kit.In("plain.bin"), cipher = kit.In("cipher.bin"), back = kit.In("back.bin");
        using RSA lockKey = kit.Vault.PublicKey(), openKey = kit.Key;
        foreach (var size in new[] { 0, 1, (1 << 20) - 1, 1 << 20, (1 << 20) + 1, 3_000_000 })
        {
            File.WriteAllBytes(plain, RandomNumberGenerator.GetBytes(size));
            Sealed.Write(plain, cipher, lockKey);
            Sealed.Read(cipher, back, openKey);
            Assert.True(Kit.Same(plain, back), $"{size} bytes");
        }
        var good = File.ReadAllBytes(cipher);
        foreach (var changed in new[] { good.Length / 2, 20, good.Length - 1 })
        {
            var bad = (byte[])good.Clone();
            bad[changed] ^= 1;
            File.WriteAllBytes(cipher, bad);
            Assert.ThrowsAny<CryptographicException>(() => Sealed.Read(cipher, (string?)null, openKey));
        }
        File.WriteAllBytes(cipher, good[..^((1 << 20) + 16)]);
        Assert.ThrowsAny<CryptographicException>(() => Sealed.Read(cipher, (string?)null, openKey));
    }

    [Fact]
    public void Locked_only_the_launcher_is_left_and_the_original_is_in_the_store()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        Assert.Equal(CellState.Locked, cell.State());
        Assert.Equal("app.exe", Kit.Names(app)); // nothing beside it to delete or copy
        Assert.True(Launchers.IsOne(app));
        Assert.True(File.Exists(cell.SealedPath));
        Assert.StartsWith(kit.Store.Root, cell.SealedPath);
        Assert.Equal([app], kit.Store.Programs());
        Assert.Equal(System.Diagnostics.FileVersionInfo.GetVersionInfo(Kit.Ping).OriginalFilename, System.Diagnostics.FileVersionInfo.GetVersionInfo(app).OriginalFilename);
        var bytes = File.ReadAllBytes(cell.SealedPath);
        Assert.True(bytes.AsSpan().IndexOf("This program cannot be run"u8) < 0);
        Assert.DoesNotContain("P;", Kit.Dacl(app).Split('(')[0]); // the launcher's permissions are the folder's
        var fresh = kit.In("apps\\fresh.txt");
        File.WriteAllBytes(fresh, []);
        Assert.Equal(Kit.Dacl(fresh)[Kit.Dacl(fresh).IndexOf('(')..], Kit.Dacl(app)[Kit.Dacl(app).IndexOf('(')..]); // exactly what a file put there gets
    }

    [Fact]
    public void Open_it_is_the_original_only_its_users_can_read_and_closed_the_launcher_is_back()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        using (var key = kit.Key) cell.Open(key, [Kit.Me]);
        Assert.Equal(CellState.Open, cell.State());
        Assert.True(Kit.Same(app, Kit.Ping));
        var open = Kit.Dacl(app);
        Assert.StartsWith("D:P", open); // nothing from the folder
        Assert.DoesNotContain(";BU)", open);
        Assert.DoesNotContain(";AU)", open);
        Assert.DoesNotContain(";WD)", open);
        // Here the guard is the user too. Compared as SIDs: Windows writes some accounts short (the built-in
        // administrator, as on GitHub's runners, is LA).
        Assert.Equal(new[] { "S-1-5-32-544", Kit.Me }.Order(),
            open.Split('(').Skip(1).Select(ace => new System.Security.Principal.SecurityIdentifier(ace.TrimEnd(')').Split(';')[^1]).Value).Order());
        Assert.EndsWith($"(A;;0x1200a9;;;{Kit.Me})(A;;0x1200a9;;;S-1-5-21-1)", Acl.OpenProgram([Kit.Me, "S-1-5-21-1"]));
        Assert.Equal("app.exe, app.exe.launcher", Kit.Names(app));

        cell.Close();
        Assert.Equal(CellState.Locked, cell.State());
        Assert.Equal("app.exe", Kit.Names(app));
        Assert.DoesNotContain("P", Kit.Dacl(app).Split('(')[0]);

        using (var key = kit.Key) cell.Free(key, [Kit.Me]);
        Assert.True(Kit.Same(app, Kit.Ping));
        Assert.Equal("app.exe", Kit.Names(app));
        Assert.Empty(kit.Store.Programs());
        Assert.Equal(CellState.NotLocked, cell.State());
    }

    [Fact]
    public void Closing_while_it_still_runs_works_and_what_ran_goes_once_it_ends()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        using (var key = kit.Key) cell.Open(key, [Kit.Me]);
        using var running = Kit.Begin(app, "wait 1500");
        cell.Close();
        Assert.Equal(CellState.Locked, cell.State());
        Assert.False(cell.Sweep()); // still in use
        running.WaitForExit();
        Kit.Wait(cell.Sweep);
        Assert.Equal("app.exe", Kit.Names(app));
    }

    [Theory]
    [InlineData("half-encrypted")]
    [InlineData("encrypted")]
    [InlineData("sealed")]
    [InlineData("launcher-made")]
    [InlineData("launcher-back")]
    public void A_crash_while_locking_loses_nothing(string step)
    {
        using var kit = new Kit();
        var app = kit.Program();
        Fault.Hook = at => { if (at == step) throw new CrashException(); };
        Assert.Throws<CrashException>(() => new Cell(kit.Store, app).Lock(kit.Vault));
        Fault.Hook = null;
        Assert.True(kit.Whole(app, Kit.Ping));
    }

    [Theory]
    [InlineData("half-decrypted")]
    [InlineData("decrypted")]
    [InlineData("launcher-kept")]
    [InlineData("opened")]
    public void A_crash_while_opening_loses_nothing_and_it_is_locked_again(string step)
    {
        using var kit = new Kit();
        var app = kit.Program();
        new Cell(kit.Store, app).Lock(kit.Vault);
        Fault.Hook = at => { if (at == step) throw new CrashException(); };
        using (var key = kit.Key) Assert.Throws<CrashException>(() => new Cell(kit.Store, app).Open(key, [Kit.Me]));
        Fault.Hook = null;
        var cell = new Cell(kit.Store, app);
        cell.Recover(kit.Vault);
        Assert.Equal(CellState.Locked, cell.State());
        Assert.Equal("app.exe", Kit.Names(app));
        Assert.DoesNotContain("P", Kit.Dacl(app).Split('(')[0]); // its users' permissions aren't left on the launcher
        Assert.True(kit.Whole(app, Kit.Ping));
    }

    [Theory]
    [InlineData("half-encrypted")]
    [InlineData("last-version-kept")]
    [InlineData("sealed")]
    [InlineData("launcher-back")]
    public void A_crash_while_locking_an_update_leaves_the_new_version_locked(string step)
    {
        using var kit = new Kit();
        var app = kit.Program();
        new Cell(kit.Store, app).Lock(kit.Vault);
        File.Copy(Kit.Whoami, app, overwrite: true); // an installer, over the launcher
        Fault.Hook = at => { if (at == step) throw new CrashException(); };
        Assert.Throws<CrashException>(() => new Cell(kit.Store, app).Recover(kit.Vault));
        Fault.Hook = null;
        Assert.True(kit.Whole(app, Kit.Whoami));
        Assert.Equal(CellState.Locked, new Cell(kit.Store, app).State());
    }

    [Fact]
    public void An_update_is_noticed_and_locked_without_a_password()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        File.Copy(Kit.Whoami, app, overwrite: true);
        Assert.Equal(CellState.Updated, cell.State());
        cell.Recover(kit.Vault);
        Assert.True(kit.Whole(app, Kit.Whoami));
    }

    [Fact]
    public void The_launcher_deleted_it_is_put_back()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        File.Delete(app);
        Assert.Equal(CellState.Missing, cell.State());
        cell.Recover(kit.Vault);
        Assert.Equal(CellState.Locked, cell.State());
        Assert.True(kit.Whole(app, Kit.Ping));
    }

    private sealed class CrashException : Exception;
}
