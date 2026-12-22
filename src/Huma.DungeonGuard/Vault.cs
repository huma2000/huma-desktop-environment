using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// The keys: a pair (the public half in the clear, for locking), its private half encrypted with a
/// random key, and that one once for each thing that opens it: the everyday password, the master
/// password, the recovery code, and each account's Windows Hello. No password is kept, nor anything
/// to compare it with but whether it opens its slot.
/// </summary>
/// <remarks>
/// Windows Hello is a key, not a yes or no that any program could fake: a key only Hello uses (in the
/// security chip) signs the slot's random bytes, always with the same result (RSA, PKCS #1), and what
/// it signs is what opens the slot. The master password allows each account's.
/// </remarks>
internal sealed class Vault
{
    private const int HashRounds = 600_000;

    public sealed record Slot(string Kind, string Who, byte[] Salt, int Rounds, byte[] Key);
    public sealed record Contents(byte[] Public, byte[] Private, List<Slot> Slots);

    public Contents Data { get; }
    private readonly string _path;

    private Vault(string path, Contents data) => (_path, Data) = (path, data);

    public static bool Exists(Store store) => File.Exists(store.VaultPath);

    public static Vault Load(Store store) => new(store.VaultPath, JsonSerializer.Deserialize(File.ReadAllText(store.VaultPath), StoreJson.Default.Contents)!);

    /// <summary>A new vault, and its recovery code: shown once, kept nowhere.</summary>
    public static (Vault Vault, string Recovery) Create(Store store, string password, string master)
    {
        // Another vault in its place would leave what's locked closed for ever.
        if (Exists(store)) throw new InvalidOperationException("There's a vault already");
        using var pair = RSA.Create(3072);
        var key = RandomNumberGenerator.GetBytes(32);
        var code = NewCode();
        var vault = new Vault(store.VaultPath, new Contents(pair.ExportRSAPublicKey(), Wrap(key, pair.ExportPkcs8PrivateKey()),
            [MakeSlot(P.Password, password, key), MakeSlot(P.Master, master, key), MakeSlot(P.Recovery, Plain(code), key)]));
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

    /// <summary>The private key, or null: no slot of <paramref name="kinds"/> is opened by this.</summary>
    public RSA? Open(string secret, params string[] kinds) => KeyFrom(secret, kinds) is { } key ? PrivateKey(key) : null;

    private RSA PrivateKey(byte[] key)
    {
        var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(Unwrap(key, Data.Private), out _);
        CryptographicOperations.ZeroMemory(key);
        return rsa;
    }

    private byte[]? KeyFrom(string secret, string[] kinds)
    {
        foreach (var slot in Data.Slots.Where(s => kinds.Contains(s.Kind)))
        {
            try { return Unwrap(Stretch(slot.Kind == P.Recovery ? Plain(secret) : secret, slot.Salt, slot.Rounds), slot.Key); }
            catch (AuthenticationTagMismatchException) { /* not this one */ }
        }
        return null;
    }

    /// <summary>A new everyday password, by the master password or the recovery code (never by the old one).</summary>
    public bool Reset(string secret, string password)
    {
        if (KeyFrom(secret, [P.Master, P.Recovery]) is not { } key) return false;
        Data.Slots.RemoveAll(s => s.Kind == P.Password);
        Data.Slots.Add(MakeSlot(P.Password, password, key));
        CryptographicOperations.ZeroMemory(key);
        Save();
        return true;
    }

    /// <summary>The bytes an account's Windows Hello signs; null if it has none.</summary>
    public byte[]? HelloSalt(string who) => Data.Slots.FirstOrDefault(s => s.Kind == P.Hello && s.Who == who)?.Salt;

    /// <summary>Lets an account's Windows Hello (what it signed of <paramref name="salt"/>) open the vault; the master password allows it.</summary>
    public bool AddHello(string master, string who, byte[] salt, byte[] signature)
    {
        if (salt.Length < 32 || signature.Length < 128 || KeyFrom(master, [P.Master]) is not { } key) return false;
        Data.Slots.RemoveAll(s => s.Kind == P.Hello && s.Who == who);
        Data.Slots.Add(new Slot(P.Hello, who, salt, 0, Wrap(FromSignature(signature, salt), key)));
        CryptographicOperations.ZeroMemory(key);
        Save();
        return true;
    }

    public bool RemoveHello(string who)
    {
        if (Data.Slots.RemoveAll(s => s.Kind == P.Hello && s.Who == who) == 0) return false;
        Save();
        return true;
    }

    public RSA? OpenHello(string who, byte[] signature) => HelloKey(who, signature) is { } key ? PrivateKey(key) : null;

    /// <summary>A new everyday password, by an account's Windows Hello (the guard checks it's an administrator's).</summary>
    public bool ResetByHello(string who, byte[] signature, string password)
    {
        if (HelloKey(who, signature) is not { } key) return false;
        Data.Slots.RemoveAll(s => s.Kind == P.Password);
        Data.Slots.Add(MakeSlot(P.Password, password, key));
        CryptographicOperations.ZeroMemory(key);
        Save();
        return true;
    }

    private byte[]? HelloKey(string who, byte[] signature)
    {
        if (Data.Slots.FirstOrDefault(s => s.Kind == P.Hello && s.Who == who) is not { } slot) return null;
        try { return Unwrap(FromSignature(signature, slot.Salt), slot.Key); }
        catch (AuthenticationTagMismatchException) { return null; }
    }

    private static byte[] FromSignature(byte[] signature, byte[] salt) => HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, 32, salt, "Magic dungeons, Windows Hello"u8.ToArray());

    private static Slot MakeSlot(string kind, string secret, byte[] key)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        return new Slot(kind, "", salt, HashRounds, Wrap(Stretch(secret, salt, HashRounds), key));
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

    private void Save() => Store.WriteWhole(_path, JsonSerializer.SerializeToUtf8Bytes(Data, StoreJson.Default.Contents));
}
