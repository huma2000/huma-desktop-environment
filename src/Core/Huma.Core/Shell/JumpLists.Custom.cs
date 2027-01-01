using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Huma.Core.Native;

/// <summary>
/// An app's own jump-list entries: its tasks ("New window", "New private window") and its own
/// categories ("Most visited", "Pinned"). Windows has no API that reads them back, so they're read
/// from the file it keeps per app ID under Recent\CustomDestinations: a few categories of shortcuts,
/// each one saved as the shell's own ShellLink object saves itself.
/// </summary>
public static partial class JumpLists
{
    /// <summary>
    /// One entry: its title, and what it starts (a program with arguments, or a shell item when
    /// there's no file, <see cref="IdList"/>). <see cref="Separator"/>: a line between tasks.
    /// </summary>
    public sealed record JumpTask(string Title, string? Path, string? Arguments, string? Directory, byte[]? IdList, bool Separator = false);

    /// <summary>A category of entries; <see cref="Name"/> is null for the app's tasks.</summary>
    public sealed record JumpCategory(string? Name, IReadOnlyList<JumpTask> Items);

    private const uint CategoryEnd = 0xBABFFBAB;
    private const int CustomCategory = 0, KnownCategory = 1, TasksCategory = 2;

    /// <summary>
    /// The app's own categories, then its tasks, as its jump list on the taskbar has them; empty if
    /// it has none or the app can't be told. The app is told as for <see cref="Recent"/>.
    /// </summary>
    public static IReadOnlyList<JumpCategory> Custom(string? appId, string? program)
    {
        var id = appId ?? ImplicitAppId(program);
        if (string.IsNullOrEmpty(id)) return Array.Empty<JumpCategory>();
        var file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Recent\CustomDestinations", FileName(id));
        try
        {
            return File.Exists(file) ? Parse(File.ReadAllBytes(file)) : Array.Empty<JumpCategory>();
        }
        catch (Exception ex)
        {
            Log.Error($"Reading the jump list of {id} failed", ex);
            return Array.Empty<JumpCategory>();
        }
    }

    /// <summary>The file Windows keeps an app's own jump list in: a CRC-64 of its app ID, in capitals.</summary>
    public static string FileName(string appId) => $"{Hash(appId):x16}.customDestinations-ms";

