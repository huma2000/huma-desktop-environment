using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Huma.Core;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// The guard's pipe: every user's launchers, HDE and the guard's own command line ask here. Nothing
/// that's asked is trusted: who asks is what Windows says (the process at the other end, and the user
/// it runs as, by impersonating them), a launcher must really be the locked program's launcher, and a
/// program is locked or set free only for an administrator's account or someone who could change it.
/// </summary>
internal sealed class Server(Store store, Guard guard, Keys keys, string pipeName = P.Pipe, string? oldPipeName = P.OldPipe)
{
    /// <summary>
    /// Owned by SYSTEM, which is how clients tell it's the guard's. Users may talk, not make instances
    /// of their own (0x12019b: read and write, no FILE_CREATE_PIPE_INSTANCE); nothing from the network.
    /// </summary>
    private const string PipeAccess = "O:SYD:P(A;;GA;;;SY)(A;;0x12019b;;;AU)(D;;GA;;;NU)";

    /// <summary>Ended by the guard if a client keeps it longer (a launcher waits while its prompt is open).</summary>
    public static TimeSpan ConnectionLimit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Connections one Windows session may hold at once: a user's programs can't take every one the
    /// guard has and keep the other users out. Far more than a user's launchers and HDE ever need.
    /// </summary>
    public const int PerSession = 16;

    private readonly Dictionary<int, int> _held = new();

    private volatile bool _stopping;
    private readonly List<Thread> _listeners = new();
    private readonly NamedPipeServerStream?[] _waiting = new NamedPipeServerStream?[2];

    public void Start()
    {
        string?[] names = [pipeName, oldPipeName];
        for (var i = 0; i < names.Length; i++)
        {
            if (names[i] is not { } name) continue;
            var slot = i;
            var listener = new Thread(() => Listen(name, slot)) { IsBackground = true, Name = "Magic dungeons' pipe" };
            _listeners.Add(listener);
            listener.Start();
        }
    }

    public void Stop()
    {
        _stopping = true;
        foreach (var waiting in _waiting)
            try { waiting?.Dispose(); } catch (IOException) { }
        foreach (var listener in _listeners) listener.Join(2000);
    }

