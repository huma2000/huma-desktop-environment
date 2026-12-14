using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Huma.Core.Native;

/// <summary>
/// The items pinned to an app's jump list (v0.34). Windows keeps them, with the app's recent and
/// frequent ones, in an automaticDestinations-ms file named like its custom list: an OLE compound
/// file whose DestList stream lists the entries (each with its pin order, or -1), and a stream per
/// entry, named by its number in hex, holding a shortcut. Not documented by Microsoft; the layout
/// is the one forensics tools describe. Readable beside Explorer too.
/// </summary>
public static partial class JumpLists
{
    /// <summary>The app's pinned items, in their pinned order; empty if none or the app can't be told.</summary>
    public static IReadOnlyList<JumpTask> Pinned(string? appId, string? program)
    {
        var id = appId ?? ImplicitAppId(program);
        if (string.IsNullOrEmpty(id)) return Array.Empty<JumpTask>();
        var file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Recent\AutomaticDestinations", $"{Hash(id):x16}.automaticDestinations-ms");
        try
        {
            if (!File.Exists(file)) return Array.Empty<JumpTask>();
            byte[] data;
            using (var read = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (read.Length is < 512 or > 16 * 1024 * 1024) return Array.Empty<JumpTask>();
                data = new byte[read.Length];
                read.ReadExactly(data);
            }
            return ReadPinned(data);
        }
        catch (Exception ex)
        {
            Log.Error($"Reading the pinned items of {id} failed", ex);
            return Array.Empty<JumpTask>();
        }
    }

    /// <summary>The pinned shortcuts of a compound file held in memory (so a file Explorer is writing still reads).</summary>
    private static List<JumpTask> ReadPinned(byte[] data)
    {
        var tasks = new List<JumpTask>();
        var memory = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, memory, data.Length);
        if (CreateILockBytesOnHGlobal(memory, true, out var bytes) != 0)
        {
            Marshal.FreeHGlobal(memory);
            return tasks;
        }
        IStorage? storage = null;
        try
        {
            if (StgOpenStorageOnILockBytes(bytes, null, 0x10 /* STGM_READ | STGM_SHARE_EXCLUSIVE */, IntPtr.Zero, 0, out storage) != 0) return tasks;
            if (StreamBytes(storage, "DestList") is not { } list) return tasks;
            foreach (var entry in PinnedEntries(list))
                if (StreamBytes(storage, entry.ToString("x", System.Globalization.CultureInfo.InvariantCulture)) is { } link && Shortcut(link) is { } task)
                    tasks.Add(task);
            return tasks;
        }
        finally
        {
            if (storage is not null) Marshal.ReleaseComObject(storage);
            Marshal.ReleaseComObject(bytes); // frees the memory too (fDeleteOnRelease)
        }
    }

    /// <summary>
    /// The numbers of the pinned entries in a DestList stream, in pinned order. A 32-byte header
    /// (version, entries, pinned ones, …), then per entry: its fixed part (a checksum, four
    /// object IDs, the computer's name; the entry's number at 0x58; its pin order at 0x6C, -1 if
    /// not pinned), its path's length and the path. Windows 7 and 8 (version 1): the length at
    /// 0x70. Windows 10 and later: at 0x80, with 4 more bytes after the path.
    /// </summary>
    public static IReadOnlyList<int> PinnedEntries(byte[] list)
    {
        var pinned = new List<(int Order, int Entry)>();
        if (list.Length < 32) return [];
        var version = BitConverter.ToInt32(list, 0);
        var count = BitConverter.ToInt32(list, 4);
        var (lengthAt, after) = version >= 3 ? (0x80, 4) : (0x70, 0);
        var position = 32;
        for (var i = 0; i < count && i < 10_000; i++)
        {
            if (position + lengthAt + 2 > list.Length) break;
            var entry = BitConverter.ToInt32(list, position + 0x58);
            var order = BitConverter.ToInt32(list, position + 0x6C);
            var length = BitConverter.ToUInt16(list, position + lengthAt);
            if (order >= 0) pinned.Add((order, entry));
            position += lengthAt + 2 + 2 * length + after;
        }
        return pinned.OrderBy(p => p.Order).Select(p => p.Entry).ToList();
    }

    private static byte[]? StreamBytes(IStorage storage, string name)
    {
        if (storage.OpenStream(name, IntPtr.Zero, 0x10 /* STGM_READ | STGM_SHARE_EXCLUSIVE */, 0, out var stream) != 0 || stream is null) return null;
        try
        {
            stream.Stat(out var stat, 1 /* STATFLAG_NONAME */);
            if (stat.cbSize is <= 0 or > 4 * 1024 * 1024) return null;
            var data = new byte[stat.cbSize];
            stream.Read(data, data.Length, IntPtr.Zero);
            return data;
        }
        finally
        {
            Marshal.ReleaseComObject(stream);
        }
    }

    /// <summary>A saved shortcut (a ShellLink's stream) read as a jump-list entry.</summary>
    private static JumpTask? Shortcut(byte[] data)
    {
        var stream = SHCreateMemStream(data, (uint)data.Length);
        if (stream is null) return null;
        object? link = null;
        try
        {
            link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!);
            if (link is not IPersistStream persist) return null;
            persist.Load(stream);
            return Read(link);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (link is not null) Marshal.ReleaseComObject(link);
            Marshal.ReleaseComObject(stream);
        }
    }

    /// <summary>Only the methods called; the ones before them hold their places in the table.</summary>
    [ComImport, Guid("0000000B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        [PreserveSig] int CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint reserved1, uint reserved2, out IStream stream);
        [PreserveSig] int OpenStream([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr reserved1, uint mode, uint reserved2, out IStream? stream);
    }

    [DllImport("ole32.dll")] private static extern int CreateILockBytesOnHGlobal(IntPtr memory, bool deleteOnRelease, [MarshalAs(UnmanagedType.IUnknown)] out object bytes);
    [DllImport("ole32.dll")] private static extern int StgOpenStorageOnILockBytes([MarshalAs(UnmanagedType.IUnknown)] object bytes, IStorage? priority, uint mode, IntPtr exclude, uint reserved, out IStorage storage);
}
