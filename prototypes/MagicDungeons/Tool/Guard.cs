using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Dungeons;

/// <summary>
/// What a guard running as SYSTEM, as the module's service will, can do that one running as the user
/// can't: stop starts of a program by other accounts and by administrators. The first start it sees
/// is allowed, with everything that descends from it; any other start of the program is stopped.
/// For the Sandbox tests: <c>guard &lt;exe&gt; &lt;ms&gt;</c>, from a scheduled task as SYSTEM.
/// </summary>
internal static class Guard
{
    public static int Run(string program, int ms)
    {
        program = Path.GetFullPath(program);
        Runner.Note($"guard as {WindowsIdentity.GetCurrent().Name}, for {program}");
        var allowed = new HashSet<int>();
        var known = new HashSet<int>();
        var ids = new int[4096];
        for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < ms; Thread.Sleep(10))
        {
            Native.EnumProcesses(ids, ids.Length * 4, out var size);
            var now = ids.AsSpan(0, size / 4).ToArray().ToHashSet();
            known.IntersectWith(now);
            allowed.IntersectWith(now);
            var fresh = new List<(int Id, nint Handle, int Parent, long Created, string? Path)>();
            foreach (var id in now.Where(id => known.Add(id)))
            {
                var handle = Native.OpenProcess(0x1000 | 0x800 | 0x400 | 0x1, false, id); // ask about it, suspend, read its token, end
                if (handle == 0) continue;
                Native.GetProcessTimes(handle, out var created, out _, out _, out _);
                fresh.Add((id, handle, ParentOf(handle), created, PathOf(handle)));
            }
            foreach (var (id, handle, parent, created, path) in fresh.OrderBy(f => f.Created))
            {
                var mine = string.Equals(path, program, StringComparison.OrdinalIgnoreCase);
                if (allowed.Contains(parent) || (mine && allowed.Count == 0))
                {
                    allowed.Add(id);
                    if (mine) Runner.Note($"allowed {id}, of {OwnerOf(handle)}");
                }
                else if (mine)
                {
                    Native.NtSuspendProcess(handle);
                    var after = (DateTime.Now - DateTime.FromFileTime(created)).TotalMilliseconds;
                    var ended = Native.TerminateProcess(handle, 1223);
                    Runner.Note($"guard stopped {id}, of {OwnerOf(handle)}, after {after:0} ms{(ended ? "" : ", but couldn't end it")}");
                }
                Native.CloseHandle(handle);
            }
        }
        Runner.Note("guard done");
        return 0;
    }

    private static int ParentOf(nint process)
    {
        var info = new long[6]; // PROCESS_BASIC_INFORMATION: the parent's number is the sixth
        return NtQueryInformationProcess(process, 0, info, 48, out _) == 0 ? (int)info[5] : 0;
    }

    private static string? PathOf(nint process)
    {
        var path = new char[1024];
        var length = path.Length;
        return Native.QueryFullProcessImageName(process, 0, path, ref length) ? new string(path, 0, length) : null;
    }

    private static string OwnerOf(nint process)
    {
        if (!OpenProcessToken(process, 0x8 /* query */, out var token)) return "?";
        try
        {
            using var who = new WindowsIdentity(token);
            return who.Name + (who.Owner?.Value == "S-1-5-32-544" ? ", elevated" : "");
        }
        finally { Native.CloseHandle(token); }
    }

    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, long[] info, int size, out int written);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
}
