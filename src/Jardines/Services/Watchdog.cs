using System.Diagnostics;
using Jardines.Models;
using Jardines.Native;

namespace Jardines.Services;

/// <summary>
/// A second, idle Jardines process (<c>Jardines.exe --watchdog &lt;pid&gt;</c>) that waits for the main
/// one to end. If it ended without cleaning up (crash, killed, power button in the task manager),
/// the watchdog brings parked icons back into view and switches desktop icons back on if quick-hide
/// had them off, so a dead Jardines never leaves the desktop looking empty.
/// </summary>
internal static class Watchdog
{
    public const string Argument = "--watchdog";

    /// <summary>Starts a watchdog for this process.</summary>
    public static void Launch()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            Process.Start(new ProcessStartInfo(exe, $"{Argument} {Environment.ProcessId}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Starting the watchdog failed", ex);
        }
    }

    /// <summary>Runs in the watchdog process: waits for the main process, then recovers if needed.</summary>
    public static void Run(string[] args)
    {
        var i = Array.IndexOf(args, Argument);
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return;

        try
        {
            using var main = Process.GetProcessById(pid);
            // It only waits from here on: give back the memory start-up used.
            GC.Collect();
            NativeMethods.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
            main.WaitForExit();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }

        // Explorer may be restarting at the same moment; keep trying for a minute.
        var store = new ConfigStore();
        for (var attempt = 0; attempt < 60; attempt++)
        {
            Thread.Sleep(1000);
            if (Mutex.TryOpenExisting(App.InstanceMutexName, out var running))
            {
                running.Dispose();
                return; // Jardines was started again; it cleans up itself
            }

            var config = store.Load();
            if (!config.IconsParkedByJardines && !config.IconsHiddenByJardines) return; // stopped cleanly
            try
            {
                if (Recover(config))
                {
                    store.Save(config);
                    return;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Watchdog recovery failed", ex);
            }
        }
    }

    /// <returns>false if Explorer's desktop isn't available yet (try again later).</returns>
    private static bool Recover(AppConfig config)
    {
        if (config.IconsHiddenByJardines)
        {
            if (DesktopShell.FindDefView() == IntPtr.Zero) return false;
            DesktopShell.SetIconsVisible(true);
            config.IconsHiddenByJardines = false;
        }

        if (config.IconsParkedByJardines)
        {
            var icons = new DesktopIcons();
            using var snap = icons.Snapshot();
            if (snap is null) return false;

            var display = DisplaySetup.Current();
            var fallback = new NativeMethods.POINT(display.Primary.Work.Left + 16, display.Primary.Work.Top + 16);
            var plan = snap.Icons
                .Where(icon => IconParking.IsParked(icon.Position, snap.Spacing))
                .Select(icon => (icon, AnchorOf(config, icon.Name, display) ?? fallback))
                .ToList();
            icons.Position(IconParking.PlanRescue(snap, display, plan, Array.Empty<NativeMethods.RECT>()));
            config.IconsParkedByJardines = false;
        }
        return true;
    }

    /// <summary>Top-left of the garden an icon belongs to, as it was laid out for this display setup.</summary>
    private static NativeMethods.POINT? AnchorOf(AppConfig config, string name, DisplaySetup display)
    {
        var garden = config.Gardens.FirstOrDefault(g =>
            g.Kind == GardenKind.Standard && g.AllItems.Contains(name, StringComparer.OrdinalIgnoreCase));
        if (garden is null) return null;

        var placement = garden.Placements.GetValueOrDefault(display.Key)
                        ?? (garden.Placements.Values.FirstOrDefault() is { } any ? PlacementMath.Remap(any, display) : null);
        if (placement is null) return null;

        var r = PlacementMath.ToPixels(placement, placement.Height, display);
        var scale = (display.ByDevice(placement.Monitor) ?? display.Primary).Scale;
        return new NativeMethods.POINT(r.Left + (int)(10 * scale), r.Top + (int)(40 * scale)); // below the title bar
    }
}
