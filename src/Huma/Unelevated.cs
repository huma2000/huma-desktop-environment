using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Huma;

/// <summary>
/// HDE never runs as administrator when it can do without: its settings, its pipes and its tray
/// window answer to every program of the user, so an HDE run as administrator would let any of them
/// act as one. Started that way ("Run as administrator", or from a program that was), it starts again
/// with the user's ordinary rights, taken from Explorer. Windows of programs run as administrator have
/// a small helper of their own (<see cref="AdminWindows"/>). With UAC off (or the built-in
/// Administrator) there are no ordinary rights to go back to: HDE runs as it is.
/// </summary>
internal static class Unelevated
{
    /// <summary>What to do about the rights HDE was started with.</summary>
    public enum Step { Run, StartAgain, Refuse }

    /// <param name="elevationType">This process' TOKEN_ELEVATION_TYPE: 2 is "full", an administrator who also has ordinary rights.</param>
    /// <param name="shellElevated">Whether the shell runs as administrator; null: there's none to ask.</param>
    public static Step Decide(int elevationType, bool? shellElevated) =>
        elevationType != 2 ? Step.Run : shellElevated == false ? Step.StartAgain : Step.Refuse;

    /// <summary>True: go on. False: this process must end (HDE was started again, or the user was told why not).</summary>
    public static bool Ensure(string[] args)
    {
        var type = ElevationType(GetCurrentProcess());
        if (type != 2) return true;
        var shell = ShellProcess();
        try
        {
            bool? shellElevated = shell == IntPtr.Zero ? null : ElevationType(shell) is 2 or 0;
            if (Decide(type, shellElevated) == Step.StartAgain && StartAs(shell, args)) return false;
        }
        finally
        {
            if (shell != IntPtr.Zero) CloseHandle(shell);
        }
        _ = MessageBox(IntPtr.Zero, Loc.Get("HumaNotAsAdmin"), "HDE", 0x40 /* MB_ICONINFORMATION */);
        return false;
    }

    /// <summary>A command line Windows splits back into exactly these arguments.</summary>
    internal static string CommandLine(string exe, IEnumerable<string> args)
    {
        var line = new StringBuilder("\"" + exe + "\"");
        foreach (var arg in args)
        {
            line.Append(" \"");
            var slashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                line.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            line.Append('\\', slashes * 2).Append('"');
        }
        return line.ToString();
    }

    private static IntPtr ShellProcess()
    {
        var window = GetShellWindow();
        if (window == IntPtr.Zero) return IntPtr.Zero;
        GetWindowThreadProcessId(window, out var pid);
        return OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
    }

    /// <summary>1: no split rights (UAC off, or not an administrator), 2: run as administrator, 3: an administrator's ordinary rights; 0: can't be told.</summary>
    internal static int ElevationType(IntPtr process)
    {
        if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return 0;
        try { return GetTokenInformation(token, 18 /* TokenElevationType */, out var type, sizeof(int), out _) ? type : 0; }
        finally { CloseHandle(token); }
    }

    private static bool StartAs(IntPtr shell, string[] args)
    {
        if (Environment.ProcessPath is not { } exe) return false;
        IntPtr token = IntPtr.Zero, copy = IntPtr.Zero;
        try
        {
            const uint access = 0x1 | 0x2 | 0x8 | 0x80 | 0x100; // assign primary, duplicate, query, adjust default, adjust session
            if (!OpenProcessToken(shell, 0x2 /* TOKEN_DUPLICATE */, out token)
                || !DuplicateTokenEx(token, access, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out copy))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (!CreateProcessWithTokenW(copy, 0, exe, new StringBuilder(CommandLine(exe, args)), 0, IntPtr.Zero, AppContext.BaseDirectory, ref startup, out var started))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(started.hThread);
            CloseHandle(started.hProcess);
            return true;
        }
        catch (Win32Exception)
        {
            return false; // not logged: this process is run as administrator, and the log's folder isn't protected
        }
        finally
        {
            if (copy != IntPtr.Zero) CloseHandle(copy);
            if (token != IntPtr.Zero) CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBox(IntPtr owner, string text, string title, uint type);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int returned);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int level, int type, out IntPtr copy);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logon, string application, StringBuilder commandLine, uint flags, IntPtr environment, string folder, ref STARTUPINFO startup, out PROCESS_INFORMATION started);
}
