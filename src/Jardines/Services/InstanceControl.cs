using System.Diagnostics;
using System.Windows.Threading;

namespace Jardines.Services;

/// <summary>
/// Lets another process (the installer) ask the running Jardines to close the normal way, which
/// brings hidden icons back on screen first. Used by <c>Jardines.exe --exit</c> and
/// <c>--uninstall</c>, which the installer runs before replacing or removing the program's files.
/// </summary>
public static class InstanceControl
{
    /// <summary>Set by <c>--exit</c>; the running Jardines waits on it.</summary>
    private const string ExitEventName = @"Local\Jardines.Exit";
    /// <summary>Set when Jardines is started again while it runs (e.g. from the Start menu): it opens its settings.</summary>
    private const string ShowEventName = @"Local\Jardines.Show";
    /// <summary>Set by <c>Jardines.exe --setup</c> while Jardines runs: it opens the setup wizard.</summary>
    private const string SetupEventName = @"Local\Jardines.Setup";

    private static EventWaitHandle? _exitEvent, _showEvent, _setupEvent;
    private static RegisteredWaitHandle? _registration, _showRegistration, _setupRegistration;

    /// <summary>
    /// In the running Jardines: close when asked to, open the settings when started again, and open
    /// the setup wizard when started again with <c>--setup</c> (all on the UI thread).
    /// </summary>
    public static void Listen(Dispatcher dispatcher, Action exit, Action show, Action setup)
    {
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _registration = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
            (_, _) => dispatcher.InvokeAsync(exit), null, Timeout.Infinite, executeOnlyOnce: true);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => dispatcher.InvokeAsync(show), null, Timeout.Infinite, executeOnlyOnce: false);
        _setupEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SetupEventName);
        _setupRegistration = ThreadPool.RegisterWaitForSingleObject(_setupEvent,
            (_, _) => dispatcher.InvokeAsync(setup), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public static void StopListening()
    {
        _registration?.Unregister(null);
        _showRegistration?.Unregister(null);
        _setupRegistration?.Unregister(null);
        _exitEvent?.Dispose();
        _showEvent?.Dispose();
        _setupEvent?.Dispose();
    }

    /// <summary>
    /// Started while Jardines already runs: ask it to show its settings (or, with
    /// <paramref name="setup"/>, its setup wizard). This process was just started by the user, so it
    /// may hand the foreground on to the running one.
    /// </summary>
    public static void RequestShow(bool setup = false)
    {
        if (!EventWaitHandle.TryOpenExisting(setup ? SetupEventName : ShowEventName, out var show)) return;
        AllowSetForegroundWindow(-1); // ASFW_ANY
        using (show) show.Set();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// <c>--exit</c>: asks the running Jardines to close and waits until it and its watchdog are gone
    /// (their files are in use until then). Returns quietly if Jardines isn't running.
    /// </summary>
    public static void RequestExit(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
        {
            using (exit) exit.Set();
            while (DateTime.UtcNow < deadline && Mutex.TryOpenExisting(Program.InstanceMutexName, out var running))
            {
                running.Dispose();
                Thread.Sleep(200);
            }
        }

        // The watchdog leaves a moment after Jardines does.
        using var self = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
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

    /// <summary>
    /// <c>--uninstall</c>: closes Jardines (bringing hidden icons back) and removes what it set up for
    /// this user outside its own folder: the "start with Windows" entry. Settings in %APPDATA% stay,
    /// so reinstalling picks up where the user left off.
    /// </summary>
    public static void Uninstall()
    {
        RequestExit(TimeSpan.FromSeconds(20));
        try { StartupRegistration.Set(false); }
        catch (Exception ex) { Log.Error("Removing the start-with-Windows entry failed", ex); }
    }
}
