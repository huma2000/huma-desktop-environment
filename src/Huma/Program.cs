using System.Resources;

namespace Huma;

/// <summary>
/// Entry point. Helper modes a module runs without a user interface (the watchdog,
/// <c>--watchdog &lt;pid&gt;</c>, only waits for the main process and maybe moves a few icons) never
/// start WPF: that keeps those processes small. Everything else starts the WPF application.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Log.Since("Main");
        NetworkAccess.Lock(); // nothing but HDE's own few questions goes on the network
        Loc.AddStrings(new ResourceManager("Huma.Resources.Strings", typeof(Program).Assembly));

        // Waits for HUMA and gives other programs' windows their title bars back if it ends without doing it.
        if (args.Contains(TitleBarRecord.WatchdogArgument)) return TitleBarRecord.RunWatchdog(args);

        // HDE as the shell: the system's own tray icons (volume, battery…), in a process of their own.
        if (args.Contains(ModuleCatalog.ShellServicesArgument)) return ModuleCatalog.RunShellServices(args);

        // Magic dungeons' prompt, asked for by a locked program's launcher (or by the guard, for a start
        // while the program was open); and this account's Windows Hello allowed to open them.
        // When Windows locks, the guard has the open ones hidden until their prompt.
        // Before HDE is uninstalled (run by the installer), every locked program set free.
        // No guard, nothing locked: never turned on (or turned off). No guard but programs locked (its
        // service lost): the uninstall stops, or they could never be opened again.
        if (args.Contains(DungeonProtocol.FreeAllOption) && DungeonProtocol.InstalledGuard() is null)
            return DungeonProtocol.HasLocked(DungeonProtocol.StoreFolder()) ? 1 : 0;
        if (args.Contains(DungeonProtocol.AskOption) || args.Contains(DungeonProtocol.HelloOption) || args.Contains(DungeonProtocol.HideOption)
            || args.Contains(DungeonProtocol.FreeAllOption)) return RunDungeonPrompt(args);

        // Run by the installer before it replaces or removes the program's files: every module
        // cleans up, also those that are off (they may have been on before). Uninstalling leaves
        // nothing behind: no settings, no registry keys, no menu entries (see Uninstall).
        if (args.Contains("--exit") || args.Contains("--uninstall"))
        {
            var uninstall = args.Contains("--uninstall");
            if (uninstall)
            {
                // Before HDE is asked to end: its shell guard then gives Explorer the shell without
                // putting HDE back as the shell afterwards.
                try { ShellMode.MarkUninstalling(); }
                catch (Exception ex) { Log.Error("Marking the uninstall for the shell guard failed", ex); }
            }
            InstanceSignals.RequestExit(TimeSpan.FromSeconds(20));
            if (uninstall)
            {
                try { StartupRegistration.Set(false); }
                catch (Exception ex) { Log.Error("Removing the start-with-Windows entry failed", ex); }
                // HDE as this account's shell: Explorer's place given back, or the next sign-in would find no shell.
                try { ShellMode.Set(false); }
                catch (Exception ex) { Log.Error("Giving the shell back to Explorer failed", ex); }
            }
            foreach (var module in ModuleCatalog.Load())
                Safely(module, m => { if (uninstall) m.Uninstall(); else m.AfterExit(); });
            // HUMA's Command Palette extension: ended so its files can be replaced, or removed.
            if (uninstall) CommandPalette.RemoveForUninstall();
            else CommandPalette.StopExtension();
            if (uninstall)
            {
                InstanceSignals.EndHelpers(); // a helper still running could write its folder back
                HumaPaths.RemoveEverything();
            }
            return 0;
        }

        // From Task Manager, when something's wrong with HDE as the shell.
        if (args.Contains(ShellGuard.RescueArgument))
        {
            ShellMode.Set(false);
            InstanceSignals.RequestExit(TimeSpan.FromSeconds(20));
            ShellGuard.GiveBack(forGood: false);
            return 0;
        }

        // Started as administrator: started again with the user's ordinary rights (after the installer's
        // options above, which do run as the installer does).
        if (!Unelevated.Ensure(args)) return 0;

        // As the shell: this process only looks after the HDE it starts (and Explorer takes over if that fails).
        if (args.Contains(ShellMode.Argument) && !args.Contains(ShellGuard.Argument)) return ShellGuard.Run(args);

        HumaPaths.LookForFirstStart();
        var settings = HostSettings.Load();
        ShellMode.Started(args); // as the shell: the Shell module is loaded
        // A module's helper process (a watchdog) stops at its module: the others aren't even loaded.
        var loaded = new List<IHumaModule>();
        foreach (var module in ModuleCatalog.Each(e => ModuleCatalog.Wanted(e, settings)))
        {
            if (module.RunWithoutUi(args) is { } code) return code;
            loaded.Add(module);
        }
        IReadOnlyList<IHumaModule> modules = loaded;
        Log.Since("modules loaded");

        // Settings loaded from a file in the settings window take their place now, before any
        // module reads its own (and only in the one HUMA that runs).
        if (!InstanceSignals.Running() && SettingsTransfer.ApplyPending())
        {
            settings = HostSettings.Load();
            modules = ModuleCatalog.Load(e => ModuleCatalog.Wanted(e, settings));
        }
        return RunApp(modules, settings);
    }

    /// <summary>Magic dungeons' prompt: HDE's theme and language, without the rest of HDE (its own method, as <see cref="RunApp"/>).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int RunDungeonPrompt(string[] args)
    {
        static void Prepare()
        {
            var app = new App(); // only for the theme's resources: never run
            app.InitializeComponent();
            Theme.Initialize(ThemeSpec.Load());
            Loc.SetLanguage(HostSettings.Load().Language);
        }
        if (args.Contains(DungeonProtocol.HideOption)) return DungeonHider.Run(Prepare); // hides first, prepares only to ask
        Prepare();
        if (args.Contains(DungeonProtocol.FreeAllOption)) return DungeonPrompt.FreeAll();
        return args.Contains(DungeonProtocol.HelloOption) ? DungeonPrompt.Approve() : DungeonPrompt.Ask(args);
    }

    internal static void Safely(IHumaModule module, Action<IHumaModule> call)
    {
        try { call(module); }
        catch (Exception ex) { Log.Error($"The {module.Id} module failed", ex); }
    }

    /// <summary>
    /// In its own method, never inlined: compiling Main must not need the App type, or the WPF
    /// assemblies would be loaded into the helper processes too.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int RunApp(IReadOnlyList<IHumaModule> modules, HostSettings settings)
    {
        // What needs no UI thread goes on meanwhile: the theme and each module's settings read.
        var first = !InstanceSignals.Running();
        var theme = first ? Task.Run(ThemeSpec.Load) : null;
        var ready = first ? modules.Select(m => Task.Run(() => Safely(m, x => x.Prepare()))).ToArray() : [];
        var app = new App(modules, settings, theme, ready);
        app.InitializeComponent();
        Log.Since("the app made");
        return app.Run();
    }
}
