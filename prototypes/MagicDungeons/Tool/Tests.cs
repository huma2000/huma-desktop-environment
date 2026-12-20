using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Dungeons;

/// <summary>What the prototype has to show, on throwaway programs in a folder of their own (v1.exe, v2.exe; a browser's copy if given).</summary>
internal static class Tests
{
    private const string Pass = "correct horse", MasterPass = "the master one";
    private static string _folder = "", _answers = "";
    private static int _failed, _passed;

    public static int Run(string folder, string[] more)
    {
        _folder = Path.GetFullPath(folder);
        _answers = Path.Combine(_folder, "answers.txt");
        Environment.SetEnvironmentVariable("DUNGEON_HOME", Path.Combine(_folder, "home"));
        Environment.SetEnvironmentVariable("DUNGEON_ANSWERS", _answers);
        Directory.CreateDirectory(Vault.Home);
        File.WriteAllText(Path.Combine(Vault.Home, "tool.txt"), Environment.ProcessPath);
        var (vault, code) = Vault.Create(Pass, MasterPass);

        Part("Passwords", () => Passwords(code));
        Part("Encryption", () => Encryption(vault));
        Part("Locking and opening", () => Opening(vault));
        Part("Getting around it", () => Around(vault));
        Part("While it's open", () => WhileOpen(vault));
        Part("Crashes", () => Crashes(vault));
        Part("Updates", () => Updates(vault));
        if (more.Length > 0) Part("A browser", () => Browser(vault, more[0]));
        Console.WriteLine($"\n{_passed} passed, {_failed} failed");
        return _failed;
    }

    private static void Passwords(string code)
    {
        var vault = Vault.Load();
        var one = Stopwatch.StartNew();
        Check("the password opens it", vault.Open(Pass, Vault.Password) is not null);
        Console.WriteLine($"       ({one.ElapsedMilliseconds} ms a try)");
        Check("a wrong one doesn't", vault.Open("correct horsf", Vault.Password) is null);
        Check("the everyday password can't reset itself", !vault.Reset(Pass, "other"));
        Check("the master one resets it", vault.Reset(MasterPass, "other") && Vault.Load().Open("other", Vault.Password) is not null && Vault.Load().Open(Pass, Vault.Password) is null);
        Check("the recovery code resets it, typed any way", vault.Reset(code.ToLowerInvariant().Replace("-", " "), Pass) && Vault.Load().Open(Pass, Vault.Password) is not null);
        var kept = File.ReadAllText(Path.Combine(Vault.Home, "vault.json"));
        Check("no password or code is kept", !kept.Contains(Pass) && !kept.Contains(MasterPass) && !kept.Contains(code));
    }

    private static void Encryption(Vault vault)
    {
        string plain = In("plain.bin"), cipher = In("cipher.bin"), back = In("back.bin");
        using RSA lockKey = vault.PublicKey(), openKey = Vault.Load().Open(Pass, Vault.Password)!;
        foreach (var size in new[] { 0, 1, (1 << 20) - 1, 1 << 20, (1 << 20) + 1, 5_000_000 })
        {
            File.WriteAllBytes(plain, RandomNumberGenerator.GetBytes(size));
            Sealed.Write(plain, cipher, lockKey);
            Sealed.Read(cipher, back, openKey);
            Check($"{size:N0} bytes come back the same", Same(plain, back));
        }
        var good = File.ReadAllBytes(cipher);
        foreach (var (what, change) in new (string, Func<byte[]>)[]
        {
            ("a changed byte", () => With(good, good.Length / 2)), ("a changed header", () => With(good, 20)), ("a changed ending", () => With(good, good.Length - 1)),
            ("one cut short", () => good[..^((1 << 20) + 16)]),
            ("pieces in another order", () => { var b = (byte[])good.Clone(); int at = 9 + 8 + 32 + 384, p = (1 << 20) + 16; good.AsSpan(at, p).CopyTo(b.AsSpan(at + p)); good.AsSpan(at + p, p).CopyTo(b.AsSpan(at)); return b; }),
        })
        {
            File.WriteAllBytes(cipher, change());
            Check($"{what} is refused", Throws(() => Sealed.Read(cipher, null, openKey)));
        }
    }

