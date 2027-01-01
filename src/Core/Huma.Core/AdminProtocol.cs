using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Huma.Core;

/// <summary>
/// What HDE and its administrator helper (src/Huma.AdminHelper) both need to know: the helper's
/// jobs, the pipe between them, and how each checks who the other is. Compiled into both.
/// </summary>
internal static class AdminProtocol
{
    /// <summary>The helper, in a folder of its own next to Huma.exe.</summary>
    public const string Folder = "AdminHelper", Program = "Huma.AdminHelper.exe", Hde = "Huma.exe";

    /// <summary>
    /// The jobs, each a start of its own with its own question from Windows: agreeing to one never
    /// allows another. Windows run as administrator (for the session); the Command Palette
    /// extension's certificate trusted; and those certificates removed (by the installer). Magic
    /// dungeons' guard made a service, or the service removed (only once nothing is locked): these
    /// two take nothing from HDE, so they need no pipe.
    /// </summary>
    public const string Windows = "windows", Trust = "trust", Forget = "forget", DungeonsOn = "dungeons-on", DungeonsOff = "dungeons-off", DungeonsKeep = "dungeons-keep";

    public const string PipePrefix = "HUMA-admin-";

    /// <summary>The longest line read from the pipe (a certificate is some 1,100 characters).</summary>
    public const int LongestLine = 8192;

    /// <summary>What the helper ends with.</summary>
    public const int Done = 0, BadArguments = 1, NotHde = 2, Refused = 3, Failed = 4;

    /// <summary>Must be the extension package's Publisher (src/Huma.CommandPalette/Package/AppxManifest.xml).</summary>
    public const string CertificateSubject = "CN=HUMA";

    /// <summary>How HDE's certificates are told apart in the store.</summary>
    public const string CertificateName = "HUMA Desktop Environment - Command Palette extension";

    public const string CodeSigning = "1.3.6.1.5.5.7.3.3";

    /// <summary>Whether a process runs as administrator; null if it can't be told.</summary>
    public static bool? Elevated(uint pid)
    {
        var process = OpenProcess(QueryLimited, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return null;
            try
            {
                return GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, sizeof(int), out _) ? elevated != 0 : null;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The program a process runs, as Windows has it (not as the process tells it); null if it can't be told.</summary>
    public static string? PathOf(uint pid)
    {
        var process = OpenProcess(QueryLimited, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new char[32768];
            var length = path.Length;
            return QueryFullProcessImageName(process, 0, path, ref length) ? new string(path, 0, length) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private const uint QueryLimited = 0x1000; // PROCESS_QUERY_LIMITED_INFORMATION

    [DllImport("kernel32.dll")] public static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll")] public static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] path, ref int length);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int returned);
}
