using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace Huma.DungeonGuard;

/// <summary>
/// An encrypted file: a key of its own (AES-256-GCM, in pieces of 1 MB, each bound to its place and to
/// the header), itself encrypted with the vault's public key. So locking needs no password, only opening.
/// The header says the original's length and SHA-256, to tell without a key whether a file is the original.
/// </summary>
internal static class Sealed
{
    private static readonly byte[] Magic = "MDUNGEON1"u8.ToArray();
    private const int Piece = 1 << 20, Tag = 16, Wrapped = 384, HeaderSize = 9 + 8 + 32 + Wrapped;

    public sealed record Header(long Length, byte[] Hash, byte[] Key, byte[] Raw);

    public static void Write(string from, string to, RSA open)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        Write(source, to, open);
    }

    /// <summary>Encrypts what <paramref name="source"/> holds (from its start) to <paramref name="to"/>.</summary>
    public static void Write(Stream source, string to, RSA open)
    {
        source.Position = 0;
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(9), source.Length);
        SHA256.HashData(source).CopyTo(header, 17);
        source.Position = 0;
        var key = RandomNumberGenerator.GetBytes(32);
        open.Encrypt(key, RSAEncryptionPadding.OaepSHA256).CopyTo(header, 49);
        using var target = new FileStream(to, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        target.Write(header);
        using var aes = new AesGcm(key, Tag);
        CryptographicOperations.ZeroMemory(key);
        byte[] plain = new byte[Piece], cipher = new byte[Piece], tag = new byte[Tag];
        for (var n = 0; n < Pieces(source.Length); n++)
        {
            var size = source.ReadAtLeast(plain, Piece, throwOnEndOfStream: false);
            aes.Encrypt(Nonce(n), plain.AsSpan(0, size), cipher.AsSpan(0, size), tag, header);
            target.Write(cipher, 0, size);
            target.Write(tag);
            if (n == 0) Fault.At("half-encrypted");
        }
        target.Flush(flushToDisk: true);
    }

    /// <summary>Decrypts to <paramref name="to"/> (null: only checks it all). Throws if anything in it was changed.</summary>
    public static void Read(string from, string? to, RSA key)
    {
        using var target = to is null ? null : new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        Read(from, target, key);
    }

    /// <summary>Decrypts into <paramref name="target"/> (null: only checks it all). Throws if anything in it was changed.</summary>
    public static void Read(string from, Stream? target, RSA key)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = ReadHeader(source);
        if (source.Length != HeaderSize + header.Length + (long)Pieces(header.Length) * Tag) throw new CryptographicException("It isn't whole");
        using var aes = new AesGcm(key.Decrypt(header.Key, RSAEncryptionPadding.OaepSHA256), Tag);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] plain = new byte[Piece], cipher = new byte[Piece], tag = new byte[Tag];
        var left = header.Length;
        for (var n = 0; n < Pieces(header.Length); n++)
        {
            var size = (int)Math.Min(Piece, left);
            source.ReadExactly(cipher, 0, size);
            source.ReadExactly(tag);
            aes.Decrypt(Nonce(n), cipher.AsSpan(0, size), tag, plain.AsSpan(0, size), header.Raw);
            hash.AppendData(plain, 0, size);
            target?.Write(plain, 0, size);
            left -= size;
            if (n == 0 && target is not null) Fault.At("half-decrypted");
        }
        if (!hash.GetHashAndReset().AsSpan().SequenceEqual(header.Hash)) throw new CryptographicException("It isn't what was locked");
        if (target is FileStream file) file.Flush(flushToDisk: true);
        else target?.Flush();
    }

    public static Header ReadHeader(string path)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return ReadHeader(source);
    }

    private static Header ReadHeader(FileStream source)
    {
        var raw = new byte[HeaderSize];
        source.ReadExactly(raw);
        if (!raw.AsSpan(0, 9).SequenceEqual(Magic)) throw new CryptographicException("Not one of the dungeons' files");
        var length = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(9));
        if (length < 0) throw new CryptographicException("A wrong length");
        return new Header(length, raw[17..49], raw[49..], raw);
    }

    private static int Pieces(long length) => (int)Math.Max(1, (length + Piece - 1) / Piece);

    private static byte[] Nonce(int n)
    {
        var nonce = new byte[12]; // the key is used for this file only: the piece's number is enough
        BinaryPrimitives.WriteInt32LittleEndian(nonce, n);
        return nonce;
    }
}

/// <summary>
/// Tests: a step where something can stop half way (a crash, a power cut). A test makes it throw
/// there, and checks that whatever was left is found and set right.
/// </summary>
internal static class Fault
{
    public static Action<string>? Hook = null;

    public static void At(string step) => Hook?.Invoke(step);
}
