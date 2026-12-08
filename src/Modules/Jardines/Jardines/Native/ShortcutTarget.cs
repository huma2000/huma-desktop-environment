using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using static Huma.Core.Native.NativeMethods;

namespace Jardines.Native;

/// <summary>
/// What a shortcut points to: the program or file of a .lnk (with its arguments), or the address of
/// an internet shortcut (.url, .website). Rules match on it, e.g. every "steam://" game.
/// </summary>
internal static class ShortcutTarget
{
    /// <summary>Internet shortcuts are a few lines; anything bigger isn't one.</summary>
    private const long MaxUrlFileBytes = 64 * 1024;

    public static bool IsShortcut(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".lnk" or ".url" or ".website";

    /// <summary>The target, or null if it isn't a shortcut or can't be read.</summary>
    public static string? Read(string path)
    {
        try
        {
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".lnk" => ReadLink(path),
                ".url" or ".website" => ReadUrl(path),
                _ => null,
            };
        }
        catch (Exception)
        {
            return null; // broken, locked or not really a shortcut: no target
        }
    }

    /// <summary>The URL= line of the [InternetShortcut] section.</summary>
    internal static string? ParseUrlFile(IEnumerable<string> lines)
    {
        var inSection = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inSection = string.Equals(line, "[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (inSection && line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
            {
                var url = line[4..].Trim();
                return url.Length > 0 ? url : null;
            }
        }
        return null;
    }

    private static string? ReadUrl(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaxUrlFileBytes) return null;
        return ParseUrlFile(File.ReadLines(path));
    }

    private static string? ReadLink(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0 /* STGM_READ */);
            var buffer = new StringBuilder(1024);
            string? target = null;
            if (link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */) == 0 && buffer.Length > 0)
                target = Environment.ExpandEnvironmentVariables(buffer.ToString());
            else if (link.GetIDList(out var pidl) == 0 && pidl != IntPtr.Zero)
            {
                // Shortcuts to shell items (apps, Control Panel pages) have no file path.
                try
                {
                    if (SHGetNameFromIDList(pidl, SIGDN_DESKTOPABSOLUTEPARSING, out var name) == 0)
                    {
                        target = Marshal.PtrToStringUni(name);
                        Marshal.FreeCoTaskMem(name);
                    }
                }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
            if (target is null) return null;

            buffer.Clear();
            if (link.GetArguments(buffer, buffer.Capacity) == 0 && buffer.Length > 0) target += " " + buffer;
            return target;
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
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

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid clsid);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    }
}
