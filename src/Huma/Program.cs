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
        Loc.AddStrings(new ResourceManager("Huma.Resources.Strings", typeof(Program).Assembly));

        // Waits for HUMA and gives other programs' windows their title bars back if it ends without doing it.
        if (args.Contains(TitleBarRecord.WatchdogArgument)) return TitleBarRecord.RunWatchdog(args);

        // HDE as the shell: the system's own tray icons (volume, battery…), in a process of their own.
        if (args.Contains(ModuleCatalog.ShellServicesArgument)) return ModuleCatalog.RunShellServices(args);

        // Run by the installer before it replaces or removes the program's files: every module
        // cleans up, also those that are off (they may have been on before). Uninstalling leaves
        // nothing behind: no settings, no registry keys, no menu entries (see Uninstall).
        if (args.Contains("--exit") || args.Contains("--uninstall"))
        {
            InstanceSignals.RequestExit(TimeSpan.FromSeconds(20));
            var uninstall = args.Contains("--uninstall");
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

        // Started as administrator: started again with the user's ordinary rights (after the installer's
        // options above, which do run as the installer does).
        if (!Unelevated.Ensure(args)) return 0;

        HumaPaths.MoveFromJardines(); // the first start after the upgrade from Jardines
        var settings = HostSettings.Load();
        ShellMode.Started(args); // as the shell: the Shell module is loaded
        var modules = ModuleCatalog.Load(e => ModuleCatalog.Wanted(e, settings));
        foreach (var module in modules)
            if (module.RunWithoutUi(args) is { } code) return code;

        // Settings loaded from a file in the settings window take their place now, before any
        // module reads its own (and only in the one HUMA that runs).
        if (!InstanceSignals.Running() && SettingsTransfer.ApplyPending())
        {
            settings = HostSettings.Load();
            modules = ModuleCatalog.Load(e => ModuleCatalog.Wanted(e, settings));
        }
        return RunApp(modules, settings);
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
        var app = new App(modules, settings);
        app.InitializeComponent();
        return app.Run();
    }
}
