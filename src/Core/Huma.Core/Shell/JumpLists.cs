using System.IO;
using System.Runtime.InteropServices;

namespace Huma.Core.Native;

/// <summary>
/// The files an app opened lately, as its jump list on the taskbar shows them. Windows keeps them
/// per app (by its app ID); only the Recent and Frequent lists can be read this way. An app's own
/// categories and tasks are read from its file instead (JumpLists.Custom.cs).
/// </summary>
public static partial class JumpLists
{
    /// <summary>A file in an app's list: its name as Explorer shows it, and where it is.</summary>
    public sealed record Entry(string Name, string Path);

    private const int ADLT_RECENT = 0, ADLT_FREQUENT = 1;
    private const uint SIGDN_NORMALDISPLAY = 0, SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;

    /// <summary>
    /// The app's recent files (its frequent ones if it has no recent ones), most recent first;
    /// empty if none or the app can't be told. <paramref name="appId"/>: the app's ID if it has one
    /// of its own; otherwise the one Windows makes from <paramref name="program"/>'s path.
    /// </summary>
    public static IReadOnlyList<Entry> Recent(string? appId, string? program, int count = 10)
    {
        var id = appId ?? ImplicitAppId(program);
        if (string.IsNullOrEmpty(id)) return Array.Empty<Entry>();
        try
        {
            var lists = (IApplicationDocumentLists)new ApplicationDocumentLists();
            try
            {
                lists.SetAppID(id);
                var recent = Read(lists, ADLT_RECENT, count);
                return recent.Count > 0 ? recent : Read(lists, ADLT_FREQUENT, count);
            }
            finally
            {
                Marshal.ReleaseComObject(lists);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Reading the recent files of {id} failed", ex);
            return Array.Empty<Entry>();
        }
    }

    private static List<Entry> Read(IApplicationDocumentLists lists, int which, int count)
    {
        var entries = new List<Entry>();
        var arrayId = typeof(IObjectArray).GUID;
        if (lists.GetList(which, (uint)count, ref arrayId, out var found) != 0 || found is not IObjectArray array) return entries;
        try
        {
            array.GetCount(out var n);
            var itemId = typeof(IShellItem).GUID;
            for (uint i = 0; i < n && entries.Count < count; i++)
            {
                if (array.GetAt(i, ref itemId, out var got) != 0 || got is not IShellItem item) continue;
                try
                {
                    var name = Name(item, SIGDN_NORMALDISPLAY);
                    var path = Name(item, SIGDN_DESKTOPABSOLUTEPARSING);
                    if (!string.IsNullOrEmpty(path)) entries.Add(new Entry(string.IsNullOrEmpty(name) ? Path.GetFileName(path) : name, path));
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(array);
        }
        return entries;
    }

    private static string? Name(IShellItem item, uint how)
    {
        if (item.GetDisplayName(how, out var text) != 0 || text == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    /// <summary>
    /// The app ID Windows gives a program that doesn't name its own: its path, with the known
    /// folder it's in written as that folder's ID ("{6D809377-…}\Vendor\app.exe").
    /// </summary>
    public static string? ImplicitAppId(string? program)
    {
        if (string.IsNullOrEmpty(program)) return null;
        string? best = null;
        var bestLength = 0;
        foreach (var folder in KnownFolders)
        {
            if (SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out var pointer) != 0) continue;
            var path = Marshal.PtrToStringUni(pointer)?.TrimEnd('\\');
            Marshal.FreeCoTaskMem(pointer);
            if (string.IsNullOrEmpty(path) || path.Length <= bestLength
                || !program.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)) continue;
            best = folder.ToString("B").ToUpperInvariant() + program[path.Length..];
            bestLength = path.Length;
        }
        return best ?? program;
    }

    /// <summary>Program Files (64- and 32-bit), System32, SysWOW64, Windows, local and roaming AppData, ProgramData.</summary>
    private static readonly Guid[] KnownFolders =
    {
        new("6D809377-6AF0-444B-8957-A3773F02200E"), new("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E"),
        new("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7"), new("D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27"),
        new("F38BF404-1D43-42F2-9305-67DE0B28FC23"), new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091"),
        new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D"), new("62AB5D82-FDC1-4DC3-A9DD-070D1D495D97"),
    };

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    [ComImport, Guid("86bec222-30f2-47e0-9f25-60d11cd75c28")]
    private class ApplicationDocumentLists { }

    [ComImport, Guid("3c594f9f-9f30-47a1-979a-c9e83d3d0a06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationDocumentLists
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        [PreserveSig] int GetList(int listType, uint itemsDesired, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? list);
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, out IntPtr result);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint how, out IntPtr name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }
}
