using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Huma.Core;

/// <summary>
/// What Magic dungeons' guard (src/Huma.DungeonGuard, a service running as SYSTEM), its launchers
/// (src/Huma.DungeonLauncher) and HDE all need to know: the pipe between them, its requests, and how a
/// client tells that the other end is the real guard. Compiled into each.
/// </summary>
/// <remarks>
/// A request is one line: a verb, then fields, each in Base64 (so passwords may hold any character),
/// separated by tabs. So is an answer: <see cref="Ok"/>, <see cref="Ask"/>, <see cref="Wrong"/> or
/// <see cref="No"/>, and its fields.
/// </remarks>
public static class DungeonProtocol
{
    public const string ServiceName = "HumaDungeons";

    /// <summary>
    /// The service's permissions, set when the module is turned on: Windows' usual ones, and every
    /// signed-in user may also start it (RP), so a launcher can start the guard when it isn't running.
    /// The service is made to start on demand: it runs only once something asks for it.
    /// </summary>
    public const string ServiceAccess = "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPLOCRRC;;;AU)";
    /// <summary>
    /// The guard's pipe, under Windows' protected names: only administrators and SYSTEM may make a pipe
    /// there, so no user's program can take the name first and keep the guard from being reached.
    /// </summary>
    public const string Pipe = @"ProtectedPrefix\Administrators\HUMA-dungeons";

    /// <summary>Its first name, still served for the launchers made before it changed (they're in the locked programs' places).</summary>
    public const string OldPipe = "HUMA-dungeons";

    /// <summary>The guard and the launchers' template, in a folder of their own next to Huma.exe.</summary>
    public const string Folder = "Dungeons", Guard = "Huma.DungeonGuard.exe", Launcher = "Launcher.exe", Hde = "Huma.exe";

    /// <summary>
    /// What a launcher starts to ask for the key: <c>Huma.exe --dungeon-ask "&lt;program&gt;" [--again &lt;seconds&gt;]</c>.
    /// It writes one line, a secret (<see cref="Secret"/>), or nothing if the user gave up.
    /// </summary>
    public const string AskOption = "--dungeon-ask", AgainOption = "--again";

    /// <summary><c>Huma.exe --dungeon-hello</c>: lets this account's Windows Hello open locked programs, with the master password.</summary>
    public const string HelloOption = "--dungeon-hello";

    /// <summary>
    /// <c>Huma.exe --dungeon-free-all</c>: run by the installer before HDE is uninstalled. Every locked
    /// program set free (with the master password, the recovery code or Windows Hello), or exit 1 and
    /// the uninstall stops: without the guard nothing locked could be opened again.
    /// </summary>
    public const string FreeAllOption = "--dungeon-free-all";

    // Requests.
    /// <summary>From a launcher: <c>run &lt;its own path&gt;</c>, answered <see cref="Ask"/>; then <see cref="Secret"/>.</summary>
    public const string Run = "run";
    /// <summary><c>secret &lt;kind&gt; &lt;text&gt;</c>: answered <see cref="Ok"/>, or <see cref="Wrong"/> with the seconds to wait before the next try.</summary>
    public const string Secret = "secret";
    /// <summary>From a launcher, once it has started the program suspended: <c>started &lt;pid&gt;</c>.</summary>
    public const string Started = "started";
    /// <summary><c>setup &lt;password&gt; &lt;master&gt;</c>: only while there's no vault. Answered with the recovery code.</summary>
    public const string Setup = "setup";
    /// <summary><c>lock|free &lt;program&gt;</c>, then <see cref="Secret"/>: only for a program the asker could change themselves.</summary>
    public const string Lock = "lock", Free = "free";
    /// <summary>
    /// <c>reset &lt;master password or recovery code&gt; &lt;new password&gt;</c>, or <c>reset &lt;Hello's signature&gt;
    /// &lt;new password&gt; hello</c> from an administrator's account whose Hello was allowed.
    /// </summary>
    public const string Reset = "reset";
    /// <summary><c>hello-salt</c>: what this account's Windows Hello signs (Base64), or <see cref="No"/> if it has none.</summary>
    public const string HelloSalt = "hello-salt";
    /// <summary><c>hello-add &lt;master&gt; &lt;salt&gt; &lt;signature&gt;</c> (Base64 both): this account's Hello allowed. <c>hello-remove</c>: no longer.</summary>
    public const string HelloAdd = "hello-add", HelloRemove = "hello-remove";
    /// <summary>
    /// <c>Huma.exe --dungeon-hide</c>: started by the guard, as the user, when Windows locks a session
    /// with a locked program open in it; hides their windows until their prompt.
    /// </summary>
    public const string HideOption = "--dungeon-hide";
    /// <summary><c>hidden</c>: the open locked programs with processes in the asker's Windows session, each <c>&lt;path&gt; &lt;pid,pid…&gt;</c>.</summary>
    public const string Hidden = "hidden";
    /// <summary><c>show &lt;program&gt;</c>, answered <see cref="Ask"/>, then <see cref="Secret"/>: whether a hidden program may be shown again.</summary>
    public const string Show = "show";
    /// <summary><c>state &lt;program&gt;</c>, or <c>list</c>: what's locked, each <c>&lt;path&gt; &lt;state&gt;</c>.</summary>
    public const string State = "state", List = "list";
    /// <summary>
    /// <c>free-all</c>: every locked program set free, for HDE's uninstall. <see cref="Ok"/> at once if
    /// nothing is locked; <see cref="Busy"/> with the open ones' paths (closed first, then asked again);
    /// else <see cref="Ask"/>, then <see cref="Secret"/>: the master password, the recovery code or Windows Hello.
    /// </summary>
    public const string FreeAll = "free-all";
    /// <summary><c>status</c>: whether there's a vault, and whether the asker's Windows Hello opens it (each <c>yes</c> or <c>no</c>).</summary>
    public const string Status = "status";
    public const string Yes = "yes", Not = "no";

