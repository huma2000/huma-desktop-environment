using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>v0.33: an app's own jump-list categories and tasks, read from its customDestinations-ms file.</summary>
public class JumpListTests
{
    [Fact]
    public void The_file_is_named_after_a_hash_of_the_app_ID()
    {
        Assert.Equal("f01b4d95cf55d32a.customDestinations-ms", JumpLists.FileName("Microsoft.Windows.Explorer"));
        Assert.Equal(JumpLists.Hash("MICROSOFT.WINDOWS.EXPLORER"), JumpLists.Hash("microsoft.windows.explorer"));
    }

    [Fact]
    public void Reads_named_categories_and_tasks()
    {
        var file = new List<byte>();
        file.AddRange(BitConverter.GetBytes(2)); // version
        file.AddRange(BitConverter.GetBytes(3)); // categories
        file.AddRange(BitConverter.GetBytes(0));

        // The tasks first, as some apps save them: they're still listed last.
        file.AddRange(BitConverter.GetBytes(2));
        file.AddRange(BitConverter.GetBytes(1));
        file.AddRange(Link(@"C:\Tools\tool.exe", "--new-window", "New window"));
        file.AddRange(BitConverter.GetBytes(0xBABFFBABu));

        // Recent: left to the Recent list.
        file.AddRange(BitConverter.GetBytes(1));
        file.AddRange(BitConverter.GetBytes(2));
        file.AddRange(BitConverter.GetBytes(0xBABFFBABu));

        const string pinned = "Pinned";
        file.AddRange(BitConverter.GetBytes(0));
        file.AddRange(BitConverter.GetBytes((ushort)pinned.Length));
        file.AddRange(Encoding.Unicode.GetBytes(pinned));
        file.AddRange(BitConverter.GetBytes(2));
        file.AddRange(Link(@"C:\Tools\tool.exe", "https://example.com/a", "Page A"));
        file.AddRange(Link(@"C:\Tools\tool.exe", "https://example.com/b", "Page B"));
        file.AddRange(BitConverter.GetBytes(0xBABFFBABu));

        var categories = JumpLists.Parse(file.ToArray());
        Assert.Equal(2, categories.Count);
        Assert.Equal(pinned, categories[0].Name);
        Assert.Equal(new[] { "Page A", "Page B" }, categories[0].Items.Select(i => i.Title));
        Assert.Equal("https://example.com/b", categories[0].Items[1].Arguments);
        Assert.Null(categories[1].Name);
        var task = Assert.Single(categories[1].Items);
        Assert.Equal(("New window", @"C:\Tools\tool.exe", "--new-window"), (task.Title, task.Path, task.Arguments));
    }

    [Fact]
    public void Broken_files_give_what_could_be_read()
    {
        Assert.Empty(JumpLists.Parse(new byte[5]));
        Assert.Empty(JumpLists.Parse(BitConverter.GetBytes(2).Concat(BitConverter.GetBytes(0)).Concat(BitConverter.GetBytes(0)).ToArray()));
        var unknown = BitConverter.GetBytes(2).Concat(BitConverter.GetBytes(1)).Concat(BitConverter.GetBytes(0)).Concat(BitConverter.GetBytes(7)).ToArray();
        Assert.Empty(JumpLists.Parse(unknown));
        var cut = BitConverter.GetBytes(2).Concat(BitConverter.GetBytes(1)).Concat(BitConverter.GetBytes(0))
            .Concat(BitConverter.GetBytes(2)).Concat(BitConverter.GetBytes(1)).Concat(Link(@"C:\x.exe", "", "X").Take(30)).ToArray();
        Assert.Empty(JumpLists.Parse(cut));
    }

    /// <summary>A shortcut as a jump list keeps it: the ShellLink class ID, then the link saving itself.</summary>
    private static byte[] Link(string path, string arguments, string description)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(path);
            link.SetArguments(arguments);
            link.SetDescription(description);
            var stream = SHCreateMemStream(null, 0)!;
            ((IPersistStream)link).Save(stream, true);
            var size = Marshal.AllocCoTaskMem(8);
            stream.Seek(0, 1, size);
            var length = (int)Marshal.ReadInt64(size);
            Marshal.FreeCoTaskMem(size);
            stream.Seek(0, 0, IntPtr.Zero);
            var bytes = new byte[length];
            stream.Read(bytes, length, IntPtr.Zero);
            Marshal.ReleaseComObject(stream);
            return new Guid("00021401-0000-0000-C000-000000000046").ToByteArray().Concat(bytes).ToArray();
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(StringBuilder file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription(StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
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

    [DllImport("shlwapi.dll")] private static extern IStream? SHCreateMemStream(byte[]? data, uint size);
}
