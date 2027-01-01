using System.Windows;

namespace Huma;

/// <summary>
/// The running HUMA: one per user session. Starts the modules that are on, on the UI thread, and
/// stops them (in reverse order) when it closes, when Windows signs out, or when the installer asks.
/// </summary>
public partial class App : Application
{
    private readonly IReadOnlyList<IHumaModule> _modules;
    private readonly HostSettings _settings;
    private readonly List<IHumaModule> _started = new();
    private readonly Task<ThemeSpec>? _theme;
    private readonly Task[] _ready;
    private Mutex? _mutex;
    private bool _ownsMutex;
    /// <summary>Start HUMA again once this one has closed (after turning modules on or off).</summary>
    private bool _restart;
    /// <summary>Shown while the modules start; null: turned off, or done.</summary>
    private Splash? _splash;

    /// <param name="theme">The theme being read; null: read here.</param>
    /// <param name="ready">Each module's <see cref="IHumaModule.Prepare"/>, going on; empty: none.</param>
    internal App(IReadOnlyList<IHumaModule> modules, HostSettings settings, Task<ThemeSpec>? theme = null, Task[]? ready = null)
    {
        _modules = modules;
        _settings = settings;
        _theme = theme;
        _ready = ready ?? [];
    }

    /// <summary>Only for the Main WPF generates from App.xaml, which isn't used (Program.Main starts HUMA).</summary>
    public App() : this(Array.Empty<IHumaModule>(), new HostSettings()) { }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled exception", args.Exception);
            args.Handled = true;
        };

        // A tool (the diagnostics) runs in a process of its own, also while HUMA is running: the debug
        // package starts one from the running HUMA. It doesn't start HUMA, so it isn't the instance.
        foreach (var module in _modules)
        {
            if (!module.RunTool(e.Args)) continue;
            Shutdown();
            return;
        }

        _mutex = new Mutex(true, HumaInstance.MutexName, out _ownsMutex);
        if (!_ownsMutex)
        {
            // Already running (started again from the Start menu, or by Windows' menu): hand over
            // what a module recognizes; anything else opens the settings.
            if (!_modules.Any(m => m.ForwardToRunning(e.Args))) InstanceSignals.RequestShow();
            Shutdown();
            return;
        }

        Log.Since("the app started");
        Theme.Initialize(_theme?.Result ?? ThemeSpec.Load()); // HUMA's look (theme.json), for every module
        Loc.SetLanguage(_settings.Language);
        Log.Since("the theme ready");
        if (_settings.SplashScreen && _modules.Count > 0) _splash = Splash.Show(_modules.Select(m => (m.Id, ModuleCatalog.NameOf(m.Id))).ToList());
        Log.Since("the splash shown");

        TitleBarRecord.Repair(); // windows a HUMA that ended without cleaning up left without their title bars
        StartupRegistration.Refresh(); // the program may have moved
        HumaPaths.RememberExePath(); // so helpers (the Command Palette extension) can start HUMA
        MagicLook.Settings = _settings.MagicLook; // before the modules: the gardens' keys and windows use it
        HumaSettings.OpenHandler = page => SettingsWindow.Open(_started, _settings, page, Restart);
        // The installer asks HUMA to close (Huma.exe --exit / --uninstall) before replacing it.
        InstanceSignals.Listen(Dispatcher, Shutdown, () => HumaSettings.Open());
        // HUMA's icon in the notification area, before the modules: they add their part of its menu.
        HumaTray.Start();
        Log.Since("before the modules start");
        try
        {
            StartModules(e.Args);
            Log.Since("the modules started");
            KeepLanguage();
            // The very first start: the welcome, with every module there to ask its questions.
            if (HumaPaths.FirstStart && _modules.Count > 0) WelcomeWindow.Show(_started, _settings, Restart);
        }
        finally
        {
            // Once what the modules made has been drawn.
            Dispatcher.InvokeAsync(CloseSplash, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
    }

    /// <summary>The language chosen in a module, for the next start: what shows before that module starts is in it too.</summary>
    private void KeepLanguage()
    {
        if (_settings.Language == Loc.Chosen) return;
        _settings.Language = Loc.Chosen;
        _settings.Save();
    }

    private void CloseSplash()
    {
        if (_splash is not null) Log.Time("from the start to ready", DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime);
        _splash?.Close();
        _splash = null;
    }

    /// <summary>Starts the modules that are on, then what needs them (searches, sign-out, backups, updates).</summary>
    private void StartModules(string[] args)
    {
        var context = new HumaContext(Dispatcher, args, Shutdown);
        for (var i = 0; i < _modules.Count; i++)
        {
            var module = _modules[i];
            var started = false;
            _splash?.Starting(i);
            try
            {
                if (i < _ready.Length) _ready[i].Wait();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                module.Start(context);
                Log.Time($"starting {module.Id}", clock.Elapsed);
                _started.Add(module);
                started = true;
            }
            catch (Exception ex)
            {
                Log.Error($"Starting the {module.Id} module failed", ex);
            }
            _splash?.Started(i, started);
        }
        // What HUMA offers to searches (Start's, the Command Palette's), whatever modules are on;
        // the answers they give (sums, conversions, the web search) as set on HDE's page.
        Huma.Core.Answers.SearchAnswers.Settings = _settings.Answers;
        HostSearch.Start(Dispatcher, _started);
        // Nothing on: the settings are the only way to turn something on again.
        if (_started.Count == 0) HumaSettings.Open();

        // Signing out / shutting down: modules give back what they took before Explorer saves the desktop.
        SessionEnding += (_, _) =>
        {
            foreach (var module in _started) Program.Safely(module, m => m.OnSessionEnding());
        };
        MemoryTrim.Soon(TimeSpan.FromSeconds(20)); // once start-up has settled
        SettingsBackups.Start(); // every setting backed up once a day
        Updates.Start(Dispatcher, _settings); // a new version looked for once a day (off in the settings)
    }

    /// <summary>Closes HUMA the normal way and starts it again.</summary>
    private void Restart()
    {
        _restart = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CloseSplash(); // told to close while starting
        if (_started.Count > 0) KeepLanguage();
        InstanceSignals.StopListening();
        HostSearch.Stop();
        SettingsBackups.Stop();
        Updates.Stop();
        for (var i = _started.Count - 1; i >= 0; i--) Program.Safely(_started[i], m => m.Stop());
        AdminWindows.Stop(); // after the modules (they put title bars back through it); it puts back any left, and ends
        HumaTray.Stop();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        if (_restart && ShellMode.Guarded) e.ApplicationExitCode = ShellGuard.RestartCode; // the guard starts it again, as the shell
        else if (_restart && Environment.ProcessPath is { } exe)
        {
            try { using var _ = System.Diagnostics.Process.Start(exe); }
            catch (Exception ex) { Log.Error("Starting HUMA again failed", ex); }
        }
        base.OnExit(e);
    }
}