    private static void Opening(Vault vault)
    {
        var app = Fresh("open", "app.exe");
        Check("before: it runs", Start(app, "version") is (7, "version one"));
        new Cell(app).Lock(vault);
        Check("locked", new Cell(app).State() == CellState.Locked);
        Check("only the launcher and the encrypted file are left", Names(app) == "app.exe, app.exe.dungeon");
        Check("the launcher says it's the same program", FileVersionInfo.GetVersionInfo(app).OriginalFilename == FileVersionInfo.GetVersionInfo(In("v1.exe")).OriginalFilename);
        Answers();
        Check("without the password it doesn't run", Start(app, "version") is (1223, _));
        Answers("wrong");
        Check("with a wrong one neither", Start(app, "version") is (1223, _));
        Answers(Pass);
        var one = Stopwatch.StartNew();
        Check("with the password it runs, with its exit code", Start(app, "version") is (7, "version one"));
        Console.WriteLine($"       ({one.ElapsedMilliseconds} ms in all)");
        Check("and is locked again after", new Cell(app).State() == CellState.Locked && Names(app) == "app.exe, app.exe.dungeon");
        Answers();
        Check("the next time it asks again", Start(app, "version") is (1223, _));
        Answers(Pass);
        var (exit, said) = Start(app, "echo \"two words\" a\\\"b \"c:\\x y\\\\\" é", "from outside", In("v2.exe")[..^7]);
        Check("arguments, input and folder arrive as given", exit == 3 && said.ReplaceLineEndings("|") == $"[two words]|[a\"b]|[c:\\x y\\]|[é]|in:from outside|cwd:{_folder}");
        using var key = vault.Open(Pass, Vault.Password) ?? Vault.Load().Open(Pass, Vault.Password)!;
        new Cell(app).Free(key);
        Check("set free, it's exactly what it was", Same(app, In("v1.exe")) && Names(app) == "app.exe");
    }

