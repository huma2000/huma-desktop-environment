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
    private DesktopDoubleClickHook? _hook;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains("--diag"))
        {
            Diagnostics.Run();
            Shutdown();
            return;
        }

        _mutex = new Mutex(true, @"Local\Jardines.SingleInstance", out _ownsMutex);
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
        _manager = new GardenManager(config, store);
        _manager.Start();

        _tray = new TrayIcon(_manager);
        _watcher = new DesktopWatcher(_manager, Dispatcher);

        _hook = new DesktopDoubleClickHook(Dispatcher, () => _manager.Config.QuickHideTrigger, _manager.IsIconAt);
        _hook.DesktopDoubleClicked += _manager.ToggleQuickHide;
        _hook.Install();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hook?.Dispose();
        _watcher?.Dispose();
        _manager?.Shutdown();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
