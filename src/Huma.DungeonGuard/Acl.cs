using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Huma.DungeonGuard;

/// <summary>Who may do what with a file or folder, written as Windows' SDDL.</summary>
internal static class Acl
{
    /// <summary>Read and run, nothing else (FILE_GENERIC_READ | FILE_EXECUTE).</summary>
    public const string ReadAndRun = "0x1200a9";

    /// <summary>Who the guard runs as: SYSTEM (the tests', whoever runs them).</summary>
    public static string Guard = "SY";

    /// <summary>The guard and administrators only: never readable by users, even where they could write.</summary>
    public static string GuardOnly => $"D:P(A;;FA;;;{Guard})(A;;FA;;;BA)";

    /// <summary>
    /// An open program: the guard and administrators as always, and only the users who gave the
    /// password may read and run it. So nobody else can copy it, or link to it, while it's decrypted.
    /// </summary>
    public static string OpenProgram(IEnumerable<string> users) =>
        GuardOnly + string.Concat(users.Select(sid => $"(A;;{ReadAndRun};;;{sid})"));

    /// <summary>Only <paramref name="dacl"/> (protected: nothing from the folder above).</summary>
    public static void Set(string path, string dacl)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(dacl, 1, out var descriptor, out _)) throw new Win32Exception();
        try
        {
            if (!GetSecurityDescriptorDacl(descriptor, out _, out var list, out _)) throw new Win32Exception();
            var error = SetNamedSecurityInfoW(path, 1 /* file */, 0x4 | 0x80000000 /* DACL, protected */, 0, 0, list, 0);
            if (error != 0) throw new Win32Exception(error);
        }
        finally { LocalFree(descriptor); }
    }

    /// <summary>Back to what the folder gives it, as a file put there would have.</summary>
    public static void Inherit(string path)
    {
        var empty = new byte[8];
        if (!InitializeAcl(empty, empty.Length, 2)) throw new Win32Exception();
        var error = SetNamedSecurityInfoW(path, 1, 0x4 | 0x20000000 /* DACL, unprotected */, 0, 0, empty, 0);
        if (error != 0) throw new Win32Exception(error);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, int revision, out nint descriptor, out int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetSecurityDescriptorDacl(nint descriptor, out bool present, out nint dacl, out bool defaulted);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int SetNamedSecurityInfoW(string path, int type, uint what, nint owner, nint group, nint dacl, nint sacl);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int SetNamedSecurityInfoW(string path, int type, uint what, nint owner, nint group, byte[] dacl, nint sacl);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool InitializeAcl(byte[] acl, int size, int revision);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
