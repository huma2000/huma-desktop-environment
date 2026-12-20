using System.Windows.Threading;

namespace MagicSets.Services;

/// <summary>
/// Reopening the last session (v0.36), as Plasma, GNOME and macOS do: when the setting is on, the
/// apps open at sign-out are saved (as an app set, every desktop) and opened again in their places
/// the next time HDE starts, which is at sign-in when it starts with Windows or is the shell. Saved
/// only at sign-out, and forgotten once reopened, so starting HDE again during a session opens
/// nothing. Windows already open by then are moved into place instead of opened twice, and what may
/// open by itself at sign-in (startup programs, Windows' own "restart apps") is given a few seconds
/// to: only those apps wait, the rest open at once.
/// </summary>
internal static class LastSession
{
    /// <summary>How long after HDE starts: just enough for the modules to finish starting.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1);

    /// <summary>How long a startup program, or (with Windows' "restart apps" on) any app, is left to open by itself.</summary>
    internal static readonly TimeSpan StartupWait = TimeSpan.FromSeconds(8), RestartWait = TimeSpan.FromSeconds(3);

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
            var startup = Programs(StartupPrograms.List());
            var restarts = WindowsRestartsApps();
            _ = AppSets.Open(session, goHome: false, item => WaitFor(item, startup, restarts));
        }, ui);
        _later.Start();
    }

    /// <summary>How long an app is left to open by itself before it's started: nothing, unless something else starts it at sign-in.</summary>
    internal static TimeSpan WaitFor(AppSetItem item, IReadOnlyList<StartupProgram> startup, bool restarts) =>
        startup.Any(p => Starts(p, item)) ? StartupWait : restarts ? RestartWait : TimeSpan.Zero;

    /// <summary>A program started at sign-in: its app ID (if its shortcut says one), its file and its arguments.</summary>
    internal sealed record StartupProgram(string? AppId, string? File, string Arguments);

    /// <summary>The startup programs, each shortcut read once (not again for every app of the session).</summary>
    internal static List<StartupProgram> Programs(IEnumerable<StartupPrograms.Entry> entries) => entries.Select(e =>
    {
        var (appId, file) = e.File.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Huma.Core.Native.WindowApps.Shortcut(e.File) : (null, e.File);
        return new StartupProgram(appId, file, e.Arguments);
    }).ToList();

    /// <summary>Whether a startup program is the app: the same program, a shortcut to it, or a starter given its name ("Update.exe --processStart App.exe").</summary>
    internal static bool Starts(StartupProgram program, AppSetItem item)
    {
        if (program.AppId is { } appId && string.Equals(appId, item.AppId, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(item.Program)) return false;
        var name = System.IO.Path.GetFileName(item.Program);
        return string.Equals(System.IO.Path.GetFileName(program.File), name, StringComparison.OrdinalIgnoreCase)
            || program.Arguments.Contains(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows' "save my restartable apps and restart them when I sign back in".</summary>
    private static bool WindowsRestartsApps() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows NT\CurrentVersion\Winlogon", "RestartApps", 0) is 1;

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
