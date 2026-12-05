using Jardines.Services;

namespace Jardines;

/// <summary>
/// Entry point. The watchdog (<c>--watchdog &lt;pid&gt;</c>) only waits for the main process and maybe
/// moves a few icons, so it runs without starting WPF at all: that keeps the second process small.
/// Everything else starts the WPF application.
/// </summary>
public static class Program
{
    /// <summary>Held by the running Jardines; the watchdog checks it to know whether Jardines came back.</summary>
    public const string InstanceMutexName = @"Local\Jardines.SingleInstance";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(Watchdog.Argument))
        {
            Watchdog.Run(args);
            return 0;
        }
        // Run by the installer before it replaces or removes the program's files.
        if (args.Contains("--exit"))
        {
            InstanceControl.RequestExit(TimeSpan.FromSeconds(20));
            PowerToys.StopExtension();
            return 0;
        }
        if (args.Contains("--uninstall"))
        {
            InstanceControl.Uninstall();
            return 0;
        }

        return RunApp();
    }

    /// <summary>
    /// In its own method, never inlined: compiling Main must not need the App type, or the WPF
    /// assemblies would be loaded into the watchdog too.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
