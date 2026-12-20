using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Dungeons;

/// <summary>
/// Opens a locked program and stays until it's closed. What the program starts of itself (a browser's
/// tabs) is in its job and is left alone; the same program started by anyone else while it's open is
/// stopped until the password's given again.
/// </summary>
internal static class Runner
{
    public static int Run(string path, string arguments)
    {
        var cell = new Cell(path);
        if (cell.State() == CellState.NotLocked) return Say("Not one of the dungeons' programs (a launcher copied elsewhere opens nothing)", 5);
        var vault = Vault.Load();
        using var key = Prompt.Ask(vault, cell.Program);
        if (key is null) return Say("Not opened", 1223);
        using var one = new Mutex(false, "MagicDungeons-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cell.Program.ToUpperInvariant())))[..32]);
        try { one.WaitOne(); } catch (AbandonedMutexException) { /* the other one died: the files say where it was */ }
        try
        {
            if (cell.State() is CellState.Missing or CellState.Updated) cell.Recover(vault);
            var opening = Stopwatch.StartNew();
            if (cell.State() != CellState.Open) cell.Open(key);
            Note($"opened in {opening.ElapsedMilliseconds} ms");
            var code = Watch(cell, vault, arguments);
            Note($"closed; it was {cell.Recover(vault)}"); // Open; or Updated: the new version locked too
            return code;
        }
        finally { one.ReleaseMutex(); }
    }

    private static int Watch(Cell cell, Vault vault, string arguments)
    {
        var job = Native.CreateJobObject(0, 0);
        var startup = new Native.Startup();
        Native.GetStartupInfoW(ref startup); // as whoever started it wanted: its streams, its window
        startup.Reserved = startup.Reserved2 = 0;
        startup.Reserved2Size = 0;
        if (!Native.CreateProcess(cell.Program, $"\"{cell.Program}\" {arguments}\0".ToCharArray(), 0, 0, true, 0x4 /* suspended */, 0, null, ref startup, out var made))
        {
            var error = Marshal.GetLastWin32Error();
            return Say(new Win32Exception(error).Message, error);
        }
        if (!Native.AssignProcessToJobObject(job, made.Process)) Note("no job: " + Marshal.GetLastWin32Error());
        Native.ResumeThread(made.Thread);
        Native.CloseHandle(made.Thread);
        Fault.At("running");

        // Only the numbers of what runs are asked for, a hundred times a second, and each new one looked at once.
        var known = new Dictionary<int, bool>(); // by number, whether it's this program
        var used = Stopwatch.StartNew();
        var before = Used();
        while (true)
        {
            var now = Processes();
            foreach (var gone in known.Keys.Except(now).ToList()) known.Remove(gone);
            foreach (var id in now.Where(id => !known.ContainsKey(id)))
            {
                var process = Native.OpenProcess(0x1000 | 0x800 | 0x400 | 0x200 | 0x100 | 0x1, false, id); // ask about it, suspend, a job, end
                known[id] = process != 0 && string.Equals(PathOf(process), cell.Program, StringComparison.OrdinalIgnoreCase);
                if (known[id] && Native.IsProcessInJob(process, job, out var inside) && !inside) Stop(process);
                if (process != 0) Native.CloseHandle(process);
            }
            if (!known.ContainsValue(true) && Native.WaitForSingleObject(made.Process, 0) == 0) break;
            Thread.Sleep(10);
        }
        Note($"watching took {100 * (Used() - before) / Math.Max(1, used.ElapsedMilliseconds):0.0} % of a core, for {used.ElapsedMilliseconds} ms");
        Native.GetExitCodeProcess(made.Process, out var code);
        return unchecked((int)code);

        static double Used()
        {
            using var self = Process.GetCurrentProcess();
            return self.TotalProcessorTime.TotalMilliseconds;
        }

        void Stop(nint process)
        {
            Native.NtSuspendProcess(process);
            Native.GetProcessTimes(process, out var created, out _, out _, out _);
            Note($"another start stopped after {(DateTime.Now - DateTime.FromFileTime(created)).TotalMilliseconds:0} ms");
            using var key = Prompt.Ask(vault, cell.Program); // in HDE, without holding up the watch
            if (key is null)
            {
                Native.TerminateProcess(process, 1223);
                return;
            }
            Native.AssignProcessToJobObject(job, process);
            Native.NtResumeProcess(process);
        }
    }

    private static string? PathOf(nint process)
    {
        var path = new char[1024];
        var length = path.Length;
        return Native.QueryFullProcessImageName(process, 0, path, ref length) ? new string(path, 0, length) : null;
    }

    private static int[] _ids = new int[1024];

    private static HashSet<int> Processes()
    {
        int size;
        while (Native.EnumProcesses(_ids, _ids.Length * 4, out size) && size == _ids.Length * 4) _ids = new int[_ids.Length * 2];
        return new HashSet<int>(_ids.AsSpan(0, size / 4).ToArray());
    }

    private static int Say(string what, int code)
    {
        Note(what);
        Console.Error.WriteLine(what);
        return code;
    }

    public static void Note(string what)
    {
        for (var i = 0; i < 20; i++)
        {
            try
            {
                File.AppendAllText(Path.Combine(Vault.Home, "log.txt"), $"{DateTime.Now:HH:mm:ss.fff} {what}\n");
                return;
            }
            catch (IOException) { Thread.Sleep(5); }
        }
    }
}
