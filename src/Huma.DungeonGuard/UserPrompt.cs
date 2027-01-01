using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// HDE's prompt, started by the guard for a start it's holding (the program was already open): as the
/// user who started it, in their session and on their desktop, with their environment. Its answer is
/// one line on its output. Nothing is asked of a start with no desktop to ask on (a service's).
/// Also HDE's hider, when Windows locks a session with a locked program open in it.
/// </summary>
internal static class UserPrompt
{
    /// <summary>How long the user has to answer.</summary>
    public static TimeSpan Limit = TimeSpan.FromMinutes(3);

    private static readonly object Making = new();

    /// <summary>Huma.exe, beside the guard's folder.</summary>
    private static string Hde => Path.Combine(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('\\'))!, P.Hde);

    /// <summary>The prompt's line, or null: no answer, given up, no desktop, or no prompt.</summary>
    public static string? Ask(nint process, string program, string? again)
    {
        if (!File.Exists(Hde)) return null;
        if (!OpenProcessToken(process, 0x2 | 0x8 /* duplicate, query */, out var token)) return null;
        nint primary = 0, environment = 0, read = 0, write = 0, desktop = Marshal.StringToHGlobalUni(@"winsta0\default");
        try
        {
            if (!DuplicateTokenEx(token, 0x02000000 /* MAXIMUM_ALLOWED */, 0, 2 /* impersonation */, 1 /* primary */, out primary)) return null;
            if (!GetTokenInformation(primary, 12 /* TokenSessionId */, out var session, 4, out _) || session == 0) return null;
            if (!CreateEnvironmentBlock(out environment, primary, false)) environment = 0;
            var plain = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>() };
            if (!CreatePipe(out read, out write, ref plain, 0)) return null;

            var startup = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = desktop, Flags = 0x100 /* STARTF_USESTDHANDLES */, Out = write, Error = write };
            var line = ($"\"{Hde}\" {P.AskOption} \"{program}\"" + (again is null ? "" : $" {P.AgainOption} {again}") + "\0").ToCharArray(); // Windows may write in it
            ProcessInfo made;
            // Everything inheritable goes to a new process, so only this prompt's end may be, and only
            // while its prompt is made: two users' prompts made at once never get each other's answers.
            lock (Making)
            {
                SetHandleInformation(write, 0x1 /* HANDLE_FLAG_INHERIT */, 0x1);
                if (!CreateProcessAsUserW(primary, Hde, line, 0, 0, true, 0x400 /* CREATE_UNICODE_ENVIRONMENT */, environment, Path.GetDirectoryName(Hde), ref startup, out made))
                {
                    var error = new Win32Exception();
                    CloseHandle(write);
                    write = 0;
                    throw error;
                }
                CloseHandle(write);
                write = 0;
            }
            CloseHandle(made.Thread);
            try
            {
                using var output = new FileStream(new SafeFileHandle(read, ownsHandle: true), FileAccess.Read);
                read = 0;
                var answer = Task.Run(() => P.Read(output));
                if (!answer.Wait(Limit))
                {
                    TerminateProcess(made.Process, 1);
                    return null;
                }
                WaitForSingleObject(made.Process, 5000);
                return GetExitCodeProcess(made.Process, out var code) && code == 0 && answer.Result is { } parsed
                    ? P.Line(parsed.Verb, parsed.Fields).TrimEnd('\n') : null;
            }
            finally { CloseHandle(made.Process); }
        }
        finally
        {
            foreach (var handle in new[] { token, primary, read, write }) if (handle != 0) CloseHandle(handle);
            if (environment != 0) DestroyEnvironmentBlock(environment);
            Marshal.FreeHGlobal(desktop);
        }
    }

    /// <summary>
    /// HDE's hider (<c>Huma.exe --dungeon-hide</c>) in a Windows session, as the user signed in there:
    /// its process handle, or 0 (no one signed in, or no HDE).
    /// </summary>
    public static nint Hide(int windowsSession)
    {
        if (!File.Exists(Hde) || windowsSession == 0) return 0;
        if (!WTSQueryUserToken(windowsSession, out var token)) return 0;
        nint environment = 0, desktop = Marshal.StringToHGlobalUni(@"winsta0\default");
        try
        {
            if (!CreateEnvironmentBlock(out environment, token, false)) environment = 0;
            var startup = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = desktop };
            var line = $"\"{Hde}\" {P.HideOption}\0".ToCharArray();
            if (!CreateProcessAsUserW(token, Hde, line, 0, 0, false, 0x400 /* CREATE_UNICODE_ENVIRONMENT */, environment, Path.GetDirectoryName(Hde), ref startup, out var made))
                return 0;
            CloseHandle(made.Thread);
            return made.Process;
        }
        finally
        {
            CloseHandle(token);
            if (environment != 0) DestroyEnvironmentBlock(environment);
            Marshal.FreeHGlobal(desktop);
        }
    }

    [DllImport("wtsapi32.dll")] private static extern bool WTSQueryUserToken(int session, out nint token);

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int Inherit;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Startup
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2Size;
        public nint Reserved2, In, Out, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public int Id, ThreadId;
    }

    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool DuplicateTokenEx(nint token, uint access, nint attributes, int level, int type, out nint duplicate);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);
    [DllImport("userenv.dll")] private static extern bool CreateEnvironmentBlock(out nint environment, nint token, bool inherit);
    [DllImport("userenv.dll")] private static extern bool DestroyEnvironmentBlock(nint environment);
    [DllImport("kernel32.dll")] private static extern bool CreatePipe(out nint read, out nint write, ref SecurityAttributes attributes, int size);
    [DllImport("kernel32.dll")] private static extern bool SetHandleInformation(nint handle, uint mask, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessAsUserW(nint token, string program, char[] line, nint a, nint b, bool inherit, uint flags, nint environment, string? folder, ref Startup startup, out ProcessInfo made);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
