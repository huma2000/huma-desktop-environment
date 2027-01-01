using System.Diagnostics;
using System.Security.Cryptography;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard.Tests;

/// <summary>The guard's requests, as a client sends them, and the guard stopping starts that didn't come through a launcher.</summary>
[Collection("Guard")]
public class ServerTests
{
    /// <summary>A client that says what it's given, one line at a time, and keeps what it's answered.</summary>
    private sealed class Script(int pid, params (string, string[])[] lines) : Server.IClient
    {
        private readonly Queue<(string, string[])> _lines = new(lines);
        public List<(string Verb, string[] Fields)> Answers { get; } = [];
        public Func<(string, string[])?>? Then; // asked once the lines run out, after seeing the answers
        public int Pid => pid;
        public string? User { get; init; } = Kit.Me;
        public bool Writable { get; init; } = true;
        public bool IsAdministrator { get; init; }
        public int Session { get; init; } = Native.SessionOf(Environment.ProcessId);
        public (string Verb, string[] Fields)? Read() => _lines.Count > 0 ? _lines.Dequeue() : Then?.Invoke();
        public void Write(string verb, params string[] fields) => Answers.Add((verb, fields));
        public bool CouldChange(string path) => Writable;
        public string Last => Answers[^1].Verb;
    }

    private static (string, string[]) Line(string verb, params string[] fields) => (verb, fields);
    private static (string, string[]) Secret(string text) => (P.Secret, [P.Password, text]);

    private static (Server Server, Guard Guard) Make(Kit kit)
    {
        var keys = new Keys(kit.Store);
        var guard = new Guard(kit.Store, () => kit.Vault, keys);
        return (new Server(kit.Store, guard, keys, "unused"), guard);
    }

    [Fact]
    public void Setup_only_while_there_is_no_vault_and_only_by_an_administrators_account()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var again = new Script(1, Line(P.Setup, "everyday one", "master one")) { IsAdministrator = true };
        server.Handle(again);
        Assert.Equal(P.No, again.Last);
        var status = new Script(1, Line(P.Status));
        server.Handle(status);
        Assert.Equal([P.Yes, P.Not], status.Answers[0].Fields);

        File.Delete(kit.Store.VaultPath);
        status = new Script(1, Line(P.Status));
        server.Handle(status);
        Assert.Equal([P.Not, P.Not], status.Answers[0].Fields);

        // Not whoever is signed in and asks first: they'd hold the master password.
        var standard = new Script(1, Line(P.Setup, "everyday one", "master one"));
        server.Handle(standard);
        Assert.Equal(P.No, standard.Last);
        Assert.False(Vault.Exists(kit.Store));

        var weak = new Script(1, Line(P.Setup, "short", "master one")) { IsAdministrator = true };
        server.Handle(weak);
        Assert.Equal(P.No, weak.Last);
        Assert.False(Vault.Exists(kit.Store));

