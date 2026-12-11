using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Huma.Core;

/// <summary>
/// Windows run as administrator, for window groups and Haiku tabs. Windows doesn't let a program
/// that isn't run as administrator move, show or restyle them (UIPI), so HDE asks a small helper
/// to: <c>Huma.exe --admin-helper</c>, run as administrator only when the user agrees (asked each
/// time HDE needs it, then Windows asks too), for the rest of the session.
/// <para>
/// The helper does nothing but a few things to windows of programs run as administrator: move and
/// size them, show, minimize, maximize or restore them, take their title bar off or put it back,
/// start moving one with the mouse, and close one; anything else is refused. It takes them only from
/// the HDE that started it: HDE makes the pipe (only this user and administrators may open it), the
/// helper opens it and checks that the HDE at the other end is the process that started it, and HDE
/// checks the helper is the process it started. When HDE ends (or dies), the helper puts back every
/// title bar it took off and ends too. No WPF here: the helper process never loads it.
/// </para>
/// </summary>
public static class AdminWindows
{
    public const string HelperArgument = "--admin-helper";

    private const long WS_CAPTION = 0x00C00000;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
    private const int WM_CLOSE = 0x0010, WM_SYSCOMMAND = 0x0112;
    private const int SC_MOVE_CAPTION = 0xF012, SC_CLOSE = 0xF060;

    private static NamedPipeServerStream? _pipe;
    private static BlockingCollection<string>? _queue;
    private static Thread? _sender;
    private static readonly Dictionary<uint, (bool Elevated, DateTime When)> Known = new();

    /// <summary>The helper is running: windows run as administrator can be handled.</summary>
    public static bool Running => _pipe is { IsConnected: true };

    /// <summary>The helper started (on the thread that started it): what was left alone can be looked at again.</summary>
    public static event Action? Started;

    // ------------------------------------------------------------ in HDE