    /// <summary>
    /// CRC-64 (polynomial 0x92C64265D32139A4, bits reflected, starting from all ones, nothing
    /// XORed at the end) of the app ID in capitals, as UTF-16: "Microsoft.Windows.Explorer" gives
    /// f01b4d95cf55d32a.
    /// </summary>
    public static ulong Hash(string appId)
    {
        var crc = ulong.MaxValue;
        foreach (var b in Encoding.Unicode.GetBytes(appId.ToUpperInvariant()))
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x92C64265D32139A4UL : crc >> 1;
        }
        return crc;
    }

    /// <summary>
    /// A customDestinations-ms file's categories: a version, a count and a reserved number, then per
    /// category its kind (0 named, 1 Recent or Frequent, 2 tasks), its name (named ones), its
    /// entries (each a class ID, then the object's saved self), and an end mark. Recent and
    /// Frequent are left out: <see cref="Recent"/> reads those. Tasks come last, as on the taskbar.
    /// </summary>
    public static IReadOnlyList<JumpCategory> Parse(byte[] data)
    {
        var categories = new List<JumpCategory>();
        if (data.Length < 12) return categories;
        var count = BitConverter.ToInt32(data, 4);
        if (count is < 0 or > 100) return categories;
        var stream = SHCreateMemStream(data, (uint)data.Length);
        if (stream is null) return categories;
        try
        {
            var position = 12;
            JumpCategory? tasks = null;
            for (var c = 0; c < count && position + 4 <= data.Length; c++)
            {
                var kind = BitConverter.ToInt32(data, position);
                position += 4;
                switch (kind)
                {
                    case CustomCategory:
                        if (position + 2 > data.Length) return categories;
                        var length = BitConverter.ToUInt16(data, position);
                        position += 2;
                        if (position + 2 * length > data.Length) return categories;
                        var name = Indirect(Encoding.Unicode.GetString(data, position, 2 * length));
                        position += 2 * length;
                        if (Items(data, stream, ref position) is not { } items) return categories;
                        if (items.Count > 0) categories.Add(new JumpCategory(name, items));
                        break;
                    case KnownCategory:
                        position += 4;
                        break;
                    case TasksCategory:
                        if (Items(data, stream, ref position) is not { } taskItems) return categories;
                        if (taskItems.Any(t => !t.Separator)) tasks = new JumpCategory(null, taskItems);
                        break;
                    default:
                        return categories; // a kind this doesn't know: where the next starts can't be told
                }
                if (position + 4 <= data.Length && BitConverter.ToUInt32(data, position) == CategoryEnd) position += 4;
            }
            if (tasks is not null) categories.Add(tasks);
            return categories;
        }
        finally
        {
            Marshal.ReleaseComObject(stream);
        }
    }

    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046"), ShellItemClass = new("9AC9FBE1-E0A2-4AD6-B4EE-E212013EA917");

    /// <summary>A category's entries, from its count on; null if one can't be read (the rest can't be found then).</summary>
    private static List<JumpTask>? Items(byte[] data, IStream stream, ref int position)
    {
        if (position + 4 > data.Length) return null;
        var count = BitConverter.ToInt32(data, position);
        position += 4;
        if (count is < 0 or > 1000) return null;
        var items = new List<JumpTask>();
        for (var i = 0; i < count; i++)
        {
            if (position + 16 > data.Length) return null;
            var clsid = new Guid(data.AsSpan(position, 16));
            position += 16;
            // Only what Windows writes there: a shortcut or a shell item. The file is the user's to
            // change, and any other class named in it would be made, and given its data, inside HDE.
            if (clsid != ShellLinkClass && clsid != ShellItemClass) return null;
            if (Type.GetTypeFromCLSID(clsid) is not { } type) return null;
            object? item = null;
            try
            {
                item = Activator.CreateInstance(type);
                if (item is not IPersistStream persist) return null;
                stream.Seek(position, 0 /* STREAM_SEEK_SET */, IntPtr.Zero);
                persist.Load(stream);
                var at = Marshal.AllocCoTaskMem(8);
                try
                {
                    stream.Seek(0, 1 /* STREAM_SEEK_CUR */, at);
                    position = (int)Marshal.ReadInt64(at);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(at);
                }
                if (Read(item) is { } task) items.Add(task);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (item is not null) Marshal.ReleaseComObject(item);
            }
        }
        return items;
    }

    /// <summary>A shortcut's or shell item's title and what it starts; null if it has neither.</summary>
    private static JumpTask? Read(object item)
    {
        if (item is IShellLinkW link)
        {
            var store = item as IPropertyStore;
            if (store is not null && Bool(store, PKEY_IsDestListSeparator)) return new JumpTask("", null, null, null, null, Separator: true);
            var path = Text((b, n) => link.GetPath(b, n, IntPtr.Zero, 0));
            var arguments = Text((b, n) => link.GetArguments(b, n));
            var directory = Text((b, n) => link.GetWorkingDirectory(b, n));
            byte[]? idList = null;
            if (link.GetIDList(out var pidl) == 0 && pidl != IntPtr.Zero)
            {
                try
                {
                    idList = new byte[ILGetSize(pidl)];
                    Marshal.Copy(pidl, idList, 0, idList.Length);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pidl);
                }
            }
            var title = (store is not null ? Indirect(PropertyText(store, PKEY_Title)) : null)
                        ?? Indirect(Text((b, n) => link.GetDescription(b, n)))
                        ?? (path is not null ? System.IO.Path.GetFileNameWithoutExtension(path) : null);
            if (string.IsNullOrWhiteSpace(title) || (path is null && idList is null)) return null;
            return new JumpTask(title, path, arguments, directory, path is null ? idList : null);
        }
        if (item is IShellItem shellItem)
        {
            var path = Name(shellItem, SIGDN_DESKTOPABSOLUTEPARSING);
            var title = Name(shellItem, SIGDN_NORMALDISPLAY);
            return string.IsNullOrEmpty(path) ? null : new JumpTask(string.IsNullOrEmpty(title) ? System.IO.Path.GetFileName(path) : title, path, null, null, null);
        }
        return null;
    }

    /// <summary>Starts an entry: its program with its arguments, or its shell item.</summary>
    public static void Run(JumpTask task)
    {
        try
        {
            if (task.Path is not null)
            {
                var info = new System.Diagnostics.ProcessStartInfo(task.Path, task.Arguments ?? "") { UseShellExecute = true };
                if (!string.IsNullOrEmpty(task.Directory) && System.IO.Directory.Exists(task.Directory)) info.WorkingDirectory = task.Directory;
                using (System.Diagnostics.Process.Start(info)) { }
            }
            else if (task.IdList is not null) Launch.OpenItem(task.IdList);
        }
        catch (Exception ex)
        {
            Log.Error($"Starting a jump-list task failed", ex);
        }
    }

    private static string? Text(Func<StringBuilder, int, int> get)
    {
        var buffer = new StringBuilder(2048);
        return get(buffer, buffer.Capacity) == 0 && buffer.Length > 0 ? buffer.ToString() : null;
    }

    /// <summary>"@shell32.dll,-1234" and "ms-resource:" names as the text they stand for.</summary>
    private static string? Indirect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!text.StartsWith('@')) return text;
        var output = new StringBuilder(1024);
        return SHLoadIndirectString(Environment.ExpandEnvironmentVariables(text), output, output.Capacity, IntPtr.Zero) == 0 && output.Length > 0
            ? output.ToString() : null;
    }

    private static PropertyKey PKEY_Title = new(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);
    private static PropertyKey PKEY_IsDestListSeparator = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 6);
    private const ushort VT_LPWSTR = 31, VT_BOOL = 11;

    private static string? PropertyText(IPropertyStore store, PropertyKey key)
    {
        if (store.GetValue(ref key, out var value) != 0) return null;
        try
        {
            return value.vt == VT_LPWSTR && value.pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.pointer) : null;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private static bool Bool(IPropertyStore store, PropertyKey key)
    {
        if (store.GetValue(ref key, out var value) != 0) return false;
        try
        {
            return value.vt == VT_BOOL && (short)value.pointer.ToInt64() != 0;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid format, uint id)
    {
        public Guid Format = format;
        public uint Id = id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort reserved1, reserved2, reserved3;
        public IntPtr pointer;
        public IntPtr pointer2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("00000109-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistStream
    {
        void GetClassID(out Guid clsid);
        [PreserveSig] int IsDirty();
        void Load(IStream stream);
        void Save(IStream stream, [MarshalAs(UnmanagedType.Bool)] bool clearDirty);
        void GetSizeMax(out long size);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
        [PreserveSig] int GetIDList(out IntPtr pidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int GetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        [PreserveSig] int GetArguments([MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
    }

    [DllImport("shlwapi.dll")] private static extern IStream? SHCreateMemStream(byte[] data, uint size);
    [DllImport("shell32.dll")] private static extern uint ILGetSize(IntPtr pidl);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, IntPtr reserved);
}
