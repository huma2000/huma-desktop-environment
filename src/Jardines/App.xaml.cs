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
        var config = store.Load();
        Loc.SetLanguage(config.Language);
        Theme.Initialize(config.Theme);
        _manager = new GardenManager(config, store);
        Watchdog.Launch(); // before anything gets parked or hidden
        _manager.Start();

        _tray = new TrayIcon(_manager);
        _watcher = new DesktopWatcher(_manager, Dispatcher);

        _hook = new DesktopMouseHook(Dispatcher, _manager);
        _hook.Install();

        Hotkeys.Initialize(_manager);
        MemoryTrim.Soon(TimeSpan.FromSeconds(20)); // once start-up has settled
        _manager.PageChanged += () => Views.PageIndicator.Show(_manager);

        // The installer asks Jardines to close (Jardines.exe --exit / --uninstall) before replacing it.
        InstanceControl.Listen(Dispatcher, Shutdown);

        // Signing out / shutting down: give parked icons back before Explorer saves the desktop layout.
        SessionEnding += (_, _) => _manager.OnSessionEnding();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        InstanceControl.StopListening();
        Hotkeys.Shutdown();
        _hook?.Dispose();
        _watcher?.Dispose();
        _manager?.Shutdown();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
