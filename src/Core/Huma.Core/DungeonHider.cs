using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using P = Huma.Core.DungeonProtocol;

namespace Huma.Core;

/// <summary>
/// <c>Huma.exe --dungeon-hide</c>, started by Magic dungeons' guard when Windows locks a session with a
/// locked program open in it: the open programs' windows are hidden at once (behind the lock screen),
/// and kept hidden, new ones too, until their prompt is answered once Windows is unlocked. Each prompt
/// stands in for its program in the taskbar: Later only puts it away. If Windows locks again while
/// it runs, everything open is hidden again. It ends when nothing is hidden any more.
/// </summary>
/// <remarks>
/// Hiding is only what it is: a program that shows its own windows again, or a tool that shows any
/// window, gets past it. It keeps what was left open from whoever unlocks the PC next, not from the
/// program's own tricks. Windows of programs run as administrator can't be hidden from here.
/// </remarks>
public static class DungeonHider
{
    private sealed class Hidden(string program)
    {
        public string Program { get; } = program;
        public HashSet<int> Pids { get; set; } = [];
        /// <summary>What was hidden, in the order it was: shown again in that order.</summary>
        public List<nint> Windows { get; } = [];
        public DungeonPrompt? Prompt { get; set; }
    }

    /// <summary>The hider's whole run; <paramref name="prepare"/> loads HDE's theme and language, once something must be asked.</summary>
    public static int Run(Action prepare)
    {
        var hidden = new Dictionary<string, Hidden>(StringComparer.OrdinalIgnoreCase);
        if (!Refresh(hidden, addNew: true)) return 1;
        foreach (var program in hidden.Values) Hide(program);
        if (hidden.Count == 0) return 0;

        prepare();
        var wasLocked = true;
        var ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            var locked = IsLocked();
            if (locked && !wasLocked)
            {
                // Locked again: everything open is hidden again, and asked for afresh.
                foreach (var program in hidden.Values) program.Prompt?.CloseForGood();
                foreach (var program in hidden.Values) program.Prompt = null;
                Refresh(hidden, addNew: true);
            }
            else if (++ticks % 8 == 0) Refresh(hidden, addNew: false); // new processes of what's hidden; what was closed
            wasLocked = locked;

            foreach (var program in hidden.Values.ToList())
            {
                if (program.Pids.Count == 0) // closed meanwhile: nothing left to ask for
                {
                    program.Prompt?.CloseForGood();
                    hidden.Remove(program.Program);
                    continue;
                }
                Hide(program);
                if (!locked && program.Prompt is null)
                {
                    var asked = program;
                    asked.Prompt = DungeonPrompt.ForHidden(asked.Program, () =>
                    {
                        hidden.Remove(asked.Program);
                        ShowAgain(asked);
                    });
                }
            }
            if (!locked && hidden.Count == 0)
            {
                timer.Stop();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        };
        timer.Start();
        Dispatcher.Run();
        return 0;
    }

    /// <summary>
    /// The guard's list of open locked programs in this session: their process numbers brought up to
    /// date, closed ones emptied, and (when <paramref name="addNew"/>) others added. False if it didn't answer.
    /// </summary>
    private static bool Refresh(Dictionary<string, Hidden> hidden, bool addNew)
    {
        Dictionary<string, HashSet<int>> open = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var pipe = P.Connect();
            P.Write(pipe, P.Hidden);
            if (P.Read(pipe) is not (P.Ok, var fields)) return false;
            for (var i = 0; i + 1 < fields.Length; i += 2)
                open[fields[i]] = [.. fields[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => int.TryParse(n, out var id) ? id : 0).Where(id => id != 0)];
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Magic dungeons' guard didn't say what's open", ex);
            return false;
        }
        foreach (var program in hidden.Values) program.Pids = open.TryGetValue(program.Program, out var pids) ? pids : [];
        if (addNew)
            foreach (var (program, pids) in open)
                if (!hidden.ContainsKey(program)) hidden[program] = new Hidden(program) { Pids = pids };
        return true;
    }

    /// <summary>Its visible top-level windows hidden (asynchronously: a program that's busy can't hold this up).</summary>
    private static void Hide(Hidden program)
    {
        foreach (var window in WindowsOf(program.Pids))
        {
            if (!IsWindowVisible(window)) continue;
            ShowWindowAsync(window, 0 /* SW_HIDE */);
            if (!program.Windows.Contains(window)) program.Windows.Add(window);
        }
    }

    private static void ShowAgain(Hidden program)
    {
        nint first = 0;
        foreach (var window in program.Windows.Where(IsWindow))
        {
            ShowWindowAsync(window, 8 /* SW_SHOWNA */);
            if (first == 0) first = window;
        }
        if (first != 0) SetForegroundWindow(first);
    }

    private static List<nint> WindowsOf(HashSet<int> pids)
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var pid);
            if (pids.Contains(pid)) found.Add(window);
            return true;
        }, 0);
        return found;
    }

    /// <summary>Whether Windows says this session is locked (its own state, not which desktop is in front: a UAC prompt isn't a lock).</summary>
    internal static bool IsLocked()
    {
        if (!WTSQuerySessionInformationW(0, -1 /* this session */, 25 /* WTSSessionInfoEx */, out var info, out var size) || info == 0) return false;
        try
        {
            // WTSINFOEXW: its level, then (aligned to 8) the session's number, state and flags.
            return size >= 20 && Marshal.ReadInt32(info, 0) == 1 && Marshal.ReadInt32(info, 16) == 0 /* WTS_SESSIONSTATE_LOCK */;
        }
        finally { WTSFreeMemory(info); }
    }

    private delegate bool EnumWindowsProc(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint data);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(nint server, int session, int kind, out nint buffer, out int size);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint memory);
}
