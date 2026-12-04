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

    private static EventWaitHandle? _exitEvent;
    private static RegisteredWaitHandle? _registration;

    /// <summary>In the running Jardines: close (on the UI thread) when asked to.</summary>
    public static void Listen(Dispatcher dispatcher, Action exit)
    {
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _registration = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
            (_, _) => dispatcher.InvokeAsync(exit), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    public static void StopListening()
    {
        _registration?.Unregister(null);
        _exitEvent?.Dispose();
    }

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
