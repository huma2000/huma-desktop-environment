using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Huma.DungeonGuard;

/// <summary>Launchers that look like the program whose place they take: its icon, its version's texts, and whether it's a console program.</summary>
internal static class Launchers
{
    private const string Mark = "MAGIC-DUNGEONS-LAUNCHER";

    /// <summary>A launcher has the mark in its last bytes.</summary>
    public static bool IsOne(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return IsOne(file);
    }

    public static bool IsOne(Stream file)
    {
        if (file.Length < Mark.Length) return false;
        file.Seek(-Mark.Length, SeekOrigin.End);
        var end = new byte[Mark.Length];
        file.ReadExactly(end);
        return Encoding.ASCII.GetString(end) == Mark;
    }

    /// <summary>
    /// A launcher made from <paramref name="template"/> at <paramref name="to"/>, looking like <paramref name="like"/>
    /// (null: plain). Both in the guard's own store: the program is copied there first, never read where it is.
    /// </summary>
    public static void Make(string template, string? like, string to)
    {
        var fresh = to + "-new";
        try
        {
            Build(template, like, fresh);
        }
        catch (Exception ex) when (like is not null && ex is not OutOfMemoryException)
        {
            // Its icon and name are only for looks: a program whose resources or header can't be read
            // (broken, or made to break readers) gets a plain launcher, which still guards it.
            Build(template, null, fresh);
        }
        File.Move(fresh, to, overwrite: true);
    }

    private static void Build(string template, string? like, string fresh)
    {
        File.Copy(template, fresh, overwrite: true);
        if (like is not null) Dress(fresh, like);
        using (var file = new FileStream(fresh, FileMode.Open, FileAccess.ReadWrite))
        {
            if (like is not null)
            {
                using var other = new FileStream(like, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                other.Position = SubsystemAt(other);
                int low = other.ReadByte(), high = other.ReadByte();
                if (low is 2 or 3 && high == 0) // a window's program or a console's: anything else isn't a program's to copy
                {
                    file.Position = SubsystemAt(file);
                    file.WriteByte((byte)low);
                    file.WriteByte((byte)high);
                }
            }
            file.Seek(0, SeekOrigin.End);
            file.Write(Encoding.ASCII.GetBytes(Mark));
            file.Flush(flushToDisk: true);
        }
    }

    private static long SubsystemAt(FileStream exe)
    {
        var four = new byte[4];
        exe.Position = 0x3C;
        exe.ReadExactly(four);
        var at = (long)BitConverter.ToUInt32(four) + 4 + 20 + 68;
        return at + 2 <= exe.Length ? at : exe.Length; // past its end: read as nothing

    }

    private static void Dress(string launcher, string like)
    {
        var module = LoadLibraryEx(like, 0, 0x2 | 0x20); // as data: nothing of it runs
        if (module == 0) return;
        try
        {
            var found = new List<(nint Type, nint Name, ushort Language, byte[] Data)>();
            void Take(nint type, nint name) => EnumResourceLanguages(module, type, name, (_, _, _, language, _) =>
            {
                var at = FindResourceEx(module, type, name, language);
                var data = new byte[SizeofResource(module, at)];
                Marshal.Copy(LockResource(LoadResource(module, at)), data, 0, data.Length);
                found.Add((type, name, language, data));
                return true;
            }, 0);

            nint group = 0;
            EnumResourceNames(module, 14, (_, _, name, _) => // the first: what Explorer shows
            {
                group = name > 0xFFFF ? Marshal.StringToHGlobalUni(Marshal.PtrToStringUni(name)) : name;
                return false;
            }, 0);
            if (group != 0) Take(14, group);
            if (found.Count > 0) foreach (var icon in IconsOf(found[0].Data)) Take(3, icon);
            Take(16, 1); // its version's texts: Task Manager's name for it
            var update = BeginUpdateResource(launcher, false);
            if (update == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            var done = false;
            try
            {
                if (found.Any(f => f.Type == 16)) UpdateResource(update, 16, 1, 0, null, 0); // its own, which would win over one in a language
                foreach (var (type, name, language, data) in found) UpdateResource(update, type, name, language, data, data.Length);
                done = true;
            }
            finally
            {
                if (!done) EndUpdateResource(update, true); // half made: thrown away, the copy left as it was
            }
            if (!EndUpdateResource(update, false)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    /// <summary>
    /// The icon ids an icon group names: its count at 4, then 14-byte entries from 6, each with its id at 12.
    /// Entries past the data's end are left out, so a group that lies about its count can't read past it.
    /// </summary>
    internal static IEnumerable<ushort> IconsOf(byte[] group)
    {
        if (group.Length < 6) yield break;
        var count = BitConverter.ToUInt16(group, 4);
        for (var i = 0; i < count && 6 + (i + 1) * 14 <= group.Length; i++) yield return BitConverter.ToUInt16(group, 6 + i * 14 + 12);
    }

    private delegate bool NameFound(nint module, nint type, nint name, nint more);
    private delegate bool LanguageFound(nint module, nint type, nint name, ushort language, nint more);
    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode)] private static extern nint LoadLibraryEx(string path, nint none, uint flags);
    [DllImport("kernel32.dll")] private static extern bool FreeLibrary(nint module);
    [DllImport("kernel32.dll", EntryPoint = "EnumResourceNamesW")] private static extern bool EnumResourceNames(nint module, nint type, NameFound found, nint more);
    [DllImport("kernel32.dll", EntryPoint = "EnumResourceLanguagesW")] private static extern bool EnumResourceLanguages(nint module, nint type, nint name, LanguageFound found, nint more);
    [DllImport("kernel32.dll", EntryPoint = "FindResourceExW")] private static extern nint FindResourceEx(nint module, nint type, nint name, ushort language);
    [DllImport("kernel32.dll")] private static extern int SizeofResource(nint module, nint resource);
    [DllImport("kernel32.dll")] private static extern nint LoadResource(nint module, nint resource);
    [DllImport("kernel32.dll")] private static extern nint LockResource(nint resource);
    [DllImport("kernel32.dll", EntryPoint = "BeginUpdateResourceW", CharSet = CharSet.Unicode)] private static extern nint BeginUpdateResource(string path, bool clear);
    [DllImport("kernel32.dll", EntryPoint = "UpdateResourceW")] private static extern bool UpdateResource(nint update, nint type, nint name, ushort language, byte[]? data, int size);
    [DllImport("kernel32.dll", EntryPoint = "EndUpdateResourceW", SetLastError = true)] private static extern bool EndUpdateResource(nint update, bool discard);
}
