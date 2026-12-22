using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Huma.DungeonGuard;

internal static class Native
{
    /// <summary>Puts <paramref name="with"/> in <paramref name="place"/> and what was there in <paramref name="aside"/>; works while what was there runs.</summary>
    public static void Swap(string place, string with, string aside)
    {
        if (ReplaceFile(place, with, aside, 0x2 /* REPLACEFILE_IGNORE_MERGE_ERRORS */, 0, 0)) return;
        var error = Marshal.GetLastWin32Error();
        throw new Win32Exception(error, $"Couldn't put {with} in its place: {new Win32Exception(error).Message}");
    }

    public const uint QueryLimited = 0x1000, Suspend = 0x800, SetQuota = 0x100, Terminate = 0x1, Synchronize = 0x100000;

    /// <summary>The numbers of the processes running now: cheap, unlike asking for their details. <paramref name="ids"/> is reused, and grown if need be.</summary>
    public static HashSet<int> Processes(ref int[] ids)
    {
        int size;
        while (EnumProcesses(ids, ids.Length * 4, out size) && size == ids.Length * 4) ids = new int[ids.Length * 2];
        return [.. ids.AsSpan(0, size / 4)];
    }

    public static string? PathOf(nint process)
    {
        var path = new char[32768];
        var length = path.Length;
        return QueryFullProcessImageName(process, 0, path, ref length) ? new string(path, 0, length) : null;
    }

    public static int ParentOf(nint process)
    {
        var info = new nint[6]; // PROCESS_BASIC_INFORMATION: the parent's number is the sixth
        return NtQueryInformationProcess(process, 0, info, info.Length * nint.Size, out _) == 0 ? (int)info[5] : 0;
    }

    public static long CreatedOf(nint process) => GetProcessTimes(process, out var created, out _, out _, out _) ? created : 0;

    /// <summary>Who runs a process: their SID, or null.</summary>
    public static string? UserOf(nint process)
    {
        if (!OpenProcessToken(process, 0x8 /* query */, out var token)) return null;
        try
        {
            using var who = new WindowsIdentity(token);
            return who.User?.Value;
        }
        finally { CloseHandle(token); }
    }

    /// <summary>How many processes a job still has.</summary>
    public static int Active(nint job)
    {
        var info = new long[6]; // JOBOBJECT_BASIC_ACCOUNTING_INFORMATION; ActiveProcesses is the second int of the fifth long
        return QueryInformationJobObject(job, 1, info, info.Length * 8, out _) ? (int)(info[5] & 0xFFFFFFFF) : 0;
    }

    /// <summary>The numbers of a job's processes (the first 1024).</summary>
    public static List<int> ProcessesOf(nint job)
    {
        var info = new long[1025]; // JOBOBJECT_BASIC_PROCESS_ID_LIST: two ints, then one process number a pointer
        if (!QueryInformationJobObject(job, 3, info, info.Length * 8, out _)) return [];
        var count = (int)Math.Min(info[0] >> 32, info.Length - 1);
        return [.. info.Skip(1).Take(count).Select(id => (int)id)];
    }

    /// <summary>The Windows session a process runs in; -1 if it can't be told.</summary>
    public static int SessionOf(int pid) => ProcessIdToSessionId(pid, out var session) ? session : -1;

    [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(int pid, out int session);

    /// <summary>
    /// Whether whoever this thread is (the client, while impersonating) is in the Administrators group,
    /// counting it also where it's only for denying (an administrator not elevated now).
    /// </summary>
    public static unsafe bool InAdministrators()
    {
        if (!OpenThreadToken(GetCurrentThread(), 0x8 /* query */, true, out var token) && !OpenProcessToken(GetCurrentProcess(), 0x8, out token)) return false;
        try
        {
            GetTokenInformation(token, 2 /* TokenGroups */, null, 0, out var size);
            var buffer = new byte[size];
            fixed (byte* groups = buffer)
            {
                if (!GetTokenInformation(token, 2, groups, size, out _)) return false;
                var count = *(int*)groups;
                var entries = (nint*)(groups + nint.Size); // SID_AND_ATTRIBUTES: a pointer and a DWORD, padded to two pointers
                for (var i = 0; i < count; i++)
                    if (IsWellKnownSid(entries[i * 2], 26 /* WinBuiltinAdministratorsSid */)) return true;
            }
            return false;
        }
        finally { CloseHandle(token); }
    }

    [DllImport("advapi32.dll")] private static extern bool OpenThreadToken(nint thread, uint access, bool asSelf, out nint token);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("advapi32.dll")] private static extern unsafe bool GetTokenInformation(nint token, int kind, byte* info, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern bool IsWellKnownSid(nint sid, int type);
    [DllImport("kernel32.dll", EntryPoint = "ReplaceFileW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ReplaceFile(string replaced, string with, string backup, uint flags, nint a, nint b);
    [DllImport("kernel32.dll", EntryPoint = "K32EnumProcesses")] private static extern bool EnumProcesses([Out] int[] ids, int size, out int needed);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] path, ref int length);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, [Out] nint[] info, int size, out int written);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint process, out long created, out long ended, out long kernel, out long user);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("kernel32.dll")] private static extern bool QueryInformationJobObject(nint job, int kind, [Out] long[] info, int size, out int written);
    [DllImport("kernel32.dll")] public static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] public static extern nint CreateJobObject(nint attributes, nint name);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] public static extern bool IsProcessInJob(nint process, nint job, out bool inside);
    [DllImport("kernel32.dll")] public static extern bool TerminateProcess(nint process, uint code);
    [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(nint process);
    [DllImport("ntdll.dll")] public static extern int NtResumeProcess(nint process);
    [DllImport("kernel32.dll")] public static extern bool TerminateJobObject(nint job, uint code);
    [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(nint handle, uint ms);
}
