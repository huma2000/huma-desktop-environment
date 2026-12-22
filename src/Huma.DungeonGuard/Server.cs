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
/// program is locked or set free only for someone who could change it themselves.
/// </summary>
internal sealed class Server(Store store, Guard guard, string pipeName = P.Pipe)
{
    /// <summary>
    /// Owned by SYSTEM, which is how clients tell it's the guard's. Users may talk, not make instances
    /// of their own (0x12019b: read and write, no FILE_CREATE_PIPE_INSTANCE); nothing from the network.
    /// </summary>
    private const string PipeAccess = "O:SYD:P(A;;GA;;;SY)(A;;0x12019b;;;AU)(D;;GA;;;NU)";

    /// <summary>Ended by the guard if a client keeps it longer (a launcher waits while its prompt is open).</summary>
    public static TimeSpan ConnectionLimit = TimeSpan.FromMinutes(10);

    private readonly Throttle _throttle = new();
    private volatile bool _stopping;
    private Thread? _listener;
    private NamedPipeServerStream? _waiting;

    public void Start()
    {
        _listener = new Thread(Listen) { IsBackground = true, Name = "Magic dungeons' pipe" };
        _listener.Start();
    }

    public void Stop()
    {
        _stopping = true;
        try { _waiting?.Dispose(); } catch (IOException) { }
        _listener?.Join(2000);
    }

