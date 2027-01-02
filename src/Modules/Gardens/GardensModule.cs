using Gardens.Services;

[assembly: HumaModule(typeof(Gardens.GardensModule))]

namespace Gardens;

/// <summary>
/// The Gardens module: gardens and folder portals on the desktop. Started by HUMA's host on the
/// UI thread; owns its tray icon, hooks, watchers and the Command Palette's search answers.
/// </summary>
public sealed class GardensModule : IHumaModule
{
    private static GardensModule? _current;

    private GardenManager? _manager;
    /// <summary>The gardens had never run (no settings of theirs yet).</summary>
    private bool _firstRun;
    private TrayIcon? _tray;
    private DesktopWatcher? _watcher;
    private DesktopMouseHook? _hook;
    private DesktopKeyHook? _keys;
    private SearchServer? _searchServer;

    public string Id => "gardens";

    /// <summary>A note from the tray icon (nothing if the tray icon isn't there yet).</summary>
    public static void ShowBalloon(string text) => _current?._tray?.ShowBalloon(text);

    // ------------------------------------------------------------ helper processes

    public int? RunWithoutUi(string[] args)
    {
        if (!args.Contains(Watchdog.Argument)) return null;
        Watchdog.Run(args);
        return 0;
    }

    public void Uninstall() => ShellMenuEntries.Remove();

    /// <summary>
    /// Started again while running: a label or a rule from Windows' menu, or the setup wizard.
    /// Anything else isn't this module's (the host opens the settings).
    /// </summary>
    public bool ForwardToRunning(string[] args)
    {
        if (InstanceControl.LabelArgument(args) is { } label) InstanceControl.RequestLabel(label.Label, label.Path);
        else if (InstanceControl.RuleArgument(args) is { } item) InstanceControl.RequestRule(item);
        else if (args.Contains("--setup")) InstanceControl.RequestSetup();
        else return false;
        return true;
    }