    /// <summary>
    /// The kinds of secret: the everyday password, the master password, the recovery code, and what an
    /// account's Windows Hello signed (Base64). A typed password is sent as <see cref="Password"/> (the
    /// master password is taken too where it's allowed).
    /// </summary>
    public const string Password = "password", Master = "master", Recovery = "recovery", Hello = "hello";

    // Answers.
    public const string Ok = "ok", Ask = "ask", Wrong = "wrong", No = "no";
    /// <summary>To <see cref="FreeAll"/>: some are open, each path a field.</summary>
    public const string Busy = "busy";

    /// <summary>
    /// The fewest characters a new password (the everyday one or the master one) may have, spaces
    /// around it aside: the guard refuses shorter ones, and HDE's page says so before asking.
    /// </summary>
    public const int ShortestPassword = 8;

    /// <summary>Whether a new password is long enough (<see cref="ShortestPassword"/>).</summary>
    public static bool LongEnough(string password) => password.Trim().Length >= ShortestPassword;

    /// <summary>The longest line either end reads.</summary>
    public const int LongestLine = 65536;

    public static string Line(string verb, params string[] fields)
    {
        var line = new StringBuilder(verb);
        foreach (var field in fields) line.Append('\t').Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(field)));
        return line.Append('\n').ToString();
    }

    /// <summary>A line's verb and fields; null if it isn't one.</summary>
    public static (string Verb, string[] Fields)? Parse(string? line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        var parts = line.Split('\t');
        var fields = new string[parts.Length - 1];
        try
        {
            for (var i = 1; i < parts.Length; i++) fields[i - 1] = Encoding.UTF8.GetString(Convert.FromBase64String(parts[i]));
        }
        catch (FormatException) { return null; }
        return (parts[0], fields);
    }

    public static void Write(Stream pipe, string verb, params string[] fields)
    {
        var bytes = Encoding.UTF8.GetBytes(Line(verb, fields));
        pipe.Write(bytes);
        pipe.Flush();
    }

    /// <summary>The next line; null when the other end let go, or the line is longer than <see cref="LongestLine"/>.</summary>
    public static (string Verb, string[] Fields)? Read(Stream pipe)
    {
        var line = new List<byte>();
        while (line.Count <= LongestLine)
        {
            var next = pipe.ReadByte();
            if (next < 0) return null;
            if (next == '\n') return Parse(Encoding.UTF8.GetString(line.ToArray()));
            line.Add((byte)next);
        }
        return null;
    }

    /// <summary>
    /// The guard's own folder: in SYSTEM's profile, as Windows lists it (HKLM). Not the known folder of
    /// whoever runs: as SYSTEM inside Windows Installer, that's the installing user's.
    /// </summary>
    /// <summary>
    /// Whether the guard's folder (<paramref name="root"/>, <see cref="StoreFolder"/>) says programs are
    /// locked: its list of them has any, or can't be read (then they may be: never taken for none).
    /// </summary>
    public static bool HasLocked(string root)
    {
        var cells = Path.Combine(root, "cells.json");
        try
        {
            if (!File.Exists(cells)) return false;
            using var list = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cells));
            return list.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array || list.RootElement.GetArrayLength() > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return true;
        }
    }

    public static string StoreFolder()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\S-1-5-18");
        var profile = key?.GetValue("ProfileImagePath") is string path ? Environment.ExpandEnvironmentVariables(path)
            : Path.Combine(Environment.SystemDirectory, "config", "systemprofile");
        return Path.Combine(profile, "AppData", "Local", "HUMA", Folder);
    }

    /// <summary>
    /// The guard's program as the service is installed (HKLM, which only administrators can change),
    /// or null. A client trusts the other end of the pipe only if it runs this, so a program that took
    /// the pipe's name first learns no password.
    /// </summary>
    public static string? InstalledGuard()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName);
        if (key?.GetValue("ImagePath") is not string image) return null;
        image = Environment.ExpandEnvironmentVariables(image.Trim());
        if (image.StartsWith('"')) return image.IndexOf('"', 1) is var end and > 0 ? image[1..end] : null;
        return image.Split(' ')[0];
    }

    /// <summary>
    /// A pipe to the guard, checked to be the installed guard; started first if it isn't running (the
    /// service starts on demand, and every signed-in user may start it). Throws if there's none.
    /// </summary>
    public static System.IO.Pipes.NamedPipeClientStream Connect()
    {
        // Not running (it starts on demand): started, then waited for. The old name only if the guard
        // couldn't make the protected one; whatever answers there must still be the guard.
        var pipe = Open(Pipe, 300);
        if (pipe is null)
        {
            StartGuard();
            pipe = Open(Pipe, 8000) ?? Open(OldPipe, 2000) ?? throw new TimeoutException("Magic dungeons' guard didn't answer");
        }
        if (IsGuard(pipe.SafePipeHandle)) return pipe;
        pipe.Dispose();
        throw new UnauthorizedAccessException("What answered isn't Magic dungeons' guard");
    }

    /// <summary>A pipe connected to <paramref name="name"/>, or null if nothing answered in time.</summary>
    private static System.IO.Pipes.NamedPipeClientStream? Open(string name, int wait)
    {
        var pipe = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.None,
            System.Security.Principal.TokenImpersonationLevel.Impersonation); // the guard acts as the user to check what they may change
        try
        {
            pipe.Connect(wait);
            return pipe;
        }
        catch (TimeoutException)
        {
            pipe.Dispose();
            return null;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    private static void StartGuard()
    {
        var manager = OpenSCManagerW(null, null, 0x1 /* connect */);
        if (manager == 0) throw new System.ComponentModel.Win32Exception();
        try
        {
            var service = OpenServiceW(manager, ServiceName, 0x10 /* SERVICE_START */);
            if (service == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Magic dungeons isn't turned on");
            try
            {
                if (!StartServiceW(service, 0, 0) && Marshal.GetLastWin32Error() != 1056 /* already running */) throw new System.ComponentModel.Win32Exception();
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenServiceW(nint manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool StartServiceW(nint service, int count, nint arguments);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);

    /// <summary>
    /// Whether the other end of a client's pipe is the guard: the pipe is owned by SYSTEM (the guard
    /// makes it so; no user can), and where the process can be told (administrators can, users can't
    /// ask about SYSTEM's processes) it runs the installed guard.
    /// </summary>
    public static bool IsGuard(SafePipeHandle pipe)
    {
        if (OwnerOf(pipe) != "S-1-5-18") return false;
        if (AdminProtocol.GetNamedPipeServerProcessId(pipe, out var pid) && AdminProtocol.PathOf(pid) is { } path)
            return InstalledGuard() is { } guard && string.Equals(path, guard, StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>The SID of who owns a pipe, or null.</summary>
    private static string? OwnerOf(SafePipeHandle pipe)
    {
        if (GetSecurityInfo(pipe, 6 /* kernel object */, 0x1 /* owner */, out var owner, 0, 0, 0, out var descriptor) != 0) return null;
        try
        {
            if (!ConvertSidToStringSidW(owner, out var text)) return null;
            var sid = Marshal.PtrToStringUni(text);
            LocalFree(text);
            return sid;
        }
        finally { LocalFree(descriptor); }
    }

    [DllImport("advapi32.dll")] private static extern int GetSecurityInfo(SafePipeHandle handle, int type, uint what, out nint owner, nint group, nint dacl, nint sacl, out nint descriptor);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern bool ConvertSidToStringSidW(nint sid, out nint text);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
