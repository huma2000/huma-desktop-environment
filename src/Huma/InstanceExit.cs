using System.Diagnostics;

namespace Huma;

/// <summary>
/// <c>--exit</c> and <c>--uninstall</c> (run by the installer): ask the running HUMA to close the
/// normal way, which brings hidden icons back on screen first, and wait until it and its helper
/// processes are gone (their files are in use until then).
/// </summary>
internal static class InstanceExit
{
    /// <summary>Set to ask the running HUMA to close; it waits on it (see <see cref="Listen"/>).</summary>
    private const string ExitEventName = @"Local\Jardines.Exit";

    private static EventWaitHandle? _event;
    private static RegisteredWaitHandle? _registration;

    /// <summary>In the running HUMA: close when asked to (on the UI thread).</summary>
    public static void Listen(System.Windows.Threading.Dispatcher ui, Action exit)
    {
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _registration = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => ui.InvokeAsync(exit), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    public static void StopListening()
    {
        _registration?.Unregister(null);
        _event?.Dispose();
    }

    /// <summary>Asks the running HUMA to close and waits for it and its helpers. Quiet if it isn't running.</summary>
    public static void Request(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        if (EventWaitHandle.TryOpenExisting(ExitEventName, out var exit))
        {
            using (exit) exit.Set();
            while (DateTime.UtcNow < deadline && Mutex.TryOpenExisting(HumaInstance.MutexName, out var running))
            {
                running.Dispose();
                Thread.Sleep(200);
            }
        }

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
}