    /// <summary>
    /// Starts the helper if it isn't running: <paramref name="ask"/> first (false: nothing happens),
    /// then Windows' own prompt. True if it runs now.
    /// </summary>
    public static async Task<bool> StartAsync(Func<bool> ask)
    {
        if (Running) return true;
        if (!ask() || Environment.ProcessPath is not { } exe) return false;
        Stop();
        var name = $"HUMA-admin-{Environment.ProcessId}-{Guid.NewGuid():N}";
        NamedPipeServerStream? pipe = null;
        try
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 4096, security);
            Process helper;
            try
            {
                helper = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", ArgumentList = { HelperArgument, name, Environment.ProcessId.ToString() } })!;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                pipe.Dispose();
                return false; // Windows' prompt said no
            }
            using (helper)
            {
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await pipe.WaitForConnectionAsync(wait.Token);
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != helper.Id)
                {
                    Log.Error("Something else than the helper HDE started opened its pipe; it was closed");
                    pipe.Dispose();
                    return false;
                }
            }
            _pipe = pipe;
            var queue = _queue = new BlockingCollection<string>(256);
            // Written from a thread of its own: a busy helper never holds HDE up.
            _sender = new Thread(() => Send(pipe, queue)) { IsBackground = true, Name = "HUMA admin helper pipe" };
            _sender.Start();
            Started?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("Starting the helper for windows run as administrator failed", ex);
            pipe?.Dispose();
            return false;
        }
    }

    private static void Send(NamedPipeServerStream pipe, BlockingCollection<string> queue)
    {
        try
        {
            foreach (var line in queue.GetConsumingEnumerable())
            {
                var bytes = Encoding.ASCII.GetBytes(line + "\n");
                pipe.Write(bytes);
                pipe.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Error("The helper for windows run as administrator stopped", ex);
        }
    }

    /// <summary>Ends the helper (it puts back the title bars it took off).</summary>
    public static void Stop()
    {
        _queue?.CompleteAdding();
        _queue = null;
        _sender?.Join(TimeSpan.FromSeconds(1)); // what's queued is sent first
        _sender = null;
        _pipe?.Dispose();
        _pipe = null;
    }

    /// <summary>Whether the window's program runs as administrator (asked once a minute per process at most).</summary>
    public static bool IsElevated(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return false;
        lock (Known)
        {
            if (Known.TryGetValue(pid, out var known) && DateTime.UtcNow - known.When < TimeSpan.FromMinutes(1)) return known.Elevated;
            if (Known.Count > 256) Known.Clear();
            var elevated = ProcessElevated(pid) ?? true; // can't be told: as if it were
            Known[pid] = (elevated, DateTime.UtcNow);
            return elevated;
        }
    }

    /// <summary>The helper does it: the window's program runs as administrator and the helper is running.</summary>
    public static bool Handles(IntPtr hwnd) => Running && IsElevated(hwnd);

    private static bool Queue(string line) => _queue is { IsAddingCompleted: false } queue && queue.TryAdd(line);

    public static bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags) =>
        Queue(FormattableString.Invariant($"P {hwnd.ToInt64()} {after.ToInt64()} {x} {y} {cx} {cy} {flags}"));

    public static bool ShowWindow(IntPtr hwnd, int command) => Queue(FormattableString.Invariant($"S {hwnd.ToInt64()} {command}"));

    /// <summary>Takes the title bar off (<paramref name="on"/> false) or puts it back.</summary>
    public static bool SetCaption(IntPtr hwnd, bool on) => Queue(FormattableString.Invariant($"C {hwnd.ToInt64()} {(on ? 1 : 0)}"));

    /// <summary>Starts moving the window with the mouse, as its title bar would.</summary>
    public static bool StartMove(IntPtr hwnd) => Queue(FormattableString.Invariant($"M {hwnd.ToInt64()}"));

    /// <summary>Closes it as its close button would (<paramref name="viaMenu"/>: the window menu's Close, which needs a caption).</summary>
    public static bool Close(IntPtr hwnd, bool viaMenu) => Queue(FormattableString.Invariant($"X {hwnd.ToInt64()} {(viaMenu ? 1 : 0)}"));

    // ------------------------------------------------------------ the helper

    /// <summary>In the helper (run as administrator): does what the HDE that started it asks, until it ends.</summary>
    public static int RunHelper(string[] args)
    {
        var i = Array.IndexOf(args, HelperArgument);
        if (i < 0 || i + 2 >= args.Length || !uint.TryParse(args[i + 2], out var parent)) return 1;
        var name = args[i + 1];
        if (!name.StartsWith("HUMA-admin-", StringComparison.Ordinal)) return 1;
        var captionsOff = new HashSet<IntPtr>();
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.In);
            pipe.Connect(10000);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != parent || !SameProgram(parent)) return 2;
            using var reader = new StreamReader(pipe, Encoding.ASCII);
            while (reader.ReadLine() is { } line)
            {
                try { Do(line, captionsOff); }
                catch (Exception ex) { Log.Error("The admin helper couldn't do what HDE asked", ex); }
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Log.Error("The admin helper's pipe failed", ex);
        }
        finally
        {
            // HDE ended or let go: every title bar taken off goes back on.
            foreach (var hwnd in captionsOff)
                if (IsWindow(hwnd)) ShowCaption(hwnd, on: true);
        }
        return 0;
    }

    /// <summary>The process at the pipe's other end is this very program (the HDE that started this helper).</summary>
    private static bool SameProgram(uint pid)
    {
        try
        {
            using var other = Process.GetProcessById((int)pid);
            return string.Equals(other.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>One command, if it's one of those allowed and its window belongs to a program run as administrator.</summary>
    internal static bool Do(string line, HashSet<IntPtr> captionsOff, Func<IntPtr, bool>? allowed = null, Action<string>? dryRun = null)
    {
        var parts = line.Split(' ');
        if (parts.Length < 2 || !long.TryParse(parts[1], out var handle)) return false;
        var hwnd = new IntPtr(handle);
        allowed ??= Allowed;
        if (!allowed(hwnd)) return false;
        int Arg(int n) => n < parts.Length && int.TryParse(parts[n], out var v) ? v : throw new FormatException(line);
        switch (parts[0])
        {
            case "P" when parts.Length == 8:
                var after = long.TryParse(parts[2], out var a) ? new IntPtr(a) : IntPtr.Zero;
                // Only behind another window or nowhere in particular: never on top of everything.
                if (after.ToInt64() is -1 or -2) return false;
                var flags = (uint)Arg(7) & 0x7FFF;
                if (dryRun is null) SetWindowPosNative(hwnd, after, Arg(3), Arg(4), Arg(5), Arg(6), flags | SWP_NOACTIVATE);
                break;
            case "S" when parts.Length == 3:
                var command = Arg(2);
                if (command is not (3 or 4 or 6 or 7 or 9)) return false; // maximize, show without activating, minimize (with or without), restore
                if (dryRun is null) ShowWindowAsync(hwnd, command);
                break;
            case "C" when parts.Length == 3:
                var on = Arg(2) == 1;
                if (dryRun is null) ShowCaption(hwnd, on);
                if (on) captionsOff.Remove(hwnd);
                else captionsOff.Add(hwnd);
                break;
            case "M" when parts.Length == 2:
                if (dryRun is null)
                {
                    ReleaseCapture();
                    PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr(SC_MOVE_CAPTION), IntPtr.Zero);
                }
                break;
            case "X" when parts.Length == 3:
                if (dryRun is null)
                {
                    if (Arg(2) == 1) PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero);
                    else PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
                break;
            default:
                return false;
        }
        dryRun?.Invoke(parts[0]);
        return true;
    }

    /// <summary>A top-level window of a program run as administrator: what the helper is for, and nothing else.</summary>
    private static bool Allowed(IntPtr hwnd)
    {
        if (!IsWindow(hwnd) || GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != 0 && pid != Environment.ProcessId && ProcessElevated(pid) == true;
    }

    private static void ShowCaption(IntPtr hwnd, bool on)
    {
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        var wanted = on ? style | WS_CAPTION : style & ~WS_CAPTION;
        if (wanted != style) SetWindowLongPtr(hwnd, -16, new IntPtr(wanted));
        SetWindowPosNative(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>Whether a process runs as administrator; null if it can't be told.</summary>
    private static bool? ProcessElevated(uint pid)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return null;
            try
            {
                return GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, sizeof(int), out _) ? elevated != 0 : null;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool SetWindowPosNative(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int returned);
}
