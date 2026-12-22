using System.Diagnostics;
using System.Security.Cryptography;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// The open programs and who opened them. Each opening is a session: a job holding the process its
/// launcher started and all it starts itself. While any program is open, every new process is looked
/// at (only then can one get past the launcher: while closed, what's there is the launcher), and a
/// start of an open program from outside its sessions is held, suspended in a job of its own, while
/// whoever started it is asked for the password (as a launcher would have asked): given, it goes on;
/// if not, it's ended. When a program's last session ends, it's closed: the launcher is put back.
/// When Windows locks, the open programs' windows in that session are hidden until their prompt.
/// </summary>
/// <remarks>
/// Windows can tell a service about new processes (ETW), but in batches, a second or more late, and a
/// stopped start must not get to run that long. Asking only for the processes' numbers, a hundred times
/// a second, stops them within some 10 ms; and it's done only while something is open.
/// </remarks>
internal sealed class Guard(Store store, Func<Vault> vault, Keys keys)
{
    internal sealed class Session(Cell cell, nint job, int launcher, string user)
    {
        public Cell Cell { get; } = cell;
        public nint Job { get; } = job;
        public int Launcher { get; } = launcher;
        public string User { get; } = user;
        /// <summary>Until the launcher has handed over the process it started.</summary>
        public bool Pending { get; set; } = true;
        /// <summary>A start held while its user is asked.</summary>
        public bool Asking { get; set; }
        public Stopwatch Age { get; } = Stopwatch.StartNew();
    }

    /// <summary>How long a launcher has to start the program after it's opened.</summary>
    public static TimeSpan PendingLimit = TimeSpan.FromSeconds(30);

    /// <summary>Every change to a locked program's files, and to the sessions, under this.</summary>
    public object Gate { get; } = new();

    private readonly List<Session> _sessions = [];
    private readonly HashSet<string> _toSweep = new(StringComparer.OrdinalIgnoreCase);
    private Thread? _watcher;
    private volatile bool _stopping;

    /// <summary>A start held: (program, process number, user, ms after it started). For tests.</summary>
    public event Action<string, int, string?, double>? Held;

    /// <summary>Asks the user who started a held process (its handle) for the key: the prompt's line, or null. Replaced in tests.</summary>
    public static Func<nint, string, string?, string?> Prompter = UserPrompt.Ask;

    public int OpenCount { get { lock (Gate) return _sessions.Count; } }

    public bool IsOpen(string program) { lock (Gate) return _sessions.Any(s => string.Equals(s.Cell.Program, program, StringComparison.OrdinalIgnoreCase)); }

    // ------------------------------------------------------------ locked programs changed from outside

    /// <summary>How long a locked program's file must be left alone before it's looked at: an installer may still be writing it.</summary>
    public static TimeSpan Settle = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, FileSystemWatcher> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _changed = new(StringComparer.OrdinalIgnoreCase);
    private Timer? _checker;
    private int _checks;

    /// <summary>
    /// Watches the locked programs' folders: a launcher replaced (an update) or deleted is set right
    /// within seconds, without a password, as it would be at the next start. Called again whenever
    /// what's locked changes. Every minute all are also looked at, in case Windows missed telling.
    /// </summary>
    public void WatchFiles()
    {
        lock (Gate)
        {
            var folders = store.Programs().Select(p => Path.GetDirectoryName(p)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in _folders.Keys.Where(f => !folders.Contains(f)).ToList())
            {
                _folders[gone].Dispose();
                _folders.Remove(gone);
            }
            foreach (var folder in folders.Where(f => !_folders.ContainsKey(f) && Directory.Exists(f)))
            {
                var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                watcher.Changed += (_, e) => Touched(e.FullPath);
                watcher.Created += (_, e) => Touched(e.FullPath);
                watcher.Deleted += (_, e) => Touched(e.FullPath);
                watcher.Renamed += (_, e) => { Touched(e.FullPath); Touched(e.OldFullPath); };
                watcher.EnableRaisingEvents = true;
                _folders[folder] = watcher;
            }
            _checker ??= new Timer(_ => Check(), null, 1000, 1000);
        }
    }

