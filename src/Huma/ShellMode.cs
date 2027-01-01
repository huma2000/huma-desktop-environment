using Microsoft.Win32;

namespace Huma;

/// <summary>
/// HDE as this account's shell, in Explorer's place (experimental, v0.32): Windows starts
/// <c>Huma.exe --shell</c> at sign-in instead of <c>explorer.exe</c> (the per-user
/// <c>Winlogon\Shell</c> value). Explorer then still opens folders, as a file manager only. Started
/// that way, HDE loads the Shell module, which does Explorer's duties (Shell.Services.ShellDuties).
/// </summary>
internal static class ShellMode
{
    public const string Argument = "--shell";
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";

    /// <summary>This HDE was started as the shell.</summary>
    public static bool Active { get; private set; }

    /// <summary>Notes how HDE was started (its command line).</summary>
    public static void Started(string[] args)
    {
        Active = args.Contains(Argument);
        Guarded = args.Contains(ShellGuard.Argument);
    }

    /// <summary>The guard started it, and starts it again when it ends with <see cref="ShellGuard.RestartCode"/>.</summary>
    public static bool Guarded { get; private set; }

    /// <summary>What Windows starts as the shell for this account; null: the machine's (Explorer).</summary>
    public static string? Configured()
    {
        using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey);
        return key?.GetValue("Shell") as string;
    }

    /// <summary>HDE is this account's shell (from the next sign-in).</summary>
    public static bool IsSet => Configured() is { } shell && Environment.ProcessPath is { } exe && shell.Contains(exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value Windows runs: HDE, quoted, as the shell.</summary>
    public static string Command(string exe) => $"\"{exe}\" {Argument}";

    /// <summary>Puts back the value that was there (Explorer had to find none while it started).</summary>
    public static void Restore(string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true);
        key.SetValue("Shell", value);
    }

    /// <summary>
    /// Marks HDE as being uninstalled, until the next sign-in (a volatile key): the shell guard,
    /// giving the shell to Explorer for this session as HDE ends, mustn't put HDE back as the shell
    /// once uninstalling has taken it off.
    /// </summary>
    public static void MarkUninstalling()
    {
        using var _ = Registry.CurrentUser.CreateSubKey(UninstallingKey, writable: true, RegistryOptions.Volatile);
    }

    public static bool Uninstalling
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallingKey);
            return key is not null;
        }
    }

    private const string UninstallingKey = @"Software\HUMA-uninstalling";

    /// <summary>Makes HDE this account's shell, or gives the place back to Explorer (only if it's HDE's: another program's is left alone).</summary>
    public static void Set(bool on)
    {
        if (on) Registry.CurrentUser.DeleteSubKey(UninstallingKey, throwOnMissingSubKey: false); // installed again since
        using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true);
        if (on && Environment.ProcessPath is { } exe) key.SetValue("Shell", Command(exe));
        else if (!on && Configured() is { } shell && shell.Contains("Huma.exe", StringComparison.OrdinalIgnoreCase)) key.DeleteValue("Shell", throwOnMissingValue: false);
    }
}
