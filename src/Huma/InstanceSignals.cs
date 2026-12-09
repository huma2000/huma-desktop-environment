using System.Diagnostics;
using System.Windows.Threading;

namespace Huma;

/// <summary>
/// Signals between HUMA processes: <c>--exit</c> and <c>--uninstall</c> (run by the installer) ask
/// the running HUMA to close the normal way, which brings hidden icons back on screen first; a
/// second start asks it to show its settings.
/// </summary>
internal static class InstanceSignals
{
    /// <summary>Set to ask the running HUMA to close.</summary>
    private const string ExitEventName = @"Local\HUMA.Exit";
    /// <summary>What Jardines 0.19 and older listened to.</summary>
    private const string LegacyExitEventName = @"Local\Jardines.Exit";
    /// <summary>Set when HUMA is started again while it runs (e.g. from the Start menu): it opens its settings.</summary>
    private const string ShowEventName = @"Local\HUMA.Show";

    private static EventWaitHandle? _exit, _show;
    private static RegisteredWaitHandle? _exitWait, _showWait;

    /// <summary>In the running HUMA: close, or show the settings, when asked (on the UI thread).</summary>
    public static void Listen(Dispatcher ui, Action exit, Action show)
    {
        _exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exit, (_, _) => ui.InvokeAsync(exit), null, Timeout.Infinite, executeOnlyOnce: true);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => ui.InvokeAsync(show), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public static void StopListening()
    {
        _exitWait?.Unregister(null);
        _showWait?.Unregister(null);
        _exit?.Dispose();
        _show?.Dispose();
    }

    /// <summary>
    /// Started while HUMA already runs: ask it to show its settings. This process was just started
    /// by the user, so it may hand the foreground on to the running one.
    /// </summary>
    public static void RequestShow()
    {
        if (!EventWaitHandle.TryOpenExisting(ShowEventName, out var show)) return;
        AllowSetForegroundWindow(-1); // ASFW_ANY
        using (show) show.Set();
    }

    /// <summary>Asks the running HUMA to close and waits for it and its helpers. Quiet if it isn't running.</summary>
    public static void RequestExit(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        Close(ExitEventName, HumaInstance.MutexName, deadline);
        Close(LegacyExitEventName, HumaInstance.LegacyMutexName, deadline);

        // Helper processes (the watchdog) leave a moment after HUMA does; also those of an older
        // version (Jardines.exe) being upgraded.
        using var self = Process.GetCurrentProcess();
        foreach (var name in HumaInstance.ProcessNames)
        {
            foreach (var other in Process.GetProcessesByName(name))
            {
                using (other)
                {
                    if (other.Id == self.Id) continue;
                    var left = deadline - DateTime.UtcNow;
                    try
                    {
                        if (left > TimeSpan.Zero) other.WaitForExit(left);
                    }
                    catch (Exception)
                    {
                        // Belongs to another user, or already gone.
                    }
                }
            }
        }
    }

    /// <summary>Whether a HUMA is running in this session (it holds the single-instance mutex).</summary>
    public static bool Running()
    {
        if (!Mutex.TryOpenExisting(HumaInstance.MutexName, out var running)) return false;
        running.Dispose();
        return true;
    }

    /// <summary>
    /// Uninstalling, after HUMA closed: any of its helper processes still there (a watchdog that
    /// didn't leave in time) is ended, so nothing writes HUMA's folder back once it is deleted.
    /// </summary>
    public static void EndHelpers()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var name in HumaInstance.ProcessNames)
        {
            foreach (var other in Process.GetProcessesByName(name))
            {
                using (other)
                {
                    if (other.Id == self.Id || other.SessionId != self.SessionId) continue;
                    try
                    {
                        other.Kill();
                        other.WaitForExit(5000);
                    }
                    catch (Exception)
                    {
                        // Already gone, or not ours to end.
                    }
                }
            }
        }
    }

    /// <summary>
    /// Jardines 0.19 or older is running (started by its own "start with Windows" entry, say):
    /// asks it to close the normal way, so its icons come back before HUMA's Jardines takes over.
    /// </summary>
    public static void CloseLegacy()
    {
        if (!Mutex.TryOpenExisting(HumaInstance.LegacyMutexName, out var legacy)) return;
        legacy.Dispose();
        Close(LegacyExitEventName, HumaInstance.LegacyMutexName, DateTime.UtcNow + TimeSpan.FromSeconds(10));
    }

    /// <summary>Sets the exit event, if someone listens, and waits until the instance's mutex is gone.</summary>
    private static void Close(string exitEvent, string mutex, DateTime deadline)
    {
        if (!EventWaitHandle.TryOpenExisting(exitEvent, out var exit)) return;
        using (exit) exit.Set();
        while (DateTime.UtcNow < deadline && Mutex.TryOpenExisting(mutex, out var running))
        {
            running.Dispose();
            Thread.Sleep(200);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