    private void Touched(string path)
    {
        lock (_changed) _changed[path] = DateTime.UtcNow;
    }

    /// <summary>Locked programs that changed and were then left alone (all of them once a minute): locked again if they need it.</summary>
    private void Check()
    {
        if (_stopping) return;
        var everything = ++_checks % 60 == 0;
        List<string> settled;
        lock (_changed)
        {
            settled = [.. _changed.Where(c => DateTime.UtcNow - c.Value >= Settle).Select(c => c.Key)];
            foreach (var path in settled) _changed.Remove(path);
        }
        if (settled.Count == 0 && !everything) return; // most seconds: nothing to look at, nothing read
        var programs = store.Programs();
        var look = everything ? programs : programs.Where(p => settled.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        if (look.Count == 0) return;
        lock (Gate)
        {
            foreach (var program in look)
            {
                if (IsOpen(program)) continue; // set right when it's closed
                var cell = new Cell(store, program);
                try
                {
                    if (cell.State() is CellState.Locked or CellState.NotLocked) continue;
                    store.Note($"{program} changed: it was {cell.Recover(vault())}, now {cell.State()}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    store.Note($"{program} changed, and couldn't be locked yet: {ex.Message}");
                    Touched(program); // tried again
                }
            }
        }
    }

    /// <summary>After a restart nothing is open: everything is locked again, without a password.</summary>
    public void RecoverAll()
    {
        lock (Gate)
        {
            var current = vault();
            foreach (var program in store.Programs())
            {
                try { store.Note($"recovered {program}: it was {new Cell(store, program).Recover(current)}"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException)
                {
                    store.Note($"couldn't recover {program}: {ex.Message}");
                }
            }
        }
    }

    /// <summary>The program opened for <paramref name="user"/> (a SID), whose launcher is <paramref name="launcher"/>.</summary>
    public Session Open(Cell cell, RSA key, string user, int launcher)
    {
        lock (Gate)
        {
            var users = _sessions.Where(s => s.Cell.Program == cell.Program).Select(s => s.User).Append(user).Distinct().ToList();
            var state = cell.State();
            if (state is CellState.Missing or CellState.Updated)
            {
                cell.Recover(vault()); // locked again first: the launcher back, or the new version encrypted
                state = cell.State();
            }
            if (state == CellState.Open) cell.Allow(users);
            else cell.Open(key, users);
            var session = new Session(cell, Native.CreateJobObject(0, 0), launcher, user);
            _sessions.Add(session);
            store.Note($"opened {cell.Program} for {user}");
            if (_watcher is null)
            {
                _watcher = new Thread(Watch) { IsBackground = true, Name = "Magic dungeons' guard" };
                _watcher.Start();
            }
            return session;
        }
    }

    /// <summary>
    /// The launcher started the program, suspended: it's let in if it really is the program and the
    /// launcher's child. From then on what it starts is in its job too.
    /// </summary>
    public bool Started(Session session, int pid)
    {
        var process = Native.OpenProcess(Native.QueryLimited | Native.SetQuota | Native.Terminate, false, pid);
        if (process == 0) return false;
        try
        {
            var path = Native.PathOf(process);
            if (Native.ParentOf(process) != session.Launcher || !string.Equals(path, session.Cell.Program, StringComparison.OrdinalIgnoreCase)) return false;
            if (!Native.AssignProcessToJobObject(session.Job, process)) return false;
            lock (Gate) session.Pending = false;
            return true;
        }
        finally { Native.CloseHandle(process); }
    }

    // ------------------------------------------------------------ hidden while Windows is locked

    /// <summary>Starts HDE's hider in a Windows session, as its user: its process handle, or 0. Replaced in tests.</summary>
    public static Func<int, nint> Hider = UserPrompt.Hide;

    private readonly Dictionary<int, nint> _hiders = [];

    /// <summary>The open programs (let in, not still asked for) with processes in a Windows session: each one's process numbers there.</summary>
    public Dictionary<string, List<int>> OpenIn(int windowsSession)
    {
        lock (Gate)
        {
            var open = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var session in _sessions.Where(s => !s.Pending && !s.Asking))
            {
                var there = Native.ProcessesOf(session.Job).Where(id => Native.SessionOf(id) == windowsSession).ToList();
                if (there.Count == 0) continue;
                if (open.TryGetValue(session.Cell.Program, out var known)) known.AddRange(there);
                else open[session.Cell.Program] = there;
            }
            return open;
        }
    }

    /// <summary>
    /// Windows locked a session: if a locked program is open in it, HDE's hider is started there (once:
    /// one still running hides them again itself), which hides their windows until their prompt.
    /// </summary>
    public void Locked(int windowsSession)
    {
        if (_stopping || OpenIn(windowsSession).Count == 0) return;
        lock (Gate)
        {
            if (_hiders.TryGetValue(windowsSession, out var running))
            {
                if (Native.WaitForSingleObject(running, 0) != 0) return; // still there
                Native.CloseHandle(running);
                _hiders.Remove(windowsSession);
            }
            var hider = Hider(windowsSession);
            if (hider != 0) _hiders[windowsSession] = hider;
            store.Note(hider != 0 ? $"session {windowsSession} locked: hiding its locked programs" : $"session {windowsSession} locked, and its locked programs couldn't be hidden");
        }
    }

    public void Stop()
    {
        _stopping = true;
        lock (Gate)
        {
            foreach (var hider in _hiders.Values) Native.CloseHandle(hider);
            _hiders.Clear();
        }
        _checker?.Dispose();
        lock (Gate) foreach (var watcher in _folders.Values) watcher.Dispose();
        _watcher?.Join(5000);
        lock (Gate)
        {
            foreach (var session in _sessions)
            {
                if (session.Asking) Native.TerminateJobObject(session.Job, 1223); // nobody to let them in any more
                Native.CloseHandle(session.Job);
            }
            _sessions.Clear();
        }
        RecoverAll();
    }

    private void Watch()
    {
        var ids = new int[2048];
        var known = new HashSet<int>();
        var tidied = Stopwatch.StartNew();
        while (!_stopping)
        {
            List<Session> sessions;
            lock (Gate)
            {
                sessions = [.. _sessions];
                if (sessions.Count == 0 && _toSweep.Count == 0)
                {
                    _watcher = null; // started again by the next opening
                    return;
                }
            }
            if (sessions.Count == 0) // only leftovers to delete
            {
                Tidy();
                Thread.Sleep(1000);
                continue;
            }

            var now = Native.Processes(ref ids);
            known.IntersectWith(now);
            foreach (var id in now)
                if (known.Add(id)) Look(id, sessions);

            if (tidied.ElapsedMilliseconds >= 50)
            {
                Tidy();
                tidied.Restart();
            }
            Thread.Sleep(10);
        }
    }

    /// <summary>A new process: if it's an open program and none of its sessions', it's held and its user asked.</summary>
    private void Look(int id, List<Session> sessions)
    {
        var process = Native.OpenProcess(Native.QueryLimited | Native.Suspend | Native.SetQuota | Native.Terminate, false, id);
        if (process == 0) return;
        var kept = false;
        try
        {
            if (Native.PathOf(process) is not { } path) return;
            var theirs = sessions.Where(s => string.Equals(s.Cell.Program, path, StringComparison.OrdinalIgnoreCase)).ToList();
            if (theirs.Count == 0) return;
            foreach (var session in theirs)
                if (Native.IsProcessInJob(process, session.Job, out var inside) && inside) return;
            var parent = Native.ParentOf(process);
            if (theirs.Any(s => s.Pending && s.Launcher == parent)) return; // about to be handed over
            Native.NtSuspendProcess(process);
            var after = (DateTime.Now - DateTime.FromFileTime(Native.CreatedOf(process))).TotalMilliseconds;
            var user = Native.UserOf(process);
            store.Note($"held a start of {path} by {user ?? "?"}, {after:0} ms after it began");
            Held?.Invoke(path, id, user, after);
            kept = user is not null && Hold(theirs[0].Cell, process, user);
            if (!kept) Native.TerminateProcess(process, 1223 /* ERROR_CANCELLED */);
        }
        finally { if (!kept) Native.CloseHandle(process); }
    }

    /// <summary>The held process in a session of its own (so its program stays open), and its user asked, on a thread of its own.</summary>
    private bool Hold(Cell cell, nint process, string user)
    {
        Session session;
        lock (Gate)
        {
            var job = Native.CreateJobObject(0, 0);
            if (!Native.AssignProcessToJobObject(job, process))
            {
                Native.CloseHandle(job);
                return false;
            }
            session = new Session(cell, job, 0, user) { Pending = false, Asking = true };
            _sessions.Add(session);
        }
        new Thread(() => AskFor(session, process)) { IsBackground = true, Name = "Magic dungeons' question" }.Start();
        return true;
    }

    private void AskFor(Session session, nint process)
    {
        var program = session.Cell.Program;
        try
        {
            string? again = null;
            for (var tries = 0; tries < 10 && !_stopping; tries++)
            {
                if (P.Parse(Prompter(process, program, again)) is not (P.Secret, [var kind, var secret])) break;
                var (key, wait) = keys.Try(session.User, kind, secret, Server.Opening);
                if (key is null)
                {
                    again = wait.ToString();
                    continue;
                }
                key.Dispose();
                lock (Gate)
                {
                    if (_stopping) break;
                    session.Asking = false;
                    session.Cell.Allow(_sessions.Where(s => s.Cell.Program == program).Select(s => s.User).Distinct());
                }
                Native.NtResumeProcess(process);
                store.Note($"let in a start of {program} by {session.User}");
                return;
            }
            Native.TerminateProcess(process, 1223);
            store.Note($"ended a start of {program} by {session.User}: not opened");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or CryptographicException)
        {
            Native.TerminateProcess(process, 1223);
            store.Note($"ended a start of {program} by {session.User}: {ex.Message}");
        }
        finally { Native.CloseHandle(process); }
    }

    /// <summary>Sessions that ended are let go of; a program with none left is closed.</summary>
    private void Tidy()
    {
        lock (Gate)
        {
            var ended = _sessions.Where(s => s.Pending ? s.Age.Elapsed > PendingLimit : Native.Active(s.Job) == 0).ToList();
            foreach (var session in ended)
            {
                _sessions.Remove(session);
                Native.CloseHandle(session.Job);
                if (_sessions.Any(s => s.Cell.Program == session.Cell.Program)) continue;
                try
                {
                    var was = session.Cell.Recover(vault()); // closed; an update while open is locked too
                    store.Note($"closed {session.Cell.Program}: it was {was}");
                    if (!session.Cell.Sweep()) _toSweep.Add(session.Cell.Program);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.ComponentModel.Win32Exception)
                {
                    store.Note($"couldn't close {session.Cell.Program}: {ex.Message}");
                    _toSweep.Add(session.Cell.Program); // tried again
                }
            }
            foreach (var program in _toSweep.ToList())
            {
                if (_sessions.Any(s => s.Cell.Program == program)) continue;
                var cell = new Cell(store, program);
                try
                {
                    if (cell.State() is CellState.Open or CellState.Updated) cell.Recover(vault());
                    if (cell.Sweep()) _toSweep.Remove(program);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.ComponentModel.Win32Exception) { }
            }
        }
    }
}