    private void Listen()
    {
        var security = new PipeSecurity();
        security.SetSecurityDescriptorSddlForm(PipeAccess);
        var first = true;
        while (!_stopping)
        {
            NamedPipeServerStream pipe;
            try
            {
                // The first one must be the first of its name: if a program took the name before the guard
                // started, it's noted (clients don't talk to it anyway: it isn't the installed guard).
                pipe = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 32, PipeTransmissionMode.Byte,
                    first ? PipeOptions.FirstPipeInstance : PipeOptions.None, 0, 0, security);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                store.Note($"couldn't make the pipe ({(first ? "someone else had made it first" : ex.Message)})");
                first = false;
                Thread.Sleep(1000);
                continue;
            }
            first = false;
            _waiting = pipe;
            try { pipe.WaitForConnection(); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                pipe.Dispose();
                continue;
            }
            new Thread(() => Serve(pipe)) { IsBackground = true }.Start();
        }
    }

    private void Serve(NamedPipeServerStream pipe)
    {
        using var limit = new Timer(_ => pipe.Dispose(), null, ConnectionLimit, Timeout.InfiniteTimeSpan);
        try
        {
            using (pipe)
            {
                if (!AdminProtocol.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid)) return;
                Handle(new PipeClient(pipe, (int)pid));
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { /* the client let go */ }
        catch (Exception ex)
        {
            store.Note($"a request failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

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
    }

    private sealed class PipeClient(NamedPipeServerStream pipe, int pid) : IClient
    {
        public int Pid => pid;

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
                lock (guard.Gate)
                {
                    var (_, code) = Vault.Create(store, fields[0], fields[1]);
                    store.Note($"vault made by {user}");
                    client.Write(P.Ok, code);
                }
                return;
            case (P.Reset, 2):
                if (!Vault.Exists(store)) { client.Write(P.No, "There's no vault"); return; }
                if (_throttle.Wait is var wait and > 0) { client.Write(P.Wrong, wait.ToString()); return; }
                lock (guard.Gate)
                {
                    var done = Vault.Load(store).Reset(fields[0], fields[1]);
                    _throttle.Tried(done);
                    store.Note(done ? $"password reset by {user}" : $"a wrong master password or code from {user}");
                    if (done) client.Write(P.Ok); else client.Write(P.Wrong, _throttle.Wait.ToString());
                }
                return;
            case (P.State, 1):
                client.Write(P.Ok, Normal(fields[0]) is { } path ? new Cell(store, path).State().ToString() : nameof(CellState.NotLocked));
                return;
            case (P.List, 0):
                client.Write(P.Ok, [.. store.Programs().SelectMany(p => new[] { p, new Cell(store, p).State().ToString() })]);
                return;
            case (P.Run, 1):
                RunProgram(client, user, fields[0]);
                return;
            case (P.Lock or P.Free, 1):
                Change(client, user, verb, fields[0]);
                return;
            default:
                client.Write(P.No, "Not a request");
                return;
        }
    }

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
        var cell = new Cell(store, path);
        if (!Vault.Exists(store) || cell.State() == CellState.NotLocked)
        {
            client.Write(P.No, "Not locked");
            return;
        }
        using var key = AskKey(client, user, [P.Password, P.Master]);
        if (key is null) return;
        Guard.Session session;
        try { session = guard.Open(cell, key, user, client.Pid); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.ComponentModel.Win32Exception)
        {
            store.Note($"couldn't open {path}: {ex.Message}");
            client.Write(P.No, "It couldn't be opened: " + ex.Message);
            return;
        }
        client.Write(P.Ok);
        if (client.Read() is (P.Started, [var number]) && int.TryParse(number, out var pid) && guard.Started(session, pid)) client.Write(P.Ok);
        else client.Write(P.No, "That isn't the program");
    }

    /// <summary>Locks a program, or sets it free: with the password, and only if the asker could change it anyway.</summary>
    private void Change(IClient client, string user, string verb, string claimed)
    {
        if (Normal(claimed) is not { } path || !File.Exists(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Forbidden(path))
        {
            client.Write(P.No, "Not a program that can be locked");
            return;
        }
        if (!client.CouldChange(path))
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
        using var key = AskKey(client, user, [P.Password, P.Master]);
        if (key is null) return;
        lock (guard.Gate)
        {
            try
            {
                if (verb == P.Lock) cell.Lock(Vault.Load(store));
                else cell.Free(key, [user]);
                store.Note($"{(verb == P.Lock ? "locked" : "set free")} {path}, by {user}");
                guard.WatchFiles();
                client.Write(P.Ok);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                store.Note($"couldn't {verb} {path}: {ex.Message}");
                try { cell.Recover(Vault.Load(store)); } catch (Exception again) when (again is IOException or UnauthorizedAccessException or CryptographicException) { }
                client.Write(P.No, ex.Message);
            }
        }
    }

    /// <summary>Asks for the secret until it's right (the key), or the client gives up or asks too often (null).</summary>
    private RSA? AskKey(IClient client, string user, string[] kinds)
    {
        client.Write(P.Ask);
        for (var tries = 0; tries < 20; tries++)
        {
            if (client.Read() is not (P.Secret, [_, var secret])) return null;
            if (_throttle.Wait is var wait and > 0)
            {
                client.Write(P.Wrong, wait.ToString());
                continue;
            }
            var key = Vault.Load(store).Open(secret, kinds);
            _throttle.Tried(key is not null);
            if (key is not null) return key;
            store.Note($"a wrong password from {user}");
            client.Write(P.Wrong, _throttle.Wait.ToString());
        }
        return null;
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

/// <summary>
/// Wrong secrets make the next try wait: none for the first three, then 1, 2, 4… up to 30 seconds,
/// for everyone (the guard is the only way to the vault, so it's the only place to slow guessing).
/// </summary>
internal sealed class Throttle
{
    private int _wrong;
    private DateTime _until = DateTime.MinValue;
    public Func<DateTime> Now = () => DateTime.UtcNow;

    /// <summary>Seconds still to wait before the next try.</summary>
    public int Wait { get { lock (this) return Math.Max(0, (int)Math.Ceiling((_until - Now()).TotalSeconds)); } }

    public void Tried(bool right)
    {
        lock (this)
        {
            if (right)
            {
                _wrong = 0;
                _until = DateTime.MinValue;
                return;
            }
            _wrong++;
            if (_wrong > 3) _until = Now().AddSeconds(Math.Min(30, 1 << Math.Min(_wrong - 4, 5)));
        }
    }
}
