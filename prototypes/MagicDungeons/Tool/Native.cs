using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Dungeons;

internal static class Native
{
    /// <summary>Puts <paramref name="with"/> in <paramref name="place"/> and what was there in <paramref name="aside"/>; works while what was there runs.</summary>
    public static void Swap(string place, string with, string aside)
    {
        if (ReplaceFile(place, with, aside, 0x2 /* REPLACEFILE_IGNORE_MERGE_ERRORS */, 0, 0)) return;
        var error = Marshal.GetLastWin32Error();
        throw new Win32Exception(error, $"Couldn't put {with} in its place: {new Win32Exception(error).Message}");
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessInfo
    {
        public nint Process, Thread;
        public int Id, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Startup
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2Size;
        public nint Reserved2, In, Out, Error;
    }

    [DllImport("kernel32.dll", EntryPoint = "ReplaceFileW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ReplaceFile(string replaced, string with, string backup, uint flags, nint a, nint b);
    [DllImport("kernel32.dll")] public static extern nint GetCommandLineW();
    [DllImport("kernel32.dll")] public static extern void GetStartupInfoW(ref Startup info);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CreateProcess(string program, char[] line, nint a, nint b, bool inherit, uint flags, nint environment, string? folder, ref Startup startup, out ProcessInfo made);
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] public static extern nint CreateJobObject(nint a, nint name);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] public static extern bool IsProcessInJob(nint process, nint job, out bool inside);
    [DllImport("kernel32.dll")] public static extern uint ResumeThread(nint thread);
    [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(nint process);
    [DllImport("ntdll.dll")] public static extern int NtResumeProcess(nint process);
    [DllImport("kernel32.dll")] public static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] public static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")] public static extern bool GetExitCodeProcess(nint process, out uint code);
    [DllImport("kernel32.dll")] public static extern bool GetProcessTimes(nint process, out long created, out long ended, out long kernel, out long user);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] path, ref int length);
    [DllImport("kernel32.dll", EntryPoint = "K32EnumProcesses")] public static extern bool EnumProcesses([Out] int[] ids, int size, out int needed);
}
