using Huma.Spikes;

// dotnet run --project tools/spikes -- <spike> [options]
return args.FirstOrDefault() switch
{
    "radial" => RadialNoActivate.Run(args.Contains("--check")),
    "appbar" => AppBarSpike.Run(args.Skip(1).FirstOrDefault() ?? "left"),
    "hide-taskbar" => HideTaskbarSpike.Run(),
    "tray" => TraySpike.Run(),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("""
        Spikes (see tools/spikes/README.md):
          radial [--check]          a menu that never takes the focus and sends keys to the window underneath
          appbar [left|top|right|bottom]  reserves an edge of the main screen like the taskbar does
          hide-taskbar              hides Windows' taskbars until Enter, then shows them again
          tray                      receives the notification area icons, passing them on to Explorer
        """);
    return 1;
}
