using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Huma.Core;

/// <summary>
/// Starts Explorer or opens an item. The Process objects Process.Start returns hold a handle to the
/// new process until they're collected; Jardines never needs them, so they're released at once.
/// </summary>
public static class Launch
{
    /// <summary>explorer.exe (by full path) with these arguments. Quote paths: Explorer splits its arguments at commas and spaces.</summary>
    public static void Explorer(string arguments)
    {
        using var _ = Process.Start(DesktopPaths.Explorer, arguments);
    }

    /// <summary>Opens a file, folder or shell item the way double-clicking it in Explorer would.</summary>
    public static void Open(string path)
    {
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>Opens it as administrator: Windows asks first. Throws Win32Exception 1223 if the user says no.</summary>
    public static void OpenElevated(string path)
    {
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });
    }

    /// <summary>
    /// Opens a shell item by its item ID (as <see cref="Native.InstalledApps.ReadFolderAsync"/>
    /// gives it: a setting, a Control Panel page), as Explorer does.
    /// </summary>
    public static void OpenItem(byte[] idList)
    {
        var pidl = Marshal.AllocCoTaskMem(idList.Length);
        try
        {
            Marshal.Copy(idList, 0, pidl, idList.Length);
            var info = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
                fMask = SEE_MASK_INVOKEIDLIST,
                lpIDList = pidl,
                nShow = 1, // SW_SHOWNORMAL
            };
            if (!ShellExecuteEx(ref info)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    private const uint SEE_MASK_INVOKEIDLIST = 0x0000000C;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb, lpFile, lpParameters, lpDirectory;
        public int nShow;
        public IntPtr hInstApp, lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon, hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);
}