    public bool RunTool(string[] args)
    {
        if (args.Contains("--diag"))
        {
            Diagnostics.Run();
            return true;
        }
        if (args.Contains("--diag-park"))
        {
            Diagnostics.RunParkTest();
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------ running

    public void FollowTheme() => _manager?.FollowTheme();

    private ConfigStore? _store;

    /// <summary>The settings read while HDE gets ready.</summary>
    public void Prepare() => (_store = new ConfigStore()).ReadAhead();

    public void Start(HumaContext context)
    {
        _current = this;
        var args = context.Args;
        var dispatcher = context.Ui;

        var store = _store ??= new ConfigStore();
        // No settings file yet: the very first run, which starts with the setup wizard.
        var firstRun = _firstRun = !System.IO.File.Exists(store.ConfigPath);
        var config = store.Load();
        store.BackUpIfDue(DateTime.Today);
        Loc.SetLanguage(config.Language);
        Theme.Adopt(config.Theme); // light or dark was Gardens' setting before HUMA's theme: taken over once
        _manager = new GardenManager(config, store);
        Watchdog.Launch(); // before anything gets parked or hidden
        _manager.Start(createDefaultGarden: !firstRun);

        _tray = new TrayIcon(_manager);
        if (store.RecoveredFrom is { } day)
        {
            _manager.SaveNow(); // the damaged file was kept aside; this replaces it
            _tray.ShowBalloon(Loc.Format("SettingsRecovered", day.ToString("D", Loc.Culture)));
        }
        _watcher = new DesktopWatcher(_manager, dispatcher);
        _manager.StartCatchingUp(); // once watched, so nothing comes in between

        _hook = new DesktopMouseHook(dispatcher, _manager);
        _hook.Install();
        _keys = new DesktopKeyHook(dispatcher, _manager);
        _keys.Install();
        // Results for the Command Palette's Gardens page (only asked for if the extension is installed).
        _searchServer = new SearchServer(dispatcher, _manager);
        _searchServer.Start();

        Hotkeys.Initialize(_manager);
        // What the shortcuts do, also for other modules' buttons and menus ("gardens.Search").
        foreach (var name in Hotkeys.Global)
        {
            var key = "Hotkey" + name;
            HumaActions.Register(CommandPrefix + name, () => Loc.Get(key), Hotkeys.ActionFor(_manager, name));
            // Also on HUMA's Shortcuts page, with every module's.
            var manager = _manager;
            HumaShortcuts.Register(new HumaShortcut(CommandPrefix + name, () => Loc.Get("GardensName"), () => Loc.Get(key),
                () => Hotkeys.Get(manager.Config.Shortcuts, name),
                keys =>
                {
                    Hotkeys.Set(manager.Config.Shortcuts, name, keys ?? "");
                    manager.RequestSave();
                    Hotkeys.Bind();
                },
                () => Hotkeys.IsRegistered(name), Hotkeys.Suspend));
        }
        // The desktop's other pages, for HUMA's searches (Start, the Command Palette).
        var pages = _manager;
        HumaSearch.AddSource("gardens", () => Enumerable.Range(0, pages.Config.Pages.Count)
            .Where(i => i != pages.Config.CurrentPage)
            .Select(i => new HumaFind($"page:{i}", Loc.Format("GardensFindPage", pages.PageName(i)), "", "", "page", () => pages.SetPage(i))));
        PeekTaskbarButton.Apply(_manager);
        _manager.PageChanged += () => Views.PageIndicator.Show(_manager);

        var running = _manager;
        // --setup: the setup wizard. --rule "path": "Always put files like this…" from Windows' menu.
        InstanceControl.Listen(dispatcher, () => Views.SetupWizard.Run(running), path => Views.RuleFromItemDialog.Show(running, path));
        // --label red "path": a label from Windows' menu (once per selected item). Started by it
        // while not running: the request waits as a file and is taken now.
        if (InstanceControl.LabelArgument(args) is { } ownLabel) InstanceControl.RequestLabel(ownLabel.Label, ownLabel.Path);
        InstanceControl.ListenForLabels(dispatcher, requests =>
        {
            foreach (var group in requests.GroupBy(r => r.Label)) running.SetLabel(group.Select(r => r.Path), group.Key);
        });
        ShellMenuEntries.Apply(config.ShellMenuEntries);

        // Started by one of the menu entries while it wasn't running: do what was asked once it's up.
        if (!firstRun && InstanceControl.RuleArgument(args) is { } ruleItem)
            dispatcher.InvokeAsync(() => Views.RuleFromItemDialog.Show(running, ruleItem), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        else if (!firstRun && args.Contains("--settings"))
            dispatcher.InvokeAsync(() => Views.SettingsPanel.Open(running), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        // The very first start of HDE: its welcome has the gardens' pages (Welcome below).
        if ((firstRun && !HumaPaths.FirstStart) || args.Contains("--setup"))
        {
            dispatcher.InvokeAsync(() => Views.SetupWizard.Run(running, firstRun),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>In HDE's welcome: a garden for each kind of thing on the desktop, and the search.</summary>
    public WelcomePart? Welcome()
    {
        if (_manager is not { } manager || !_firstRun) return null;
        var setup = new Views.GardenSetup(manager, firstRun: true);
        // Auto arrange and Align to grid must be off: asked here, not in a message of its own.
        var arrange = manager.ExplorerArranges ? WelcomeKit.Check(Loc.Get("WelcomeArrange"), true, Loc.Get("WelcomeArrangeHint")) : default;
        return new WelcomePart(new[]
        {
            new WelcomeStep(Loc.Get("SetupGardensHeading"), () =>
            {
                var page = new System.Windows.Controls.StackPanel();
                page.Children.Add(Views.GardenSetup.Paragraphs(Loc.Get("WelcomeGardensText")));
                if (arrange.Block is { } block)
                {
                    if (block.Parent is System.Windows.Controls.Panel old) old.Children.Remove(block);
                    page.Children.Add(block);
                }
                page.Children.Add(setup.GardensPage());
                return page;
            }),
            new WelcomeStep(Loc.Get("PtHeading"), setup.PowerToysPage),
        }, () =>
        {
            if (arrange.Box?.IsChecked == true) manager.FixArrangeFlags(); // before any icon goes into a garden
            setup.Apply();
        })
        {
            Skipped = setup.Skipped,
            Summary = setup.Summary,
        };
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_manager is not { } manager) yield break;
        yield return new SettingsPage(Views.SettingsPanel.PageId, Loc.Get("GardensName"), () => new Views.SettingsPanel(manager));
    }

    /// <summary>The start of this module's command ids.</summary>
    public const string CommandPrefix = "gardens.";

    /// <summary>Signing out / shutting down: give parked icons back before Explorer saves the desktop layout.</summary>
    public void OnSessionEnding() => _manager?.OnSessionEnding();

    public void Stop()
    {
        InstanceControl.StopListening();
        Hotkeys.Shutdown();
        HumaActions.Unregister(CommandPrefix);
        HumaShortcuts.Unregister(CommandPrefix);
        HumaSearch.RemoveSource("gardens");
        PeekTaskbarButton.Remove();
        _hook?.Dispose();
        _keys?.Dispose();
        _searchServer?.Dispose();
        _watcher?.Dispose();
        _manager?.Shutdown();
        _tray?.Dispose();
        _current = null;
    }
}