        var first = new Script(1, Line(P.Setup, "everyday one", "master one")) { IsAdministrator = true };
        server.Handle(first);
        Assert.Equal(P.Ok, first.Last);
        Assert.Matches("^([A-Z2-9]{4}-){7}[A-Z2-9]{4}$", first.Answers[0].Fields[0]);
    }

    [Fact]
    public void Nobody_unidentified_is_answered()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var client = new Script(1, Line(P.List)) { User = null };
        server.Handle(client);
        Assert.Equal(P.No, client.Last);
    }

    [Fact]
    public void Locking_needs_the_password_and_a_program_the_asker_could_change_or_an_administrators_account()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var app = kit.Program();

        var cannot = new Script(1, Line(P.Lock, app), Secret(Kit.Pass)) { Writable = false };
        server.Handle(cannot);
        Assert.Equal(P.No, cannot.Last);
        Assert.False(Launchers.IsOne(app));

        // Program Files: an administrator's account, not elevated, can't write there, and may lock it all the same.
        var other = kit.Program("other.exe");
        var admin = new Script(1, Line(P.Lock, other), Secret(Kit.Pass)) { Writable = false, IsAdministrator = true };
        server.Handle(admin);
        Assert.Equal(P.Ok, admin.Last);
        Assert.True(Launchers.IsOne(other));
        var freed = new Script(1, Line(P.Free, other), Secret(Kit.Pass)) { Writable = false, IsAdministrator = true };
        server.Handle(freed);
        Assert.Equal(P.Ok, freed.Last);
        Assert.True(Kit.Same(other, Kit.Ping));

        var wrong = new Script(1, Line(P.Lock, app), Secret("nope"));
        server.Handle(wrong);
        Assert.Equal([P.Ask, P.Wrong], wrong.Answers.Select(a => a.Verb));
        Assert.False(Launchers.IsOne(app));

        foreach (var forbidden in new[] { Path.Combine(Environment.SystemDirectory, "notepad.exe"), "relative.exe", @"\\server\share\x.exe", kit.In("store\\vault.json") })
        {
            var refused = new Script(1, Line(P.Lock, forbidden), Secret(Kit.Pass));
            server.Handle(refused);
            Assert.Equal(P.No, refused.Last);
        }

        var right = new Script(1, Line(P.Lock, app), Secret(Kit.Pass));
        server.Handle(right);
        Assert.Equal(P.Ok, right.Last);
        Assert.True(Launchers.IsOne(app));

        var state = new Script(1, Line(P.State, app));
        server.Handle(state);
        Assert.Equal("Locked", state.Answers[0].Fields[0]);
        var list = new Script(1, Line(P.List));
        server.Handle(list);
        Assert.Equal([app, "Locked"], list.Answers[0].Fields);

        var free = new Script(1, Line(P.Free, app), Secret(Kit.MasterPass)); // the master password does too
        server.Handle(free);
        Assert.Equal(P.Ok, free.Last);
        Assert.True(Kit.Same(app, Kit.Ping));
    }

    [Fact]
    public void A_program_updated_while_locked_is_set_free_as_the_update()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var app = kit.Program();
        new Cell(kit.Store, app).Lock(kit.Vault);
        File.Copy(Kit.Whoami, app, overwrite: true); // an installer, over the launcher

        var free = new Script(1, Line(P.Free, app), Secret(Kit.Pass));
        server.Handle(free);

        Assert.Equal(P.Ok, free.Last);
        Assert.True(Kit.Same(app, Kit.Whoami)); // not the version from before the update
    }

    [Fact]
    public void Guesses_sent_all_at_once_are_counted_one_by_one()
    {
        using var kit = new Kit();
        var keys = new Keys(kit.Store);
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i => keys.Try(Kit.Me, P.Password, $"guess {i}"));
        // Four tried (the fourth makes the next wait) and the rest turned away: not twelve counted,
        // which would make it a minute's wait, all tried before the first was counted.
        Assert.InRange(keys.Throttle.Wait(Kit.Me), 1, 4);
    }

    [Fact]
    public void Wrong_secrets_make_that_account_wait_longer_even_after_a_restart()
    {
        using var kit = new Kit();
        var path = kit.In("throttle.json");
        var now = DateTime.UtcNow;
        var throttle = new Throttle(path) { Now = () => now };
        const string other = "S-1-5-21-1-2-3-1001";
        for (var i = 0; i < 3; i++) throttle.Tried(Kit.Me, false);
        Assert.Equal(0, throttle.Wait(Kit.Me));
        var waits = new List<int>();
        for (var i = 0; i < 12; i++)
        {
            throttle.Tried(Kit.Me, false);
            waits.Add(throttle.Wait(Kit.Me));
        }
        Assert.Equal([1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 900, 900], waits);
        Assert.Equal(0, throttle.Wait(other)); // one account's wrong guesses don't keep another out

        // Kept: the guard started again still makes it wait.
        var restarted = new Throttle(path) { Now = () => now };
        Assert.Equal(900, restarted.Wait(Kit.Me));

        now = now.AddSeconds(901);
        Assert.Equal(0, restarted.Wait(Kit.Me));
        restarted.Tried(Kit.Me, false);
        Assert.Equal(900, restarted.Wait(Kit.Me)); // still counted: the next wrong one waits as long
        restarted.Tried(Kit.Me, true);
        restarted.Tried(Kit.Me, false);
        Assert.Equal(0, restarted.Wait(Kit.Me)); // the right one starts it again

        for (var i = 0; i < 5; i++) restarted.Tried(other, false);
        now = now.AddDays(1).AddSeconds(1);
        restarted.Tried(other, false);
        Assert.Equal(0, restarted.Wait(other)); // a day without a wrong one: forgotten
    }

    [Fact]
    public void While_waiting_a_secret_is_not_even_tried()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var app = kit.Program();
        var client = new Script(1, Line(P.Lock, app), Secret("1"), Secret("2"), Secret("3"), Secret("4"), Secret(Kit.Pass));
        server.Handle(client);
        Assert.Equal([P.Ask, P.Wrong, P.Wrong, P.Wrong, P.Wrong, P.Wrong], client.Answers.Select(a => a.Verb));
        Assert.Equal("1", client.Answers[4].Fields[0]); // the fourth wrong one: a second's wait
        Assert.False(Launchers.IsOne(app)); // the right one came too soon
    }

    [Fact]
    public void Reset_needs_the_master_password_or_the_recovery_code()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var wrong = new Script(1, Line(P.Reset, Kit.Pass, "new password"));
        server.Handle(wrong);
        Assert.Equal(P.Wrong, wrong.Last);
        var weak = new Script(1, Line(P.Reset, kit.Recovery, "new"));
        server.Handle(weak);
        Assert.Equal(P.No, weak.Last);
        var right = new Script(1, Line(P.Reset, kit.Recovery, "new password"));
        server.Handle(right);
        Assert.Equal(P.Ok, right.Last);
        Assert.NotNull(kit.Vault.Open("new password", P.Password));
    }

    [Fact]
    public void Only_a_locked_programs_own_launcher_is_answered()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        var app = kit.Program();
        new Cell(kit.Store, app).Lock(kit.Vault);
        // This test process isn't the launcher.
        var impostor = new Script(Environment.ProcessId, Line(P.Run, app));
        server.Handle(impostor);
        Assert.Equal(P.No, impostor.Last);
        // A copy of the launcher elsewhere opens nothing.
        var copy = Path.Combine(Directory.CreateDirectory(kit.In("elsewhere")).FullName, "app.exe");
        File.Copy(app, copy);
        using var copied = Kit.Begin(copy, "wait 5000");
        var elsewhere = new Script(copied.Id, Line(P.Run, copy));
        server.Handle(elsewhere);
        Assert.Equal(P.No, elsewhere.Last);
    }

    [Fact]
    public void A_launcher_with_the_password_opens_it_and_any_other_start_is_stopped_until_it_is_closed()
    {
        using var kit = new Kit();
        var (server, guard) = Make(kit);
        var stopped = new List<(int Pid, double Ms)>();
        guard.Held += (_, pid, _, ms) => { lock (stopped) stopped.Add((pid, ms)); };
        var app = kit.Program();
        new Cell(kit.Store, app).Lock(kit.Vault);

        // The launcher, running from the program's place: the guard sees it's that program's.
        using var launcher = Kit.Begin(app, "wait 30000");
        // The master password isn't taken: typed in whoever started it's account, where anything running could see it.
        var opening = new Script(launcher.Id, Line(P.Run, app), Secret(Kit.MasterPass), Secret(Kit.Pass));
        // It can't hand over a process that isn't its child.
        opening.Then = () => opening.Answers.Count(a => a.Verb == P.Ok) == 1 ? Line(P.Started, Environment.ProcessId.ToString()) : null;
        var old = Guard.PendingLimit;
        Guard.PendingLimit = TimeSpan.FromSeconds(3);
        try
        {
            server.Handle(opening);
            Assert.Equal([P.Ask, P.Wrong, P.Ok, P.No], opening.Answers.Select(a => a.Verb));
            Assert.Equal(CellState.Open, new Cell(kit.Store, app).State());
            Assert.True(guard.IsOpen(app));

            // Started from outside while open: stopped at once.
            var times = new List<long>();
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    using var outside = Kit.Begin(app, "wait 10000");
                    Assert.True(outside.WaitForExit(3000));
                    Assert.Equal(1223, outside.ExitCode);
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5) { } // Windows' answer to who started it, when it's ended that soon
            }
            Kit.Wait(() => { lock (stopped) return stopped.Count == 3; });
            lock (stopped) Assert.Equal(3, stopped.Count);
            lock (stopped) Assert.All(stopped, s => Assert.True(s.Ms < 500, $"stopped after {s.Ms} ms"));

            // The program never handed over: after the time allowed, it's closed and locked again.
            Kit.Wait(() => !guard.IsOpen(app), 8000);
            Assert.False(guard.IsOpen(app));
            Kit.Wait(() => new Cell(kit.Store, app).State() == CellState.Locked);
            Assert.Equal(CellState.Locked, new Cell(kit.Store, app).State());
            Assert.True(kit.Whole(app, Kit.Ping));
        }
        finally { Guard.PendingLimit = old; }
    }

    [Fact]
    public void A_start_while_it_is_open_is_held_and_its_user_asked()
    {
        using var kit = new Kit();
        var (_, guard) = Make(kit);
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        var asked = new List<string?>();
        var answers = new Queue<string?>();
        var old = Guard.Prompter;
        Guard.Prompter = (_, program, again) =>
        {
            lock (asked) asked.Add(again);
            Assert.Equal(app, program);
            lock (answers) return answers.Count > 0 ? answers.Dequeue() : null;
        };
        try
        {
            using (var key = kit.Key) guard.Open(cell, key, Kit.Me, 4); // a launcher that isn't this test (whose starts it would take for its own)

            // The right password: it goes on, as if its launcher had asked.
            answers.Enqueue(P.Line(P.Secret, P.Password, Kit.MasterPass).TrimEnd('\n')); // nor here
            answers.Enqueue(P.Line(P.Secret, P.Password, Kit.Pass).TrimEnd('\n'));
            using (var allowed = Kit.Begin(app, "wait 800"))
            {
                Assert.True(allowed.WaitForExit(10000));
                Assert.Equal(0, allowed.ExitCode);
            }
            lock (asked) Assert.Equal([null, "0"], asked); // asked again after the wrong one

            // Given up: ended.
            asked.Clear();
            using (var refused = Kit.Begin(app, "wait 5000"))
            {
                Assert.True(refused.WaitForExit(10000));
                Assert.Equal(1223, refused.ExitCode);
            }
            lock (asked) Assert.Single(asked);
        }
        finally
        {
            Guard.Prompter = old;
            guard.Stop();
        }
        Assert.Equal(CellState.Locked, cell.State());
    }

    [Fact]
    public void When_Windows_locks_the_hider_is_started_once_and_told_what_is_open_and_what_may_be_shown()
    {
        using var kit = new Kit();
        var (server, guard) = Make(kit);
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        var here = Native.SessionOf(Environment.ProcessId);
        var (oldPrompter, oldHider) = (Guard.Prompter, Guard.Hider);
        var hidersStarted = new List<int>();
        Guard.Prompter = (_, _, _) => P.Line(P.Secret, P.Password, Kit.Pass).TrimEnd('\n');
        Guard.Hider = session =>
        {
            lock (hidersStarted) hidersStarted.Add(session);
            return Native.OpenProcess(Native.Synchronize, false, Environment.ProcessId); // a hider that's still running
        };
        try
        {
            guard.Locked(here);
            Assert.Empty(hidersStarted); // nothing open: nothing to hide

            using (var key = kit.Key) guard.Open(cell, key, Kit.Me, 4);
            using var running = Kit.Begin(app, "wait 8000"); // held, asked, let in: its own session
            var deadline = Stopwatch.StartNew();
            while (guard.OpenIn(here).Count == 0 && deadline.ElapsedMilliseconds < 5000) Thread.Sleep(20);
            Assert.Contains(running.Id, guard.OpenIn(here)[app]); // with its console's host, which Windows starts in its job
            Assert.Empty(guard.OpenIn(here + 1000)); // not in another Windows session

            guard.Locked(here);
            guard.Locked(here); // the hider is still running: not started again
            Assert.Equal([here], hidersStarted);

            var asked = new Script(1, Line(P.Hidden));
            server.Handle(asked);
            Assert.Equal(P.Ok, asked.Answers[0].Verb);
            Assert.Equal(app, asked.Answers[0].Fields[0]);
            Assert.Contains(running.Id.ToString(), asked.Answers[0].Fields[1].Split(','));

            var show = new Script(1, Line(P.Show, app), Secret(Kit.MasterPass), Secret(Kit.Pass)); // nor here
            server.Handle(show);
            Assert.Equal([P.Ask, P.Wrong, P.Ok], show.Answers.Select(a => a.Verb));

            var elsewhere = new Script(1, Line(P.Show, app), Secret(Kit.Pass)) { Session = here + 1000 };
            server.Handle(elsewhere);
            Assert.Equal(P.No, elsewhere.Last);

            running.Kill();
        }
        finally
        {
            (Guard.Prompter, Guard.Hider) = (oldPrompter, oldHider);
            guard.Stop();
        }
    }

    [Fact]
    public void Windows_Hello_is_allowed_by_the_master_password_and_resets_only_for_administrators()
    {
        using var kit = new Kit();
        var (server, _) = Make(kit);
        string salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), signature = Convert.ToBase64String(RandomNumberGenerator.GetBytes(256));
        var none = new Script(1, Line(P.HelloSalt));
        server.Handle(none);
        Assert.Equal(P.No, none.Last);

        var wrong = new Script(1, Line(P.HelloAdd, Kit.Pass, salt, signature));
        server.Handle(wrong);
        Assert.Equal(P.Wrong, wrong.Last);
        var add = new Script(1, Line(P.HelloAdd, Kit.MasterPass, salt, signature));
        server.Handle(add);
        Assert.Equal(P.Ok, add.Last);
        var some = new Script(1, Line(P.HelloSalt));
        server.Handle(some);
        Assert.Equal(salt, some.Answers[0].Fields[0]);
        var status = new Script(1, Line(P.Status));
        server.Handle(status);
        Assert.Equal([P.Yes, P.Yes], status.Answers[0].Fields);

        // A launcher's key, by Hello.
        var app = kit.Program();
        var locking = new Script(1, Line(P.Lock, app), (P.Secret, [P.Hello, signature]));
        server.Handle(locking);
        Assert.Equal(P.Ok, locking.Last);

        var notAdmin = new Script(1, Line(P.Reset, signature, "new password", P.Hello));
        server.Handle(notAdmin);
        Assert.Equal(P.No, notAdmin.Last);
        var admin = new Script(1, Line(P.Reset, signature, "new password", P.Hello)) { IsAdministrator = true };
        server.Handle(admin);
        Assert.Equal(P.Ok, admin.Last);
        Assert.NotNull(kit.Vault.Open("new password", P.Password));

        var remove = new Script(1, Line(P.HelloRemove));
        server.Handle(remove);
        Assert.Null(kit.Vault.HelloSalt(Kit.Me));
    }

    [Fact]
    public void A_program_open_can_not_be_set_free()
    {
        using var kit = new Kit();
        var (server, guard) = Make(kit);
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        using (var key = kit.Key) guard.Open(cell, key, Kit.Me, Environment.ProcessId);
        var free = new Script(1, Line(P.Free, app), Secret(Kit.Pass));
        server.Handle(free);
        Assert.Equal(P.No, free.Last);
        guard.Stop();
        Assert.Equal(CellState.Locked, cell.State());
    }

    [Fact]
    public void For_the_uninstall_everything_is_set_free_once_nothing_is_open_and_only_by_the_master_password_the_code_or_Hello()
    {
        using var kit = new Kit();
        var (server, guard) = Make(kit);
        var none = new Script(1, Line(P.FreeAll));
        server.Handle(none);
        Assert.Equal([P.Ok], none.Answers.Select(a => a.Verb)); // nothing locked: nothing asked

        var app = kit.Program();
        var other = kit.Program("other.exe");
        var gone = kit.Program("gone.exe");
        foreach (var program in new[] { app, other, gone }) new Cell(kit.Store, program).Lock(kit.Vault);
        File.Delete(gone); // its launcher deleted: still set free, from its encrypted original

        var cell = new Cell(kit.Store, app);
        using (var key = kit.Key) guard.Open(cell, key, Kit.Me, Environment.ProcessId);
        var busy = new Script(1, Line(P.FreeAll), Secret(Kit.MasterPass));
        server.Handle(busy);
        Assert.Equal(P.Busy, busy.Answers[0].Verb); // named, and nothing asked
        Assert.Equal([app], busy.Answers[0].Fields);
        guard.Stop();

        var everyday = new Script(1, Line(P.FreeAll), Secret(Kit.Pass)); // the everyday password isn't enough
        server.Handle(everyday);
        Assert.Equal([P.Ask, P.Wrong], everyday.Answers.Select(a => a.Verb));
        Assert.Equal(3, kit.Store.Programs().Count);

        var code = new Script(1, Line(P.FreeAll), Secret(kit.Recovery.ToLowerInvariant().Replace("-", " "))) { Writable = false };
        server.Handle(code);
        Assert.Equal([P.Ask, P.Ok], code.Answers.Select(a => a.Verb));
        Assert.Empty(kit.Store.Programs());
        foreach (var program in new[] { app, other, gone }) Assert.True(Kit.Same(program, Kit.Ping), program);
        Assert.Empty(Directory.GetFiles(kit.In("store\\cells")));
    }

    [Fact]
    public void A_launcher_updated_or_deleted_is_set_right_within_seconds()
    {
        using var kit = new Kit();
        var app = kit.Program();
        new Cell(kit.Store, app).Lock(kit.Vault);
        var guard = new Guard(kit.Store, () => kit.Vault, new Keys(kit.Store));
        var old = Guard.Settle;
        Guard.Settle = TimeSpan.FromMilliseconds(300);
        try
        {
            guard.WatchFiles();
            File.Copy(Kit.Whoami, app, overwrite: true); // an installer, over the launcher
            Kit.Wait(() => Launchers.IsOne(app), 6000);
            Assert.True(Launchers.IsOne(app));
            Assert.True(kit.Whole(app, Kit.Whoami));

            File.Delete(app);
            Kit.Wait(() => File.Exists(app), 6000);
            Assert.Equal(CellState.Locked, new Cell(kit.Store, app).State());
        }
        finally
        {
            guard.Stop();
            Guard.Settle = old;
        }
    }

    [Fact]
    public void After_a_restart_everything_is_locked_again()
    {
        using var kit = new Kit();
        var app = kit.Program();
        var cell = new Cell(kit.Store, app);
        cell.Lock(kit.Vault);
        using (var key = kit.Key) cell.Open(key, [Kit.Me]);
        new Guard(kit.Store, () => kit.Vault, new Keys(kit.Store)).RecoverAll();
        Assert.Equal(CellState.Locked, cell.State());
    }

    [Fact]
    public void Who_could_change_a_file_is_told_by_its_permissions()
    {
        using var kit = new Kit();
        var mine = kit.In("mine.exe");
        File.WriteAllBytes(mine, [1]);
        Assert.True(Server.CouldChange(mine));
        using (File.Open(mine, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.True(Server.CouldChange(mine)); // busy, but allowed
        var closed = kit.In("closed.exe");
        File.WriteAllBytes(closed, [1]);
        Acl.Set(closed, $"D:P(A;;{Acl.ReadAndRun};;;{Kit.Me})");
        Assert.False(Server.CouldChange(closed));
        Assert.False(Server.CouldChange(kit.In("missing.exe")));
    }

    [Fact]
    public void Paths_are_full_and_long_and_never_on_the_network()
    {
        Assert.Null(Server.Normal("app.exe"));
        Assert.Null(Server.Normal(@"\\server\share\app.exe"));
        Assert.Equal(Environment.SystemDirectory + @"\PING.EXE", Server.Normal(Environment.SystemDirectory + @"\.\PING.EXE"), StringComparer.OrdinalIgnoreCase);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var buffer = new char[260];
        var length = GetShortPathNameW(programFiles, buffer, buffer.Length);
        var shortName = new string(buffer, 0, (int)length);
        if (length > 0 && !shortName.Equals(programFiles, StringComparison.OrdinalIgnoreCase)) // a drive may keep no short names
            Assert.Equal(programFiles, Server.Normal(shortName), StringComparer.OrdinalIgnoreCase);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetShortPathNameW(string path, char[] shortPath, int size);

    [Fact]
    public void Lines_carry_any_text()
    {
        var line = P.Line(P.Secret, P.Password, "tab\there\nnewline é 🗝");
        Assert.Single(line, c => c == '\n');
        var (verb, fields) = P.Parse(line.TrimEnd('\n'))!.Value;
        Assert.Equal(P.Secret, verb);
        Assert.Equal([P.Password, "tab\there\nnewline é 🗝"], fields);
        Assert.Null(P.Parse("verb\tnot base64!"));
        using var stream = new MemoryStream(new byte[P.LongestLine + 10]);
        Assert.Null(P.Read(stream)); // no end of line in time
    }
}
