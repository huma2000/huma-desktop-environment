using System.IO;

namespace Huma.Core;

/// <summary>Files named by others (a notification, another program's command): only those on this PC are touched.</summary>
public static class LocalFile
{
    /// <summary>
    /// The file's path (from a path or a file: link) if it's on this PC and there; null if not. Web and
    /// app-package addresses aren't fetched, and network paths are refused before anything touches them:
    /// even asking whether such a file exists would send this user's sign-in to that computer. Device
    /// paths (\\?\, \\.\) too.
    /// </summary>
    public static string? Find(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        string path;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            if (!uri.IsFile || uri.IsUnc) return null;
            path = uri.LocalPath;
        }
        else path = source;
        // Only a drive's path: anything else full (\\host, //host, \\?\, \??\UNC\host…) may reach another computer.
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')) return null;
        return File.Exists(path) ? path : null;
    }

    private static readonly byte[][] Protected =
    [
        new Guid("2211B3FB-BD23-11D2-B4B7-00A0C955FC6E").ToByteArray(), // ASF's content encryption object
        new Guid("298AE614-2622-4C17-B935-DAE07EE9289C").ToByteArray(), // and its extended one
    ];

    /// <summary>
    /// Whether playing this file could send Windows' player to the internet: a playlist (text, whatever
    /// its name says) holds addresses, and a protected Windows Media file asks its seller for a licence.
    /// </summary>
    public static bool MediaGoesOnline(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[64 * 1024];
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return MediaGoesOnline(head.AsSpan(0, read));
    }

    internal static bool MediaGoesOnline(ReadOnlySpan<byte> head)
    {
        foreach (var id in Protected)
            if (head.IndexOf(id) >= 0) return true;
        if (head.StartsWith(new byte[] { 0xFF, 0xFE }) || head.StartsWith(new byte[] { 0xFE, 0xFF })) return true; // text in UTF-16
        var start = head[..Math.Min(head.Length, 256)];
        if (start.Length == 0) return false;
        foreach (var b in start)
            if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0C)) return false; // sound or video: never 256 bytes of text
        return true;
    }
}
