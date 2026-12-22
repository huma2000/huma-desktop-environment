using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Huma.DungeonGuard;

/// <summary>
/// A locked program's folder, as the guard (SYSTEM) changes it. The folder may be one its users can
/// write to (a program installed for one account), so whatever they put there is never followed: the
/// folder is opened once, and refused if it's a link itself or isn't really where it's said to be (a
/// link above it); everything after is done through that handle, on one name in it, never on a path.
/// A name that's a link (a junction, a symbolic link) is never read, written or followed: only
/// deleted or moved, as a name. A file with more than one name (a hard link: it may be some other
/// file's) is never read, written or given permissions.
/// </summary>
internal sealed class ProgramFolder : IDisposable
{
    private readonly SafeFileHandle _handle;

    public string Path { get; }

    private ProgramFolder(SafeFileHandle handle, string path) => (_handle, Path) = (handle, path);

    /// <summary>
    /// The folder at <paramref name="path"/> (full, long). Throws <see cref="DirectoryNotFoundException"/>
    /// if there's none, and <see cref="RedirectedException"/> if it's a link or reached through one.
    /// </summary>
    public static ProgramFolder Open(string path)
    {
        var handle = CreateFileW(path, ListDirectory | Traverse | ReadAttributes | ReadControl | Synchronize, ShareAll, 0, 3 /* OPEN_EXISTING */,
            0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS: a folder */ | 0x00200000 /* FILE_FLAG_OPEN_REPARSE_POINT */, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw error is 2 or 3 ? new DirectoryNotFoundException($"There's no folder {path}") : Failure(error, path);
        }
        try
        {
            var (attributes, _) = AttributesOf(handle);
            if ((attributes & ReparsePoint) != 0) throw new RedirectedException(path);
            if ((attributes & Directory) == 0) throw new DirectoryNotFoundException($"{path} isn't a folder");
            if (!SamePath(FinalPath(handle), path)) throw new RedirectedException(path);
            return new ProgramFolder(handle, path);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Whether there's anything by that name (a file, a folder or a link).</summary>
    public bool Exists(string name)
    {
        var status = Open(name, ReadAttributes | Synchronize, 1 /* FILE_OPEN */, 0, out var handle);
        using (handle) return status >= 0;
    }

    /// <summary>Whether the name is a link (a junction, a symbolic link) or a file with other names (a hard link).</summary>
    public bool IsLinked(string name)
    {
        var status = Open(name, ReadAttributes | Synchronize, 1, 0, out var handle);
        using (handle)
        {
            if (status < 0) return false;
            var (attributes, _) = AttributesOf(handle);
            if ((attributes & ReparsePoint) != 0) return true;
            return (attributes & Directory) == 0 && LinksOf(handle, name) != 1;
        }
    }

    /// <summary>A file, to read; refused if it's a link, a folder, or has other names.</summary>
    public FileStream OpenRead(string name)
    {
        var handle = OpenFile(name, GenericRead | Synchronize, NonDirectory);
        try
        {
            Plain(handle, name);
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A new file, to write (throws if the name is taken); with only <paramref name="dacl"/>'s
    /// permissions from its first byte, or the folder's (null).
    /// </summary>
    public FileStream Create(string name, string? dacl = null)
    {
        var descriptor = 0;
        nint sd = 0;
        if (dacl is not null && !ConvertStringSecurityDescriptorToSecurityDescriptorW(dacl, 1, out sd, out descriptor)) throw new Win32Exception();
        try
        {
            var status = Open(name, GenericRead | GenericWrite | Synchronize, 2 /* FILE_CREATE */, NonDirectory, out var handle, sd);
            if (status < 0)
            {
                handle.Dispose();
                throw Failure(status, name);
            }
            return new FileStream(handle, FileAccess.ReadWrite);
        }
        finally { if (sd != 0) LocalFree(sd); }
    }

    /// <summary>
    /// Deletes a name: a file, or a link as itself (never what it leads to). Nothing if there's none.
    /// Throws if it's in use (a program still running), or a real folder.
    /// </summary>
    public void Delete(string name)
    {
        var status = Open(name, DeleteAccess | ReadAttributes | Synchronize, 1, 0, out var handle);
        using (handle)
        {
            if (Missing(status)) return;
            if (status < 0) throw Failure(status, name);
            var (attributes, _) = AttributesOf(handle);
            if ((attributes & Directory) != 0 && (attributes & ReparsePoint) == 0) throw new IOException($"{name} is a folder");
            var posix = 0x1 | 0x2; // FILE_DISPOSITION_DELETE | FILE_DISPOSITION_POSIX_SEMANTICS: gone at once, even if it's open
            if (SetFileInformationByHandle(handle, 21 /* FileDispositionInfoEx */, ref posix, 4)) return;
            var delete = 1;
            if (!SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref delete, 4)) throw Failure(Marshal.GetLastWin32Error(), name);
        }
    }

    /// <summary>Gives a name another (in this folder); a file or a link, as itself. Works while it runs.</summary>
    public unsafe void Move(string from, string to, bool replace = false)
    {
        CheckName(to);
        var handle = OpenFile(from, DeleteAccess | ReadAttributes | Synchronize, 0);
        using (handle)
        {
            var (attributes, _) = AttributesOf(handle);
            if ((attributes & Directory) != 0) throw new IOException($"{from} is a folder");
            // FILE_RENAME_INFORMATION: ReplaceIfExists (padded to a pointer), RootDirectory, FileNameLength, FileName.
            var nameBytes = to.Length * 2;
            var size = 8 + nint.Size + 4 + nameBytes + 2;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                unsafe
                {
                    var bytes = new Span<byte>((void*)buffer, size);
                    bytes.Clear();
                    bytes[0] = (byte)(replace ? 1 : 0);
                    *(nint*)(buffer + 8) = _handle.DangerousGetHandle();
                    *(int*)(buffer + 8 + nint.Size) = nameBytes;
                    fixed (char* text = to) Buffer.MemoryCopy(text, (void*)(buffer + 8 + nint.Size + 4), nameBytes, nameBytes);
                }
                var status = NtSetInformationFile(handle, out _, buffer, size, 10 /* FileRenameInformation */);
                if (status < 0) throw Failure(status, from);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    /// <summary>
    /// Puts <paramref name="with"/> in <paramref name="place"/>'s name and what was there in <paramref name="aside"/>;
    /// works while what was there runs. Each keeps its own permissions.
    /// </summary>
    public void Swap(string place, string with, string aside)
    {
        Move(place, aside);
        try { Move(with, place); }
        catch
        {
            try { Move(aside, place); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Only <paramref name="dacl"/>'s permissions (protected: nothing from the folder).</summary>
    public void SetDacl(string name, string dacl)
    {
        using var handle = OpenFile(name, WriteDac | ReadControl | ReadAttributes | Synchronize, NonDirectory);
        Plain(handle, name);
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(dacl, 1, out var sd, out _)) throw new Win32Exception();
        try
        {
            if (!GetSecurityDescriptorDacl(sd, out _, out var list, out _)) throw new Win32Exception();
            var error = SetSecurityInfo(handle, 1 /* file */, 0x4 | 0x80000000 /* DACL, protected */, 0, 0, list, 0);
            if (error != 0) throw Failure(error, name);
        }
        finally { LocalFree(sd); }
    }

    /// <summary>Back to what the folder gives it, as a file put there would have.</summary>
    public void Inherit(string name)
    {
        using var handle = OpenFile(name, WriteDac | ReadControl | ReadAttributes | Synchronize, NonDirectory);
        Plain(handle, name);
        var empty = new byte[8];
        if (!InitializeAcl(empty, empty.Length, 2)) throw new Win32Exception();
        var error = SetSecurityInfo(handle, 1, 0x4 | 0x20000000 /* DACL, unprotected */, 0, 0, empty, 0);
        if (error != 0) throw Failure(error, name);
    }

    /// <summary>The names in the folder that start with <paramref name="prefix"/> (case aside).</summary>
    public List<string> Names(string prefix)
    {
        var found = new List<string>();
        var buffer = new byte[64 * 1024];
        for (var first = true; ; first = false)
        {
            // FileFullDirectoryRestartInfo the first time, then FileFullDirectoryInfo.
            if (!GetFileInformationByHandleEx(_handle, first ? 15 : 14, buffer, buffer.Length))
            {
                var error = Marshal.GetLastWin32Error();
                if (error == 18 /* ERROR_NO_MORE_FILES */) return found;
                throw Failure(error, Path);
            }
            for (var at = 0; ; )
            {
                var next = BitConverter.ToInt32(buffer, at);
                var length = BitConverter.ToInt32(buffer, at + 60);
                var name = System.Text.Encoding.Unicode.GetString(buffer, at + 68, length);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) found.Add(name);
                if (next == 0) break;
                at += next;
            }
        }
    }

    public void Dispose() => _handle.Dispose();

    // ------------------------------------------------------------ underneath

    /// <summary>A name in this folder: one part, nothing that could reach another file or a file's hidden stream.</summary>
    private static void CheckName(string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(['\\', '/', ':', '\0']) >= 0)
            throw new ArgumentException($"Not a name in a folder: {name}");
    }

    private SafeFileHandle OpenFile(string name, uint access, uint options)
    {
        var status = Open(name, access, 1, options, out var handle);
        if (status >= 0) return handle;
        handle.Dispose();
        throw Failure(status, name);
    }

    /// <summary>
    /// NtCreateFile on <paramref name="name"/> in this folder, never following a link: a link is opened as
    /// itself (FILE_OPEN_REPARSE_POINT), and nothing on the way is reparsed (OBJ_DONT_REPARSE).
    /// </summary>
    private unsafe int Open(string name, uint access, uint disposition, uint options, out SafeFileHandle handle, nint descriptor = 0)
    {
        CheckName(name);
        fixed (char* text = name)
        {
            var unicode = new UnicodeString { Length = (ushort)(name.Length * 2), MaximumLength = (ushort)(name.Length * 2), Buffer = (nint)text };
            var attributes = new ObjectAttributes
            {
                Length = sizeof(ObjectAttributes),
                RootDirectory = _handle.DangerousGetHandle(),
                ObjectName = (nint)(&unicode),
                Attributes = 0x40 /* OBJ_CASE_INSENSITIVE */ | 0x1000 /* OBJ_DONT_REPARSE */,
                SecurityDescriptor = descriptor,
            };
            return NtCreateFile(out handle, access, ref attributes, out _, 0, 0x80 /* normal */, ShareAll, disposition,
                options | 0x20 /* FILE_SYNCHRONOUS_IO_NONALERT */ | 0x200000 /* FILE_OPEN_REPARSE_POINT */, 0, 0);
        }
    }

    /// <summary>A real file with one name: not a link, nor a hard link that may be another file's.</summary>
    private static void Plain(SafeFileHandle handle, string name)
    {
        var (attributes, _) = AttributesOf(handle);
        if ((attributes & ReparsePoint) != 0) throw new RedirectedException(name);
        if (LinksOf(handle, name) != 1) throw new RedirectedException(name, "has other names (a hard link)");
    }

    private static uint LinksOf(SafeFileHandle handle, string name)
    {
        var standard = new byte[24]; // FILE_STANDARD_INFO: allocation, end of file, NumberOfLinks, DeletePending, Directory
        if (!GetFileInformationByHandleEx(handle, 1 /* FileStandardInfo */, standard, standard.Length)) throw Failure(Marshal.GetLastWin32Error(), name);
        return BitConverter.ToUInt32(standard, 16);
    }

    private static (uint Attributes, uint Tag) AttributesOf(SafeFileHandle handle)
    {
        var info = new byte[8]; // FILE_ATTRIBUTE_TAG_INFO
        if (!GetFileInformationByHandleEx(handle, 9 /* FileAttributeTagInfo */, info, info.Length)) throw Failure(Marshal.GetLastWin32Error(), "");
        return (BitConverter.ToUInt32(info, 0), BitConverter.ToUInt32(info, 4));
    }

    private static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[32768];
        var length = GetFinalPathNameByHandleW(handle, buffer, buffer.Length, 0 /* FILE_NAME_NORMALIZED | VOLUME_NAME_DOS */);
        if (length == 0 || length >= buffer.Length) throw Failure(Marshal.GetLastWin32Error(), "");
        return new string(buffer, 0, (int)length);
    }

    /// <summary>Windows' real path (<c>\\?\C:\…</c>) is the one expected; never a share's.</summary>
    internal static bool SamePath(string final, string expected)
    {
        if (!final.StartsWith(@"\\?\", StringComparison.Ordinal) || final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return false;
        return string.Equals(final[4..].TrimEnd('\\'), expected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    private static bool Missing(int status) => (uint)status is 0xC0000034 /* OBJECT_NAME_NOT_FOUND */ or 0xC000003A /* OBJECT_PATH_NOT_FOUND */;

    /// <summary>An NTSTATUS (negative) or a Win32 error, as the exception .NET's own file calls would throw.</summary>
    private static Exception Failure(int code, string name)
    {
        if ((uint)code == 0xC000050B /* STATUS_REPARSE_POINT_ENCOUNTERED */) return new RedirectedException(name);
        var error = code < 0 ? RtlNtStatusToDosError(code) : code;
        var message = $"{new Win32Exception(error).Message} ({name})";
        return error switch
        {
            2 or 3 => new FileNotFoundException(message),
            5 => new UnauthorizedAccessException(message),
            _ => new IOException(message, unchecked((int)0x80070000) | error),
        };
    }

    private const uint ListDirectory = 0x1, Traverse = 0x20, ReadAttributes = 0x80, DeleteAccess = 0x10000, ReadControl = 0x20000, WriteDac = 0x40000,
        Synchronize = 0x100000, GenericRead = 0x80000000, GenericWrite = 0x40000000, ShareAll = 0x7, NonDirectory = 0x40;
    private const uint ReparsePoint = 0x400, Directory = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length, MaximumLength;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public nint RootDirectory, ObjectName;
        public uint Attributes;
        public nint SecurityDescriptor, SecurityQualityOfService;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("ntdll.dll")] private static extern int NtCreateFile(out SafeFileHandle handle, uint access, ref ObjectAttributes attributes, out IoStatus status, nint allocation, uint fileAttributes, uint share, uint disposition, uint options, nint ea, uint eaLength);
    [DllImport("ntdll.dll")] private static extern int NtSetInformationFile(SafeFileHandle handle, out IoStatus status, nint info, int length, int kind);
    [DllImport("ntdll.dll")] private static extern int RtlNtStatusToDosError(int status);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, byte[] info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref int info, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] path, int size, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, int revision, out nint descriptor, out int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetSecurityDescriptorDacl(nint descriptor, out bool present, out nint dacl, out bool defaulted);
    [DllImport("advapi32.dll")] private static extern int SetSecurityInfo(SafeFileHandle handle, int type, uint what, nint owner, nint group, nint dacl, nint sacl);
    [DllImport("advapi32.dll")] private static extern int SetSecurityInfo(SafeFileHandle handle, int type, uint what, nint owner, nint group, byte[] dacl, nint sacl);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool InitializeAcl(byte[] acl, int size, int revision);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatus
    {
        public nint Status, Information;
    }
}

/// <summary>A program's folder, or a name in it, that's a link or reached through one: the guard does nothing there.</summary>
internal sealed class RedirectedException(string name, string what = "is a link, or is reached through one") : IOException($"{name} {what}: Magic dungeons does nothing there");
