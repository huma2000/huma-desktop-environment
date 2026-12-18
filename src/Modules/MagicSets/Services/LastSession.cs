using System.Windows.Threading;

namespace MagicSets.Services;

/// <summary>
/// Reopening the last session (v0.36), as Plasma, GNOME and macOS do: when the setting is on, the
/// apps open at sign-out are saved (as an app set, every desktop) and opened again in their places
/// the next time HDE starts, which is at sign-in when it starts with Windows or is the shell. Saved
/// only at sign-out, and forgotten once reopened, so starting HDE again during a session opens
/// nothing. Windows already open by then (Windows' own "restart apps", startup programs) are moved
/// into place instead of opened twice.
/// </summary>
internal static class LastSession
{
    /// <summary>How long after HDE starts: the sign-in's own programs first.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(15);

    private static DispatcherTimer? _later;

    /// <summary>The name the session's set has (it never shows among the user's sets).</summary>
    public const string Name = "Last session";

    /// <summary>Signing out or shutting down: the open apps saved, if wanted.</summary>
    public static void Save()
    {
        var plans = DesktopPlans.Current;
        if (!plans.ReopenLastSession) return;
        var apps = AppSets.Capture();
        plans.LastSession = apps.Count == 0 ? null : new AppSet { Name = Name, Apps = apps, UseOpenWindows = true };
        DesktopPlans.Save();
    }

    /// <summary>HDE started: the saved session taken (so it's reopened once) and opened soon.</summary>
    public static void Start(Dispatcher ui)
    {
        var saved = DesktopPlans.Current.LastSession is not null;
        var session = Take(DesktopPlans.Current);
        if (saved) DesktopPlans.Save(); // taken: a later start in this session opens nothing
        if (session is null) return;
        _later = new DispatcherTimer(Settle, DispatcherPriority.Background, (_, _) =>
        {
            Stop();
            _ = AppSets.Open(session, goHome: false);
        }, ui);
        _later.Start();
    }

    public static void Stop()
    {
        _later?.Stop();
        _later = null;
    }

    /// <summary>The session to reopen now, taken out of the plans; none if the setting is off or nothing was saved.</summary>
    public static AppSet? Take(DesktopPlans plans)
    {
        var session = plans.LastSession;
        plans.LastSession = null;
        return plans.ReopenLastSession && session is { Apps.Count: > 0 } ? session : null;
    }
}
