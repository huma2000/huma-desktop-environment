using System.IO;
using System.Diagnostics;
using Jardines.Models;
using Jardines.Native;

namespace Jardines.Services;

/// <summary>
/// A second, idle Jardines process (<c>Huma.exe --watchdog &lt;pid&gt;</c>) that waits for the main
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

        var store = new ConfigStore();
        if (store.Load().RestartAfterSessionEnd)
        {
            RestartAfterCancelledSignOut(store);
            return;
        }

        // Explorer may be restarting at the same moment; keep trying for a minute.
        for (var attempt = 0; attempt < 60; attempt++)
        {
            Thread.Sleep(1000);
            if (JardinesIsRunning()) return; // started again: it cleans up itself

            var config = store.Load();
            if (!config.IconsParkedByJardines && !config.IconsHiddenByJardines && !config.ExplorerIconsOffForHde) return; // stopped cleanly
            try
            {
                // Checked again right before saving: a Jardines started meanwhile owns the config now.
                if (Recover(config) && !JardinesIsRunning())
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

    private static bool JardinesIsRunning()
    {
        if (!Mutex.TryOpenExisting(HumaInstance.MutexName, out var running)) return false;
        running.Dispose();
        return true;
    }

    /// <summary>
    /// Jardines closed because Windows was signing out or shutting down. On a real sign-out this
    /// process ends too; if it's still here once Windows is no longer shutting down, the sign-out was
    /// cancelled (an app said no), so Jardines is started again.
    /// </summary>
    private static void RestartAfterCancelledSignOut(ConfigStore store)
    {
        for (var waited = 0; waited < 15 * 60; waited += 5)
        {
            Thread.Sleep(5000);
            if (JardinesIsRunning()) return;
            // Still signing out (e.g. the "apps are preventing sign-out" screen is up): keep waiting.
            if (NativeMethods.GetSystemMetrics(NativeMethods.SM_SHUTTINGDOWN) != 0 || waited < 15) continue;

            var config = store.Load();
            config.RestartAfterSessionEnd = false;
            store.Save(config);
            try
            {
                if (Environment.ProcessPath is { } exe && File.Exists(exe))
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("Starting Jardines again after a cancelled sign-out failed", ex);
            }
            return;
        }
    }

    /// <returns>false if Explorer's desktop isn't available yet, or icons are still off screen (try again later).</returns>
    private static bool Recover(AppConfig config)
    {
        if (config.ExplorerIconsOffForHde)
        {
            // HDE drew the desktop: Explorer's icons go where it showed them, and are drawn again.
            var icons = new DesktopIcons();
            using (var snap = icons.Snapshot())
            {
                if (snap is null) return false;
                if (config.DesktopDrawn) GardenManager.PlaceLooseIcons(icons, snap, config, DisplaySetup.Current());
            }
            icons.ShowAfterHde();
            if (icons.ExplorerDraws() == false) return false;
            config.ExplorerIconsOffForHde = false;
        }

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
                .Select(icon => (icon, config.QuickHiddenAt?.TryGetValue(icon.Name, out var xy) == true && xy.Length == 2
                    ? new NativeMethods.POINT(xy[0] + snap.Origin.X, xy[1] + snap.Origin.Y) // quick-hidden: back to its spot
                    : AnchorOf(config, icon.Name, display) ?? fallback))
                .ToList();
            icons.Position(IconParking.PlanRescue(snap, display, plan, Array.Empty<NativeMethods.RECT>()));

            // Only done once nothing is left at the parking spot (a move can fail while Explorer is busy).
            using var after = icons.Snapshot();
            if (after is null || after.Icons.Any(icon => IconParking.IsParked(icon.Position, after.Spacing))) return false;
            config.IconsParkedByJardines = false;
            config.QuickHiddenAt = null;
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