    private static void Around(Vault vault)
    {
        var app = Fresh("around", "app.exe");
        new Cell(app).Lock(vault);
        Answers(Pass, Pass, Pass);
        File.Copy(app + ".dungeon", In(@"around\stolen.exe"));
        Check("the encrypted file doesn't run, renamed", Throws(() => Start(In(@"around\stolen.exe"), "version")));
        Directory.CreateDirectory(In("elsewhere"));
        File.Copy(app, In(@"elsewhere\app.exe"));
        Check("a copy of the launcher opens nothing", Start(In(@"elsewhere\app.exe"), "version") is (5, _));
        var bytes = File.ReadAllBytes(app + ".dungeon");
        Check("nothing of the program can be read in it", bytes.AsSpan().IndexOf("This program cannot be run"u8) < 0 && bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes("version one")) < 0);
        File.Move(app, In(@"around\renamed.exe"));
        Check("the launcher renamed opens nothing", Start(In(@"around\renamed.exe"), "version") is (5, _));
        new Cell(app).Recover(vault);
        Answers(Pass);
        Check("the launcher deleted, it's put back and it opens", Start(app, "version") is (7, "version one"));
        File.Move(In(@"home\vault.json"), In(@"home\vault.away"));
        Check("without the vault nothing opens it", Start(app, "version").Exit is not 7);
        File.Move(In(@"home\vault.away"), In(@"home\vault.json"));
    }

    private static void WhileOpen(Vault vault)
    {
        var app = Fresh("while", "app.exe");
        new Cell(app).Lock(vault);
        var ran = new List<long>();
        Answers(Pass);
        File.Delete(In(@"home\log.txt"));
        using (var first = Begin(app, $"work \"{In("first.txt")}\" 12000 child"))
        {
            Wait(() => File.Exists(In("first.txt.child")), 8000);
            Thread.Sleep(500);
            Check("it starts itself without being asked for", Log().Count(l => l.EndsWith("asked")) == 1);
            for (var i = 0; i < 5; i++)
            {
                var mark = In($"other{i}.txt");
                var exit = 5; // Windows says "access denied" to who starts it when it's ended that soon
                try
                {
                    using var other = Begin(app, $"work \"{mark}\" 3000"); // no answers: given up
                    other.WaitForExit();
                    exit = other.ExitCode;
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5) { }
                ran.Add(File.Exists(mark) ? new FileInfo(mark).Length : 0);
                Check($"started again: it asks and, given up, ends ({i + 1})", exit is 1223 or 5);
            }
            Console.WriteLine($"       (what each wrote before it was stopped, of some 190 bytes: {string.Join(", ", ran)})");
            Answers(Pass);
            using var allowed = Begin(app, $"work \"{In("allowed.txt")}\" 300");
            allowed.WaitForExit();
            Check("started again with the password: it goes on", allowed.ExitCode == 0 && new FileInfo(In("allowed.txt")).Length > 5);
            first.WaitForExit();
        }
        Wait(() => new Cell(app).State() == CellState.Locked, 5000);
        Check("closed, it's locked", new Cell(app).State() == CellState.Locked);
        foreach (var line in Log().Where(l => l.Contains("stopped"))) Console.WriteLine("       " + line);
    }

    private static void Crashes(Vault vault)
    {
        string[] locking = ["half-encrypted", "encrypted", "last-version-kept", "sealed", "launcher-made", "launcher-back"];
        foreach (var step in locking)
        {
            var app = Fresh("crash-" + step, "app.exe");
            Check($"locking, dies at {step}: nothing lost", Tool(step, "lock", app) == 99 && Whole(app, vault));
        }
        foreach (var step in new[] { "half-decrypted", "decrypted", "launcher-kept", "opened" })
        {
            var app = Fresh("crash-" + step, "app.exe");
            new Cell(app).Lock(vault);
            var died = Tool(step, "open", app, Pass) == 99;
            Tool(null, "recover", app);
            Check($"opening, dies at {step}: nothing lost, and locked", died && new Cell(app).State() == CellState.Locked && Names(app) == "app.exe, app.exe.dungeon" && Whole(app, vault));
        }
        foreach (var step in new[] { "half-encrypted", "encrypted", "last-version-kept", "sealed", "launcher-back" })
        {
            var app = Fresh("crash-update-" + step, "app.exe");
            new Cell(app).Lock(vault);
            File.Copy(In("v2.exe"), app, overwrite: true);
            var died = Tool(step, "recover", app) == 99;
            Tool(null, "recover", app);
            Check($"locking an update, dies at {step}: the new version, locked", died && new Cell(app).State() == CellState.Locked && Whole(app, vault, "v2.exe"));
        }
        var open = Fresh("crash-running", "app.exe");
        new Cell(open).Lock(vault);
        Answers(Pass);
        Environment.SetEnvironmentVariable("DUNGEON_DIE", "running");
        Start(open, "work \"" + In("orphan.txt") + "\" 800");
        Environment.SetEnvironmentVariable("DUNGEON_DIE", null);
        Check("the guard dies while it's open: it's left open…", new Cell(open).State() == CellState.Open);
        Tool(null, "recover", open);
        Check("the guard back while it still runs: locked at once", new Cell(open).State() == CellState.Locked);
        Thread.Sleep(1500);
        Tool(null, "recover", open);
        Check("…and once it ends nothing of it is left", Names(open) == "app.exe, app.exe.dungeon" && new Cell(open).State() == CellState.Locked && Whole(open, vault));
    }

    private static void Updates(Vault vault)
    {
        var app = Fresh("update", "app.exe");
        new Cell(app).Lock(vault);
        File.Copy(In("v2.exe"), app, overwrite: true); // an installer, over the launcher
        Check("updated while locked: noticed", new Cell(app).State() == CellState.Updated);
        new Cell(app).Recover(vault);
        Answers();
        Check("the new version is locked, without any password", new Cell(app).State() == CellState.Locked && Start(app, "version") is (1223, _));
        Answers(Pass);
        Check("and it's the one that opens", Start(app, "version") is (7, "version two"));

        app = Fresh("update-open", "app.exe");
        new Cell(app).Lock(vault);
        Answers(Pass);
        using var running = Begin(app, $"work \"{In("updating.txt")}\" 2500");
        Wait(() => File.Exists(In("updating.txt")), 8000);
        File.Move(app, app + ".old"); // as browsers do: the running one renamed, the new one in its place
        File.Copy(In("v2.exe"), app);
        running.WaitForExit();
        Check("updated while open: locked on closing", new Cell(app).State() == CellState.Locked && Whole(app, vault, "v2.exe"));
    }

    /// <summary>
    /// A browser's copy: a dozen processes of itself, its sandbox, streams between them. Its page says
    /// so to a server here, as Edge's own way of telling (--dump-dom) doesn't end on a new profile.
    /// </summary>
    private static void Browser(Vault vault, string exe)
    {
        using var server = new System.Net.HttpListener();
        server.Prefixes.Add("http://localhost:47811/");
        server.Start();
        Check("before: a page works", Page("plain"));
        var one = Stopwatch.StartNew();
        new Cell(exe).Lock(vault);
        Console.WriteLine($"       (locking {new FileInfo(exe + ".dungeon").Length / 1e6:0.0} MB: {one.ElapsedMilliseconds} ms)");
        Answers(Pass);
        File.Delete(In(@"home\log.txt"));
        Check("locked, with the password: a page works", Page("locked"));
        Check("asked once, its own processes left alone", Log().Count(l => l.EndsWith("asked")) == 1);
        Check("locked again after closing it", new Cell(exe).State() == CellState.Locked);
        foreach (var line in Log()) Console.WriteLine("       " + line);

        bool Page(string profile)
        {
            var time = Stopwatch.StartNew();
            using var started = Process.Start(new ProcessStartInfo(exe, $"--headless=new --disable-gpu --no-first-run --disable-background-networking --user-data-dir=\"{In("profile-" + profile)}\" http://localhost:47811/{profile}") { UseShellExecute = false })!;
            var good = false;
            while (!good && time.ElapsedMilliseconds < 25000)
            {
                var asked = server.GetContextAsync();
                if (!asked.Wait(Math.Max(1, 25000 - (int)time.ElapsedMilliseconds))) break;
                good = asked.Result.Request.Url!.PathAndQuery == "/done?sum=42";
                asked.Result.Response.ContentType = "text/html";
                asked.Result.Response.Close("<body><script>fetch('/done?sum=' + (40 + 2))</script>"u8.ToArray(), willBlock: true);
            }
            Console.WriteLine($"       ({time.ElapsedMilliseconds} ms)");
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            {
                using (process)
                {
                    try
                    {
                        // Only this copy's; the launcher, which has its name too, ends by itself.
                        if (process.MainModule?.FileName == exe && (profile == "plain" || process.Id != started.Id)) process.Kill();
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* gone, or not ours */ }
                }
            }
            return started.WaitForExit(15000) && good;
        }
    }

    // ------------------------------------------------------------ pieces

    private static void Part(string name, Action part)
    {
        Console.WriteLine($"\n{name}");
        try { part(); }
        catch (Exception ex) { Check($"it stopped: {ex}", false); }
    }

    private static void Check(string what, bool good)
    {
        if (good) _passed++; else _failed++;
        Console.WriteLine($"  {(good ? "ok  " : "FAIL")} {what}");
    }

    private static string In(string name) => Path.Combine(_folder, name);
    private static void Answers(params string[] lines) => File.WriteAllLines(_answers, lines);
    private static string[] Log() => File.Exists(In(@"home\log.txt")) ? File.ReadAllLines(In(@"home\log.txt")) : [];
    private static bool Same(string a, string b) => File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    /// <summary>The files there, but for launchers just ended (only those: never the program itself).</summary>
    private static string Names(string app) => string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(app)!).Where(f => !(f.Contains(".ended-") && Launchers.IsOne(f))).Select(Path.GetFileName).Order());

    private static byte[] With(byte[] from, int changed)
    {
        var b = (byte[])from.Clone();
        b[changed] ^= 1;
        return b;
    }

    private static string Fresh(string folder, string name)
    {
        Directory.CreateDirectory(In(folder));
        File.Copy(In("v1.exe"), Path.Combine(In(folder), name));
        return Path.Combine(In(folder), name);
    }

    /// <summary>After whatever happened: recovered, the original comes back byte for byte.</summary>
    private static bool Whole(string app, Vault vault, string original = "v1.exe")
    {
        var cell = new Cell(app);
        cell.Recover(vault);
        if (cell.State() == CellState.NotLocked) return Same(app, In(original)) && Names(app) == "app.exe";
        if (cell.State() != CellState.Locked) return false;
        using var key = Vault.Load().Open(Pass, Vault.Password)!;
        var back = In("whole.bin");
        Sealed.Read(cell.SealedPath, back, key);
        return Same(back, In(original));
    }

    private static int Tool(string? die, params string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false, RedirectStandardOutput = true };
        if (die is not null) start.Environment["DUNGEON_DIE"] = die;
        using var run = Process.Start(start)!;
        run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return run.ExitCode;
    }

    private static Process Begin(string exe, string arguments) => Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, RedirectStandardError = false })!;

    private static (int Exit, string Said) Start(string exe, string arguments, string? input = null, string? folder = null)
    {
        using var run = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = folder ?? "",
        })!;
        run.ErrorDataReceived += (_, _) => { };
        run.BeginErrorReadLine();
        if (input is not null) run.StandardInput.Write(input);
        run.StandardInput.Close();
        var said = run.StandardOutput.ReadToEnd().Trim();
        run.WaitForExit();
        return (run.ExitCode, said);
    }

    private static void Wait(Func<bool> until, int ms)
    {
        for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < ms && !until(); Thread.Sleep(20)) { }
    }

    private static bool Throws(Action act)
    {
        try { act(); return false; }
        catch (Exception) { return true; }
    }
}
