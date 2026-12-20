using System.Windows.Threading;

namespace Huma.Core;

/// <summary>
/// One of HUMA's modules (gardens, docks, the magic wheel…). The host program creates each enabled
/// module once and calls it at these moments; a module that is turned off is never loaded.
/// Creating a module must be cheap and must not touch WPF: the host also creates modules in small
/// helper processes (the watchdog, <c>--exit</c>) that never start the user interface.
/// </summary>
public interface IHumaModule
{
    /// <summary>A short, stable name ("gardens"), used for its settings section and in logs.</summary>
    string Id { get; }

    /// <summary>
    /// Before any user interface exists: a module that recognizes <paramref name="args"/> as one of
    /// its helper modes (a watchdog, say) runs it and returns the exit code. Null: not this module's.
    /// </summary>
    int? RunWithoutUi(string[] args) => null;

    /// <summary>
    /// HUMA is already running and was started again: hand <paramref name="args"/> to the running
    /// one if they're this module's (open something, a request from Windows' menu). True: handled.
    /// </summary>
    bool ForwardToRunning(string[] args) => false;

    /// <summary>
    /// On the UI thread, before modules start: a one-off tool asked for on the command line (a
    /// diagnostic, say). True: it ran, and HUMA closes without starting the modules.
    /// </summary>
    bool RunTool(string[] args) => false;

    /// <summary>
    /// On a thread of its own while HDE gets ready, over before <see cref="Start"/>: what needn't be
    /// done on the UI thread, such as reading the settings. No windows, nothing changed in Windows.
    /// </summary>
    void Prepare() { }

    /// <summary>On the UI thread, once HUMA is up and owns the single-instance lock.</summary>
    void Start(HumaContext context);

    /// <summary>The module's pages in HUMA's settings window (asked after <see cref="Start"/>).</summary>
    IEnumerable<SettingsPage> SettingsPages() => Array.Empty<SettingsPage>();

    /// <summary>
    /// Its part of HDE's welcome at the very first start (asked after <see cref="Start"/>, only
    /// then). Null: nothing of its own to ask; the welcome still describes it.
    /// </summary>
    WelcomePart? Welcome() => null;

    /// <summary>
    /// "Make everything follow the theme": put what has its own colours, font or corners back to
    /// the theme's ("Automatic"), saved and shown at once.
    /// </summary>
    void FollowTheme() { }

    /// <summary>HUMA is closing the normal way: give back anything taken from the desktop.</summary>
    void Stop();

    /// <summary>Windows is signing out or shutting down: Explorer saves the desktop next.</summary>
    void OnSessionEnding() { }

    /// <summary><c>--exit</c>, after the running HUMA closed: stop what this module runs outside HUMA.</summary>
    void AfterExit() { }

    /// <summary><c>--uninstall</c>, after the running HUMA closed: remove what it set up for this user.</summary>
    void Uninstall() { }
}

/// <summary>What the host gives a module when it starts.</summary>
public sealed class HumaContext
{
    public HumaContext(Dispatcher ui, string[] args, Action shutdown)
    {
        Ui = ui;
        Args = args;
        Shutdown = shutdown;
    }

    /// <summary>The UI thread's dispatcher.</summary>
    public Dispatcher Ui { get; }

    /// <summary>The command line HUMA was started with.</summary>
    public string[] Args { get; }

    /// <summary>Closes HUMA the normal way (every module is stopped first).</summary>
    public Action Shutdown { get; }
}

/// <summary>Marks the class of a module's assembly that implements <see cref="IHumaModule"/>.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class HumaModuleAttribute : Attribute
{
    public HumaModuleAttribute(Type moduleType) => ModuleType = moduleType;

    public Type ModuleType { get; }
}

/// <summary>Names every HUMA process agrees on.</summary>
public static class HumaInstance
{
    /// <summary>Held by the running HUMA; the watchdog checks it to know whether HUMA came back.</summary>
    public const string MutexName = @"Local\HUMA.SingleInstance";

    /// <summary>The program's process name.</summary>
    public const string ProcessName = "Huma";
}
