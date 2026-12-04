using System.Windows;
using Jardines.Services;

namespace Jardines;

public partial class App : Application
{

    private Mutex? _mutex;
    private bool _ownsMutex;
    private GardenManager? _manager;
    private TrayIcon? _tray;
    private DesktopWatcher? _watcher;
    private DesktopMouseHook? _hook;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains("--diag"))
        {
            Diagnostics.Run();
            Shutdown();
            return;
        }
        if (e.Args.Contains("--diag-park"))
        {
            Diagnostics.RunParkTest();
            Shutdown();
            return;
        }

        _mutex = new Mutex(true, Program.InstanceMutexName, out _ownsMutex);
        if (!_ownsMutex)
        {
            // Already running (started again from the Start menu, say): show its settings instead.
            InstanceControl.RequestShow(setup: e.Args.Contains("--setup"));
            Shutdown();
            return;
        }

        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled exception", args.Exception);
            args.Handled = true;
        };

        var store = new ConfigStore();
        // No settings file yet: the very first run, which starts with the setup wizard.
        var firstRun = !System.IO.File.Exists(store.ConfigPath);
        var config = store.Load();
        store.BackUpIfDue(DateTime.Today);
        Loc.SetLanguage(config.Language);
        Theme.Initialize(config.Theme);
        _manager = new GardenManager(config, store);
        Watchdog.Launch(); // before anything gets parked or hidden
        _manager.Start(createDefaultGarden: !firstRun);

        _tray = new TrayIcon(_manager);
        if (store.RecoveredFrom is { } day)
        {
            _manager.SaveNow(); // the damaged file was kept aside; this replaces it
            _tray.ShowBalloon(Loc.Format("SettingsRecovered", day.ToString("D", Loc.Culture)));
        }
        _watcher = new DesktopWatcher(_manager, Dispatcher);

        _hook = new DesktopMouseHook(Dispatcher, _manager);
        _hook.Install();

        Hotkeys.Initialize(_manager);
        PeekTaskbarButton.Apply(_manager);
        MemoryTrim.Soon(TimeSpan.FromSeconds(20)); // once start-up has settled
        _manager.PageChanged += () => Views.PageIndicator.Show(_manager);

        // The installer asks Jardines to close (Jardines.exe --exit / --uninstall) before replacing it.
        // Started again while running: open the settings.
        var running = _manager;
        // Jardines.exe --setup: the setup wizard.
        InstanceControl.Listen(Dispatcher, Shutdown, () => Views.SettingsWindow.Open(running),
            () => Views.SetupWizard.Run(running));

        // Signing out / shutting down: give parked icons back before Explorer saves the desktop layout.
        SessionEnding += (_, _) => _manager.OnSessionEnding();

        if (firstRun || e.Args.Contains("--setup"))
        {
            Dispatcher.InvokeAsync(() => Views.SetupWizard.Run(running, firstRun),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        InstanceControl.StopListening();
        Hotkeys.Shutdown();
        PeekTaskbarButton.Remove();
        _hook?.Dispose();
        _watcher?.Dispose();
        _manager?.Shutdown();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
