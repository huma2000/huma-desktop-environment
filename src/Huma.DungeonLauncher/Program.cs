using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using P = Huma.Core.DungeonProtocol;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Huma.DungeonLauncher;

/// <summary>
/// Stands where a locked program was. Asks the guard to open it (the guard checks that this really is
/// that program's launcher), passes on what HDE's prompt answers, starts the program suspended, lets
/// the guard take it in, and waits for it: what started the launcher gets the program's exit code.
/// </summary>
internal static class Program
{
    private const int Cancelled = 1223, Refused = 5, Broken = 1;

    private static int Main()
    {
        SetDefaultDllDirectories(0x800 /* LOAD_LIBRARY_SEARCH_SYSTEM32 */);
        var me = Environment.ProcessPath!;
        try
        {
            using var pipe = P.Connect();
            P.Write(pipe, P.Run, me);
            if (P.Read(pipe) is not (P.Ask, _) and var answer) return Say(answer is (P.No, [var why]) ? why : "Magic dungeons didn't answer.", Refused);

            var hde = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(P.InstalledGuard()!))!, P.Hde);
            string? again = null;
            while (true)
            {
                if (Prompt(hde, me, again) is not { } secret) return Cancelled;
                pipe.Write(System.Text.Encoding.UTF8.GetBytes(secret + "\n"));
                switch (P.Read(pipe))
                {
                    case (P.Ok, _):
                        return Start(pipe, me);
                    case (P.Wrong, [var wait]):
                        again = wait;
                        continue;
                    case (P.No, [var why]):
                        return Say(why, Refused);
                    default:
                        return Say("Magic dungeons stopped answering.", Broken);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
            return Say("This program is locked, and Magic dungeons couldn't open it.\n\n" + ex.Message, Broken);
        }
    }

    /// <summary>HDE's prompt: one line, a secret request for the guard; null if the user gave up.</summary>
    private static string? Prompt(string hde, string program, string? again)
    {
        var start = new ProcessStartInfo(hde) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        start.ArgumentList.Add(P.AskOption);
        start.ArgumentList.Add(program);
        if (again is not null)
        {
            start.ArgumentList.Add(P.AgainOption);
            start.ArgumentList.Add(again);
        }
        AllowSetForegroundWindow(-1 /* ASFW_ANY */); // the user just started the program: the prompt may come to the front
        using var prompt = Process.Start(start)!;
        var line = prompt.StandardOutput.ReadLine();
        prompt.WaitForExit();
        // Only a secret, on one line: whatever else is ignored.
        return prompt.ExitCode == 0 && P.Parse(line) is (P.Secret, [_, _]) ? line : null;
    }

    /// <summary>The program, as whoever started the launcher wanted it (its arguments, streams, window, folder), let in by the guard first.</summary>
    private static int Start(Stream pipe, string program)
    {
        var startup = new Startup();
        GetStartupInfoW(ref startup);
        startup.Reserved = startup.Reserved2 = 0;
        startup.Reserved2Size = 0;
        var line = $"\"{program}\" {Tail(Marshal.PtrToStringUni(GetCommandLineW())!)}\0".ToCharArray();
        if (!CreateProcessW(program, line, 0, 0, true, 0x4 /* suspended */, 0, null, ref startup, out var made)) throw new Win32Exception();
        try
        {
            P.Write(pipe, P.Started, made.Id.ToString());
            if (P.Read(pipe) is not (P.Ok, _))
            {
                TerminateProcess(made.Process, Refused);
                return Say("Magic dungeons didn't let the program in.", Refused);
            }
            ResumeThread(made.Thread);
            WaitForSingleObject(made.Process, 0xFFFFFFFF);
            GetExitCodeProcess(made.Process, out var code);
            return unchecked((int)code);
        }
        finally
        {
            CloseHandle(made.Thread);
            CloseHandle(made.Process);
        }
    }

    /// <summary>What follows the program's name in a command line, untouched.</summary>
    private static string Tail(string line)
    {
        var i = 0;
        for (var quoted = false; i < line.Length && (quoted || line[i] is not (' ' or '\t')); i++)
            if (line[i] == '"') quoted = !quoted;
        return line[i..].TrimStart();
    }

    /// <summary>To the error output when there is one (a console program, a script), else in a message.</summary>
    private static int Say(string what, int code)
    {
        var error = GetStdHandle(-12);
        if (error is 0 or -1 || !WriteFile(error, System.Text.Encoding.UTF8.GetBytes("Magic dungeons: " + what + "\r\n"), out _)) MessageBoxW(0, what, "Magic dungeons", 0x10);
        return code;
    }

    private static bool WriteFile(nint handle, byte[] bytes, out int written) => WriteFile(handle, bytes, bytes.Length, out written, 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public int Id, ThreadId;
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

    [DllImport("kernel32.dll")] private static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll")] private static extern nint GetCommandLineW();
    [DllImport("kernel32.dll")] private static extern void GetStartupInfoW(ref Startup info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessW(string program, char[] line, nint a, nint b, bool inherit, uint flags, nint environment, string? folder, ref Startup startup, out ProcessInfo made);
    [DllImport("kernel32.dll")] private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
    [DllImport("kernel32.dll")] private static extern bool WriteFile(nint handle, byte[] bytes, int size, out int written, nint overlapped);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint owner, string text, string title, uint type);
}
