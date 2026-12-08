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
        var modules = ModuleCatalog.Load();
        foreach (var module in modules)
            if (module.RunWithoutUi(args) is { } code) return code;

        // Run by the installer before it replaces or removes the program's files.
        if (args.Contains("--exit"))
        {
            InstanceExit.Request(TimeSpan.FromSeconds(20));
            foreach (var module in modules) Safely(module, m => m.AfterExit());
            return 0;
        }
        if (args.Contains("--uninstall"))
        {
            InstanceExit.Request(TimeSpan.FromSeconds(20));
            try { StartupRegistration.Set(false); }
            catch (Exception ex) { Log.Error("Removing the start-with-Windows entry failed", ex); }
            foreach (var module in modules) Safely(module, m => m.Uninstall());
            return 0;
        }

        return RunApp(modules);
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
    private static int RunApp(IReadOnlyList<IHumaModule> modules)
    {
        var app = new App(modules);
        app.InitializeComponent();
        return app.Run();
    }
}
