using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dungeons;

/// <summary>
/// The keys: a pair (the public half in the clear, for locking), its private half encrypted with a
/// random key, and that one once for each thing that opens it: the password, the master password,
/// the recovery code, each Windows Hello. No password is kept, nor anything to compare it with but
/// whether it opens its slot.
/// </summary>
internal sealed class Vault
{
    public const string Password = "password", Master = "master", Recovery = "recovery", Hello = "hello";
    private const int HashRounds = 600_000;

    public sealed record Slot(string Kind, string Who, byte[] Salt, int Rounds, byte[] Key);
    public sealed record Contents(byte[] Public, byte[] Private, List<Slot> Slots);

    public Contents Data { get; }
    private readonly string _path;

    private Vault(string path, Contents data) => (_path, Data) = (path, data);

    public static string Home => Environment.GetEnvironmentVariable("DUNGEON_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagicDungeonsPrototype");

    private static string FilePath => Path.Combine(Home, "vault.json");

    public static Vault Load() => new(FilePath, JsonSerializer.Deserialize<Contents>(File.ReadAllText(FilePath))!);

    /// <summary>A new vault, and its recovery code: shown once, kept nowhere.</summary>
    public static (Vault Vault, string Recovery) Create(string password, string master)
    {
        // Another vault in its place would leave what's locked closed for ever.
        if (File.Exists(FilePath)) throw new InvalidOperationException("There's a vault already: " + FilePath);
        Directory.CreateDirectory(Home);
        using var pair = RSA.Create(3072);
        var key = RandomNumberGenerator.GetBytes(32);
        var code = NewCode();
        var vault = new Vault(FilePath, new Contents(pair.ExportRSAPublicKey(), Wrap(key, pair.ExportPkcs8PrivateKey()),
            [MakeSlot(Password, "", password, key), MakeSlot(Master, "", master, key), MakeSlot(Recovery, "", Plain(code), key)]));
        vault.Save();
        CryptographicOperations.ZeroMemory(key);
        return (vault, code);
    }

    public RSA PublicKey()
    {
        var rsa = RSA.Create();
        rsa.ImportRSAPublicKey(Data.Public, out _);
        return rsa;
    }

    /// <summary>The private key, or null: nothing of <paramref name="kinds"/> is opened by this.</summary>
    public RSA? Open(string secret, params string[] kinds) => KeyFrom(secret, kinds) is { } key ? PrivateKey(key) : null;

    private RSA PrivateKey(byte[] key)
    {
        var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(Unwrap(key, Data.Private), out _);
        return rsa;
    }

    private byte[]? KeyFrom(string secret, string[] kinds)
    {
        foreach (var slot in Data.Slots.Where(s => kinds.Contains(s.Kind)))
        {
            try { return Unwrap(Stretch(slot.Kind == Recovery ? Plain(secret) : secret, slot.Salt, slot.Rounds), slot.Key); }
            catch (AuthenticationTagMismatchException) { /* not this one */ }
        }
        return null;
    }

    /// <summary>A new everyday password, by the master password or the recovery code (never by the old one).</summary>
    public bool Reset(string secret, string password)
    {
        if (KeyFrom(secret, [Master, Recovery]) is not { } key) return false;
        Put(MakeSlot(Password, "", password, key));
        return true;
    }

    /// <summary>Lets a Windows Hello (what its key signs of <paramref name="salt"/>) open the vault; the master password allows it.</summary>
    public bool AddHello(string master, string who, byte[] salt, byte[] signature)
    {
        if (KeyFrom(master, [Master]) is not { } key) return false;
        Put(new Slot(Hello, who, salt, 0, Wrap(FromSignature(signature, salt), key)));
        return true;
    }

    public RSA? OpenHello(string who, byte[] signature)
    {
        if (Data.Slots.FirstOrDefault(s => s.Kind == Hello && s.Who == who) is not { } slot) return null;
        try { return PrivateKey(Unwrap(FromSignature(signature, slot.Salt), slot.Key)); }
        catch (AuthenticationTagMismatchException) { return null; }
    }

    private static byte[] FromSignature(byte[] signature, byte[] salt) => HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, 32, salt, "Magic dungeons, Windows Hello"u8.ToArray());

    private void Put(Slot slot)
    {
        Data.Slots.RemoveAll(s => s.Kind == slot.Kind && s.Who == slot.Who);
        Data.Slots.Add(slot);
        Save();
    }

    private static Slot MakeSlot(string kind, string who, string secret, byte[] key)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        return new Slot(kind, who, salt, HashRounds, Wrap(Stretch(secret, salt, HashRounds), key));
    }

    private static byte[] Stretch(string secret, byte[] salt, int rounds) => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret.Normalize()), salt, rounds, HashAlgorithmName.SHA512, 32);

    private static byte[] Wrap(byte[] with, byte[] what)
    {
        var made = new byte[12 + 16 + what.Length];
        RandomNumberGenerator.Fill(made.AsSpan(0, 12));
        using var aes = new AesGcm(with, 16);
        aes.Encrypt(made.AsSpan(0, 12), what, made.AsSpan(28), made.AsSpan(12, 16));
        return made;
    }

    private static byte[] Unwrap(byte[] with, byte[] what)
    {
        var plain = new byte[what.Length - 28];
        using var aes = new AesGcm(with, 16);
        aes.Decrypt(what.AsSpan(0, 12), what.AsSpan(28), what.AsSpan(12, 16), plain);
        return plain;
    }

    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no I, O, 0, 1

    /// <summary>Eight groups of four: 160 bits.</summary>
    private static string NewCode() => string.Join("-", Enumerable.Range(0, 8).Select(_ => RandomNumberGenerator.GetString(Letters, 4)));

    private static string Plain(string code) => new(code.ToUpperInvariant().Where(Letters.Contains).ToArray());

    private void Save()
    {
        var fresh = _path + ".new";
        using (var file = new FileStream(fresh, FileMode.Create))
        {
            JsonSerializer.Serialize(file, Data);
            file.Flush(flushToDisk: true);
        }
        File.Move(fresh, _path, overwrite: true);
    }
}
