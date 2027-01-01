using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Huma;

/// <summary>
/// What Windows really starts when HDE is this account's shell: a small process without a user
/// interface that starts HDE and stays behind it, so the account is never left with an empty screen.
/// HDE crashed: it's started again. It keeps crashing: Explorer gets its place back for good, and the
/// user is told. HDE closed on purpose: Explorer takes over for this session.
/// </summary>
internal static class ShellGuard
{
    /// <summary>Given to the HDE the guard starts.</summary>
    public const string Argument = "--guarded";
    /// <summary>For the user, from Task Manager's "Run new task": Explorer back as the shell, for good.</summary>
    public const string RescueArgument = "--explorer";
    /// <summary>HDE ended to be started again.</summary>
    public const int RestartCode = 77;
    private const int MostFalls = 3;
    private const int EndedBySignOut = 0x40010004; // DBG_TERMINATE_PROCESS
    private static readonly TimeSpan FallsWithin = TimeSpan.FromMinutes(2);

    /// <summary>What the guard asks and does, apart so that it can be tested without doing it.</summary>
    internal sealed record World(Func<int> RunHde, Func<bool> SigningOut, Func<bool> HdeElsewhere, Action<bool> GiveBack, Func<DateTime> Now, Action<TimeSpan> Wait);

    public static int Run(string[] args) => Follow(new World(
        RunHde: () => Start(args),
        SigningOut: () => GetSystemMetrics(0x2000 /* SM_SHUTTINGDOWN */) != 0,
        HdeElsewhere: InstanceSignals.Running,
        GiveBack: GiveBack,
        Now: () => DateTime.UtcNow,
        Wait: Thread.Sleep));

    internal static int Follow(World world)
    {
        var falls = new List<DateTime>();
        while (true)
        {
            var code = world.RunHde();
            if (code == EndedBySignOut || world.SigningOut()) return 0;
            if (code == RestartCode) continue;
            if (code == 0)
            {
                if (!world.HdeElsewhere()) world.GiveBack(false);
                return 0;
            }
            var now = world.Now();
            falls.RemoveAll(f => now - f > FallsWithin);
            falls.Add(now);
            if (falls.Count >= MostFalls)
            {
                world.GiveBack(true);
                return 1;
            }
            world.Wait(TimeSpan.FromSeconds(1));
        }
    }

    private static int Start(string[] args)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            start.ArgumentList.Add(Argument);
            using var hde = Process.Start(start)!;
            hde.WaitForExit();
            if (hde.ExitCode is not (0 or RestartCode)) Log.Error($"HDE ended by itself as the shell (0x{hde.ExitCode:X8})");
            return hde.ExitCode;
        }
        catch (Exception ex)
        {
            Log.Error("HDE couldn't be started as the shell", ex);
            return -1;
        }
    }

    /// <summary>Explorer as the shell again now; <paramref name="forGood"/>: also at the next sign-ins.</summary>
    public static void GiveBack(bool forGood)
    {
        // Explorer only becomes the shell if it's the one set: else it opens a folder window.
        var kept = ShellMode.Configured();
        try
        {
            ShellMode.Set(false);
            if (!ExplorerIsShell())
            {
                using var explorer = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false });
                for (var i = 0; i < 50 && !ExplorerIsShell(); i++) Thread.Sleep(200);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Giving the shell back to Explorer failed", ex);
        }
        finally
        {
            // Not after uninstalling took HDE off as the shell (meanwhile, while Explorer started).
            if (!forGood && kept is not null && !ShellMode.Uninstalling) ShellMode.Restore(kept);
        }
        if (forGood) MessageBoxW(IntPtr.Zero, Loc.Get("HumaShellGaveBack"), "HDE", 0x40 | 0x10000 /* information, in front */);
    }

    /// <summary>Whether Explorer's taskbar is there: the sign that it's the shell.</summary>
    private static bool ExplorerIsShell()
    {
        for (var tray = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); tray != IntPtr.Zero; tray = FindWindowExW(IntPtr.Zero, tray, "Shell_TrayWnd", null))
        {
            _ = GetWindowThreadProcessId(tray, out var pid);
            try
            {
                using var owner = Process.GetProcessById((int)pid);
                if (owner.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (ArgumentException) { /* gone meanwhile */ }
        }
        return false;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
