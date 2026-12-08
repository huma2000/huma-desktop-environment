using System.Windows;

namespace Huma;

/// <summary>
/// The running HUMA: one per user session. Starts the modules on the UI thread, and stops them
/// (in reverse order) when it closes, when Windows signs out, or when the installer asks.
/// </summary>
public partial class App : Application
{
    private readonly IReadOnlyList<IHumaModule> _modules;
    private readonly List<IHumaModule> _started = new();
    private Mutex? _mutex;
    private bool _ownsMutex;

    internal App(IReadOnlyList<IHumaModule> modules) => _modules = modules;

    /// <summary>Only for the Main WPF generates from App.xaml, which isn't used (Program.Main starts HUMA).</summary>
    public App() : this(Array.Empty<IHumaModule>()) { }

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, HumaInstance.MutexName, out _ownsMutex);
        if (!_ownsMutex)
        {
            // Already running (started again from the Start menu, or by Windows' menu): hand over.
            foreach (var module in _modules)
                if (module.ForwardToRunning(e.Args)) break;
            Shutdown();
            return;
        }

        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled exception", args.Exception);
            args.Handled = true;
        };

        foreach (var module in _modules)
        {
            if (!module.RunTool(e.Args)) continue;
            Shutdown();
            return;
        }

        StartupRegistration.Refresh(); // the program may have moved, or been renamed by an upgrade
        // The installer asks HUMA to close (Huma.exe --exit / --uninstall) before replacing it.
        InstanceExit.Listen(Dispatcher, Shutdown);
        var context = new HumaContext(Dispatcher, e.Args, Shutdown);
        foreach (var module in _modules)
        {
            try
            {
                module.Start(context);
                _started.Add(module);
            }
            catch (Exception ex)
            {
                Log.Error($"Starting the {module.Id} module failed", ex);
            }
        }

        // Signing out / shutting down: modules give back what they took before Explorer saves the desktop.
        SessionEnding += (_, _) =>
        {
            foreach (var module in _started) Program.Safely(module, m => m.OnSessionEnding());
        };
        MemoryTrim.Soon(TimeSpan.FromSeconds(20)); // once start-up has settled
    }

    protected override void OnExit(ExitEventArgs e)
    {
        InstanceExit.StopListening();
        for (var i = _started.Count - 1; i >= 0; i--) Program.Safely(_started[i], m => m.Stop());
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
