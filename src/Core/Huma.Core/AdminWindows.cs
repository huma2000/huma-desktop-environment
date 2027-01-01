using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace Huma.Core;

/// <summary>
/// Windows run as administrator, for window groups and Haiku tabs. Windows doesn't let a program
/// that isn't run as administrator move, show or restyle them (UIPI), so HDE asks a small helper
/// to (src/Huma.AdminHelper, its WindowJob), run as administrator only when the user agrees (asked each
/// time HDE needs it, then Windows asks too), for the rest of the session.
/// <para>
/// The helper does nothing but a few things to windows of programs run as administrator: move and
/// size them, show, minimize, maximize or restore them, take their title bar off or put it back,
/// start moving one with the mouse, and close one; anything else is refused. It takes them only from
/// the HDE that started it: HDE makes the pipe (only this user and administrators may open it), the
/// helper opens it and checks that the HDE at the other end is the process that started it, and HDE
/// checks the helper is the process it started. When HDE ends (or dies), the helper puts back every
/// title bar it took off and ends too.
/// </para>
/// </summary>
public static class AdminWindows
{
    private static NamedPipeServerStream? _pipe;
    private static BlockingCollection<string>? _queue;
    private static Thread? _sender;
    private static readonly Dictionary<uint, (bool Elevated, DateTime When)> Known = new();

    /// <summary>The helper is running: windows run as administrator can be handled.</summary>
    public static bool Running => _pipe is { IsConnected: true };

    /// <summary>The helper started (on the thread that started it): what was left alone can be looked at again.</summary>
    public static event Action? Started;

    /// <summary>
    /// Starts the helper if it isn't running: <paramref name="ask"/> first (false: nothing happens),
    /// then Windows' own prompt. True if it runs now.
    /// </summary>
    public static Task<bool> StartAsync(Func<bool> ask)
    {
        if (Running) return Task.FromResult(true);
        // Asked again while Windows' prompt is still up: the same start, not a second helper.
        if (_starting is { IsCompleted: false } starting) return starting;
        return _starting = StartNowAsync(ask);
    }

    private static Task<bool>? _starting;

    private static async Task<bool> StartNowAsync(Func<bool> ask)
    {
        if (!ask()) return false;
        Stop();
        try
        {
            if (await AdminHelper.StartAsync(AdminProtocol.Windows) is not { } started) return false;
            started.Helper.Dispose(); // it ends by itself when the pipe closes
            var pipe = _pipe = started.Pipe;
            var queue = _queue = new BlockingCollection<string>(256);
            // Written from a thread of its own: a busy helper never holds HDE up.
            _sender = new Thread(() => Send(pipe, queue)) { IsBackground = true, Name = "HUMA admin helper pipe" };
            _sender.Start();
            Started?.Invoke();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return false; // Windows' prompt said no
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("Starting the helper for windows run as administrator failed", ex);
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
            var elevated = AdminProtocol.Elevated(pid) ?? true; // can't be told: as if it were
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

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