    private void Listen(string name, int slot)
    {
        var security = new PipeSecurity();
        security.SetSecurityDescriptorSddlForm(PipeAccess);
        var first = true;
        var noted = false;
        while (!_stopping)
        {
            NamedPipeServerStream pipe;
            try
            {
                // The first one must be the first of its name: if a program took the name before the guard
                // started, it's noted (clients don't talk to it anyway: it isn't the installed guard).
                pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    first ? PipeOptions.FirstPipeInstance : PipeOptions.None, 0, 0, security);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!noted) store.Note($"couldn't make the pipe {name} ({(first ? "someone else had made it first" : ex.Message)})"); // once, not every second
                noted = true;
                first = false;
                Thread.Sleep(1000);
                continue;
            }
            first = noted = false;
            _waiting[slot] = pipe;
            try { pipe.WaitForConnection(); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                pipe.Dispose();
                continue;
            }
            var session = AdminProtocol.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) ? Take(Native.SessionOf((int)pid)) : -1;
            if (session < 0) // gone already, or its session holds as many as it may
            {
                Drop(pipe);
                continue;
            }
            new Thread(() => Serve(pipe, (int)pid, session)) { IsBackground = true }.Start();
        }
    }

    /// <summary>One more connection for <paramref name="session"/>: the session, or -1 if it holds as many as it may.</summary>
    private int Take(int session)
    {
        if (session < 0) return -1;
        lock (_held)
        {
            var held = _held.GetValueOrDefault(session);
            if (held >= PerSession) return -1;
            _held[session] = held + 1;
            return session;
        }
    }

    private void Let(int session)
    {
        lock (_held)
            if (_held.TryGetValue(session, out var held)) _held[session] = held - 1;
    }

    /// <summary>
    /// Ends a connection from any thread, also while it's being read or written: disposing alone
    /// doesn't end a read another thread is waiting in, so a client that sent nothing would keep it.
    /// </summary>
    private static void Drop(NamedPipeServerStream pipe)
    {
        try
        {
            var handle = pipe.SafePipeHandle;
            CancelIoEx(handle, 0);
            DisconnectNamedPipe(handle);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { }
        try { pipe.Dispose(); } catch (IOException) { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CancelIoEx(Microsoft.Win32.SafeHandles.SafePipeHandle file, nint overlapped);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool DisconnectNamedPipe(Microsoft.Win32.SafeHandles.SafePipeHandle pipe);

    private void Serve(NamedPipeServerStream pipe, int pid, int session)
    {
        // The pipe is read synchronously on this thread: past the limit that read is cancelled here.
        var me = OpenThread(0x0001 /* THREAD_TERMINATE: what cancelling its I/O needs */, false, GetCurrentThreadId());
        var done = false;
        var limit = new Timer(_ =>
        {
            lock (pipe)
            {
                if (done) return;
                if (me != 0) CancelSynchronousIo(me);
                Drop(pipe);
            }
        }, null, ConnectionLimit, Timeout.InfiniteTimeSpan);
        try
        {
            using (pipe) Handle(new PipeClient(pipe, pid));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { /* the client let go */ }
        catch (Exception ex)
        {
            store.Note($"a request failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            lock (pipe)
            {
                done = true;
                limit.Dispose();
                if (me != 0) CloseHandle(me);
            }
            Let(session);
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern nint OpenThread(uint access, bool inherit, uint id);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CancelSynchronousIo(nint thread);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    /// <summary>The other end of a connection: what it says, who it is.</summary>
    internal interface IClient
    {
        int Pid { get; }
        /// <summary>The user's SID; null if they didn't allow even being identified.</summary>
        string? User { get; }
        (string Verb, string[] Fields)? Read();
        void Write(string verb, params string[] fields);
        /// <summary>Whether this user could open <paramref name="path"/> to change it themselves.</summary>
        bool CouldChange(string path);
        /// <summary>Whether this user is one of the PC's administrators (elevated now or not).</summary>
        bool IsAdministrator { get; }
        /// <summary>The Windows session the asking process runs in.</summary>
        int Session { get; }
    }

    private sealed class PipeClient(NamedPipeServerStream pipe, int pid) : IClient
    {
        public int Pid => pid;
        public int Session => Native.SessionOf(pid);

        public string? User
        {
            get
            {
                string? user = null;
                try { pipe.RunAsClient(() => user = WindowsIdentity.GetCurrent().User?.Value); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return user;
            }
        }

        public bool IsAdministrator
        {
            get
            {
                var admin = false;
                try { pipe.RunAsClient(() => admin = Native.InAdministrators()); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return admin;
            }
        }

        public (string Verb, string[] Fields)? Read() => P.Read(pipe);
        public void Write(string verb, params string[] fields) => P.Write(pipe, verb, fields);

        public bool CouldChange(string path)
        {
            var could = false;
            try { pipe.RunAsClient(() => could = Server.CouldChange(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return could;
        }
    }

    /// <summary>As whoever runs this now: opening it to write is allowed (in use by a running program counts: the right is there).</summary>
    internal static bool CouldChange(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33) { return true; } // sharing or lock violation: allowed, but busy
        catch (IOException) { return false; }
    }

    internal void Handle(IClient client)
    {
        if (client.Read() is not var (verb, fields)) return;
        var user = client.User;
        if (user is null)
        {
            client.Write(P.No, "Who's asking can't be told");
            return;
        }
        switch (verb, fields.Length)
        {
            case (P.Setup, 2):
                if (Vault.Exists(store)) { client.Write(P.No, "There's a vault already"); return; }
                // Whoever makes the vault holds the master password: not anyone who's signed in and asks first.
                if (!client.IsAdministrator) { client.Write(P.No, "Only an administrator's account can set up Magic dungeons"); return; }
                if ((Weak(fields[0]) ?? Weak(fields[1])) is { } weak) { client.Write(P.No, weak); return; }
                lock (guard.Gate)
                {
                    if (Vault.Exists(store)) { client.Write(P.No, "There's a vault already"); return; }
                    var (_, code) = Vault.Create(store, fields[0], fields[1]);
                    store.Note($"vault made by {user}");
                    client.Write(P.Ok, code);
                }
                return;
            case (P.Reset, 2 or 3):
                if (!Vault.Exists(store)) { client.Write(P.No, "There's no vault"); return; }
                Reset(client, user, fields);
                return;
            case (P.HelloSalt, 0):
                if (Vault.Exists(store) && Vault.Load(store).HelloSalt(user) is { } salt) client.Write(P.Ok, Convert.ToBase64String(salt));
                else client.Write(P.No, "Windows Hello isn't allowed for this account");
                return;
            case (P.HelloAdd, 3):
                AddHello(client, user, fields);
                return;
            case (P.HelloRemove, 0):
                lock (guard.Gate)
                {
                    var removed = Vault.Exists(store) && Vault.Load(store).RemoveHello(user);
                    if (removed) store.Note($"Windows Hello no longer allowed for {user}");
                    client.Write(P.Ok);
                }
                return;
            case (P.State, 1):
                client.Write(P.Ok, Normal(fields[0]) is { } path ? StateOf(path).ToString() : nameof(CellState.NotLocked));
                return;
            case (P.List, 0):
                client.Write(P.Ok, [.. store.Programs().SelectMany(p => new[] { p, StateOf(p).ToString() })]);
                return;
            case (P.Status, 0):
                {
                    var exists = Vault.Exists(store);
                    var hello = exists && Vault.Load(store).HelloSalt(user) is not null;
                    client.Write(P.Ok, exists ? P.Yes : P.Not, hello ? P.Yes : P.Not);
                }
                return;
            case (P.Hidden, 0):
                client.Write(P.Ok, [.. guard.OpenIn(client.Session).SelectMany(p => new[] { p.Key, string.Join(",", p.Value) })]);
                return;
            case (P.Show, 1):
                if (Normal(fields[0]) is not { } shown || !guard.OpenIn(client.Session).ContainsKey(shown))
                {
                    client.Write(P.No, "Not open here");
                    return;
                }
                using (var key = AskKey(client, user, Opening)) if (key is not null) client.Write(P.Ok);
                return;
            case (P.Run, 1):
                RunProgram(client, user, fields[0]);
                return;
            case (P.Lock or P.Free, 1):
                Change(client, user, verb, fields[0]);
                return;
            case (P.FreeAll, 0):
                FreeAll(client, user);
                return;
            default:
                client.Write(P.No, "Not a request");
                return;
        }
    }

    /// <summary>
    /// What opens a locked program, or shows one hidden: the everyday password (or Hello), never the
    /// master one. Its prompt is in the account of whoever started the program, where anything running
    /// could see what's typed: there, only what the master password can change again.
    /// </summary>
    internal static readonly string[] Opening = [P.Password];

    /// <summary>A program's state as told to clients: one that can't be looked at (its folder became a link, say) is missing.</summary>
    private CellState StateOf(string path)
    {
        try { return new Cell(store, path).State(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return CellState.Missing; }
    }

    /// <summary>Why a new password isn't taken (guessing is slowed, never stopped: a short one falls); null if it is.</summary>
    internal static string? Weak(string password) =>
        P.LongEnough(password) ? null : $"A password needs at least {P.ShortestPassword} characters";

    /// <summary>From a launcher: the key, then the program opened, then the process it started let in.</summary>
    private void RunProgram(IClient client, string user, string claimed)
    {
        var path = Normal(claimed);
        var process = Native.OpenProcess(Native.QueryLimited, false, client.Pid);
        var launcher = process == 0 ? null : Native.PathOf(process);
        if (process != 0) Native.CloseHandle(process);
        if (path is null || launcher is null || !string.Equals(path, Normal(launcher), StringComparison.OrdinalIgnoreCase)
            || !store.Programs().Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            client.Write(P.No, "Not a locked program's launcher");
            return;
        }
        path = store.Programs().First(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)); // as it was locked, however it was started
        var cell = new Cell(store, path);
        if (!Vault.Exists(store) || cell.State() == CellState.NotLocked)
        {
            client.Write(P.No, "Not locked");
            return;
        }
        using var key = AskKey(client, user, Opening);
        if (key is null) return;
        Guard.Session session;
        try { session = guard.Open(cell, key, user, client.Pid); }
        catch (Exception ex) when (Faults.OneProgram(ex))
        {
            store.Note($"couldn't open {path}: {ex.Message}");
            client.Write(P.No, "It couldn't be opened: " + ex.Message);
            return;
        }
        client.Write(P.Ok);
        if (client.Read() is (P.Started, [var number]) && int.TryParse(number, out var pid) && guard.Started(session, pid)) client.Write(P.Ok);
        else client.Write(P.No, "That isn't the program");
    }

    /// <summary>Locks a program, or sets it free: with the password, for an administrator's account or someone who could change it anyway.</summary>
    private void Change(IClient client, string user, string verb, string claimed)
    {
        if (Normal(claimed) is not { } path || path.IndexOf(':', 2) >= 0 /* a file's hidden stream */ || !File.Exists(path)
            || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Forbidden(path))
        {
            client.Write(P.No, "Not a program that can be locked");
            return;
        }
        // An administrator's account may change any program (Windows only asks them to confirm), so the
        // password is enough for theirs, elevated or not; a standard user's, only what they could change.
        if (!client.IsAdministrator && !client.CouldChange(path))
        {
            client.Write(P.No, "You can't change that program yourself: ask an administrator");
            return;
        }
        if (!Vault.Exists(store)) { client.Write(P.No, "There's no vault"); return; }
        var cell = new Cell(store, path);
        var state = cell.State();
        if (verb == P.Lock && state != CellState.NotLocked) { client.Write(P.No, "It's locked already"); return; }
        if (verb == P.Free && state == CellState.NotLocked) { client.Write(P.No, "It isn't locked"); return; }
        if (guard.IsOpen(path)) { client.Write(P.No, "It's open: close it first"); return; }
        using var key = AskKey(client, user);
        if (key is null) return;
        lock (guard.Gate)
        {
            try
            {
                if (verb == P.Lock) cell.Lock(Vault.Load(store));
                else
                {
                    cell.Recover(Vault.Load(store)); // an update or a deleted launcher set right first: what's freed is the newest
                    cell.Free(key, [user]);
                }
                store.Note($"{(verb == P.Lock ? "locked" : "set free")} {path}, by {user}");
                guard.WatchFiles();
                client.Write(P.Ok);
            }
            catch (Exception ex) when (Faults.OneProgram(ex))
            {
                store.Note($"couldn't {verb} {path}: {ex.Message}");
                try { cell.Recover(Vault.Load(store)); } catch (Exception again) when (Faults.OneProgram(again)) { }
                client.Write(P.No, ex.Message);
            }
        }
    }

    /// <summary>
    /// For HDE's uninstall: every locked program set free, as the asker could themselves see them free
    /// (no check of who could change them: the master password, the recovery code or Hello is the PC's
    /// own word). Open ones first closed: they're named, and nothing is asked until they are.
    /// </summary>
    private void FreeAll(IClient client, string user)
    {
        if (!Vault.Exists(store) || store.Programs().Count == 0) { client.Write(P.Ok); return; }
        if (store.Programs().Where(guard.IsOpen).ToArray() is { Length: > 0 } open) { client.Write(P.Busy, open); return; }
        using var key = AskKey(client, user, [P.Master, P.Recovery]);
        if (key is null) return;
        var busy = new List<string>();
        string? failed = null;
        lock (guard.Gate)
        {
            var vault = Vault.Load(store);
            foreach (var path in store.Programs())
            {
                if (guard.IsOpen(path)) { busy.Add(path); continue; } // opened while it was asked
                var cell = new Cell(store, path);
                try
                {
                    cell.Recover(vault); // a deleted or updated launcher set right first: what's freed is the original
                    cell.Free(key, [user]);
                    store.Note($"set free {path}, by {user}, for HDE's uninstall");
                }
                catch (Exception ex) when (Faults.OneProgram(ex))
                {
                    store.Note($"couldn't set free {path}: {ex.Message}");
                    try { cell.Recover(vault); } catch (Exception again) when (Faults.OneProgram(again)) { }
                    failed ??= $"{Path.GetFileName(path)}: {ex.Message}";
                }
            }
            guard.WatchFiles();
        }
        if (busy.Count > 0) client.Write(P.Busy, [.. busy]);
        else if (failed is not null) client.Write(P.No, failed);
        else client.Write(P.Ok);
    }

    /// <summary>
    /// Asks for the secret until it's right (the key), or the client gives up or asks too often (null).
    /// <paramref name="typed"/>: which typed ones are taken, if not the everyday and the master one.
    /// </summary>
    private RSA? AskKey(IClient client, string user, string[]? typed = null)
    {
        client.Write(P.Ask);
        for (var tries = 0; tries < 20; tries++)
        {
            if (client.Read() is not (P.Secret, [var kind, var secret])) return null;
            var (key, wait) = keys.Try(user, kind, secret, typed);
            if (key is not null) return key;
            client.Write(P.Wrong, wait.ToString());
        }
        return null;
    }

    /// <summary>A new everyday password: by the master password or the recovery code, or by Hello from an administrator's account.</summary>
    private void Reset(IClient client, string user, string[] fields)
    {
        var byHello = fields is [_, _, P.Hello];
        if (Weak(fields[1]) is { } weak)
        {
            client.Write(P.No, weak);
            return;
        }
        if (byHello && !client.IsAdministrator)
        {
            client.Write(P.No, "Only an administrator's Windows Hello can reset the password");
            return;
        }
        lock (guard.Gate)
        {
            var (right, wait) = keys.TryMaster(user, vault =>
            {
                if (!byHello) return vault.Reset(fields[0], fields[1]);
                try { return vault.ResetByHello(user, Convert.FromBase64String(fields[0]), fields[1]); }
                catch (FormatException) { return false; }
            });
            if (right) store.Note($"password reset by {user}{(byHello ? ", with Windows Hello" : "")}");
            if (right) client.Write(P.Ok); else client.Write(P.Wrong, wait.ToString());
        }
    }

    /// <summary>This account's Windows Hello allowed to open the vault, with the master password.</summary>
    private void AddHello(IClient client, string user, string[] fields)
    {
        if (!Vault.Exists(store)) { client.Write(P.No, "There's no vault"); return; }
        byte[] salt, signature;
        try { (salt, signature) = (Convert.FromBase64String(fields[1]), Convert.FromBase64String(fields[2])); }
        catch (FormatException) { client.Write(P.No, "Not a request"); return; }
        lock (guard.Gate)
        {
            var (right, wait) = keys.TryMaster(user, vault => vault.AddHello(fields[0], user, salt, signature));
            if (right) store.Note($"Windows Hello allowed for {user}");
            if (right) client.Write(P.Ok); else client.Write(P.Wrong, wait.ToString());
        }
    }

    /// <summary>A full, long path (as Windows names a running program); null if it isn't a local file's.</summary>
    internal static string? Normal(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path)) return null;
            var full = Path.GetFullPath(path);
            var buffer = new char[32768];
            var length = GetLongPathNameW(full, buffer, buffer.Length);
            return length > 0 && length < buffer.Length ? new string(buffer, 0, (int)length) : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>Windows' own programs, and HDE's.</summary>
    private static bool Forbidden(string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\";
        var hde = Path.GetDirectoryName(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('\\'))) + @"\";
        return path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
            || (File.Exists(Path.Combine(hde, P.Hde)) && path.StartsWith(hde, StringComparison.OrdinalIgnoreCase));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetLongPathNameW(string shortPath, [System.Runtime.InteropServices.Out] char[] longPath, int size);
}
