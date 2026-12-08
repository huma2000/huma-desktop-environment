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
    private DesktopKeyHook? _keys;
    private SearchServer? _searchServer;

    /// <summary>A note from the tray icon (nothing if the tray icon isn't there yet).</summary>
    public static void ShowBalloon(string text) => (Current as App)?._tray?.ShowBalloon(text);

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
            if (InstanceControl.LabelArgument(e.Args) is { } label) InstanceControl.RequestLabel(label.Label, label.Path);
            else if (InstanceControl.RuleArgument(e.Args) is { } item) InstanceControl.RequestRule(item);
            else InstanceControl.RequestShow(setup: e.Args.Contains("--setup"));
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
        _keys = new DesktopKeyHook(Dispatcher, _manager);
        _keys.Install();
        // Results for the Command Palette's Jardines page (only asked for if the extension is installed).
        _searchServer = new SearchServer(Dispatcher, _manager);
        _searchServer.Start();
        PowerToys.RememberExePath(); // so the extension can start Jardines when it isn't running

        Hotkeys.Initialize(_manager);
        PeekTaskbarButton.Apply(_manager);
        MemoryTrim.Soon(TimeSpan.FromSeconds(20)); // once start-up has settled
        _manager.PageChanged += () => Views.PageIndicator.Show(_manager);

        // The installer asks Jardines to close (Jardines.exe --exit / --uninstall) before replacing it.
        // Started again while running: open the settings.
        var running = _manager;
        // Jardines.exe --setup: the setup wizard.
        // Jardines.exe --rule "path": "Always put files like this…" from Windows' menu.
        InstanceControl.Listen(Dispatcher, Shutdown, () => Views.SettingsWindow.Open(running),
            () => Views.SetupWizard.Run(running), path => Views.RuleFromItemDialog.Show(running, path));
        // Jardines.exe --label red "path": a label from Windows' menu (once per selected item). Started
        // by it while not running: the request waits as a file and is taken now.
        if (InstanceControl.LabelArgument(e.Args) is { } ownLabel) InstanceControl.RequestLabel(ownLabel.Label, ownLabel.Path);
        InstanceControl.ListenForLabels(Dispatcher, requests =>
        {
            foreach (var group in requests.GroupBy(r => r.Label)) running.SetLabel(group.Select(r => r.Path), group.Key);
        });
        ShellMenuEntries.Apply(config.ShellMenuEntries);

        // Signing out / shutting down: give parked icons back before Explorer saves the desktop layout.
        SessionEnding += (_, _) => _manager.OnSessionEnding();

        // Started by one of the menu entries while it wasn't running: do what was asked once it's up.
        if (!firstRun && InstanceControl.RuleArgument(e.Args) is { } ruleItem)
            Dispatcher.InvokeAsync(() => Views.RuleFromItemDialog.Show(running, ruleItem), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        else if (!firstRun && e.Args.Contains("--settings"))
            Dispatcher.InvokeAsync(() => Views.SettingsWindow.Open(running), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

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
        _keys?.Dispose();
        _searchServer?.Dispose();
        _watcher?.Dispose();
        _manager?.Shutdown();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
