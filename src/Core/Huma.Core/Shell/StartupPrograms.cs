using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Huma.Core.Native;

/// <summary>
/// The programs Windows starts at sign-in, which Explorer starts (not Windows itself): the
/// <c>Run</c> and <c>RunOnce</c> keys of the user and of the machine, and the user's and everyone's
/// Startup folders, less those turned off in Task Manager's Startup apps (the
/// <c>StartupApproved</c> keys). When HDE is the shell (v0.32) it starts them in Explorer's place,
/// once per sign-in. Nothing here runs while Explorer is the shell.
/// </summary>
public static class StartupPrograms
{
    /// <summary>One program to start: where it was found (for the log), the program and its arguments.</summary>
    public sealed record Entry(string Source, string Name, string File, string Arguments, bool RunOnce = false);

    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    /// <summary>HDE's own entry in the Run key: it's running already.</summary>
    private const string OwnValue = "HUMA";

    /// <summary>Everything to start, in Explorer's order: the machine's, then the user's Run keys, RunOnce, then the Startup folders.</summary>
    public static List<Entry> List()
    {
        var entries = new List<Entry>();
        FromKey(entries, Registry.LocalMachine, Run, "Run", RegistryView.Registry64);
        FromKey(entries, Registry.LocalMachine, Run, "Run32", RegistryView.Registry32);
        FromKey(entries, Registry.CurrentUser, Run, "Run", RegistryView.Default);
        FromKey(entries, Registry.CurrentUser, RunOnceKey, null, RegistryView.Default, runOnce: true);
        FromFolder(entries, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Registry.LocalMachine);
        FromFolder(entries, Environment.GetFolderPath(Environment.SpecialFolder.Startup), Registry.CurrentUser);
        return entries;
    }

    private static void FromKey(List<Entry> entries, RegistryKey hive, string path, string? approvedName, RegistryView view, bool runOnce = false)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive == Registry.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view);
            using var key = root.OpenSubKey(path);
            if (key is null) return;
            using var approved = approvedName is null ? null : hive.OpenSubKey(Approved + approvedName);
            foreach (var name in key.GetValueNames())
            {
                if (name.Length == 0 || name.Equals(OwnValue, StringComparison.OrdinalIgnoreCase)) continue;
                if (approved?.GetValue(name) is byte[] state && !Enabled(state)) continue;
                if (key.GetValue(name) is not string command || Split(Environment.ExpandEnvironmentVariables(command)) is not { } parts) continue;
                entries.Add(new Entry($"{(hive == Registry.LocalMachine ? "HKLM" : "HKCU")}\\{path}", name, parts.File, parts.Arguments, runOnce));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error($"Reading the startup programs in {path} failed", ex);
        }
    }

    private static void FromFolder(List<Entry> entries, string folder, RegistryKey hive)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        using var approved = hive.OpenSubKey(Approved + "StartupFolder");
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            if (approved?.GetValue(name) is byte[] state && !Enabled(state)) continue;
            entries.Add(new Entry(folder, name, file, ""));
        }
    }

    /// <summary>Task Manager's switch: the first byte is even when the program may start (2, 6), odd when it was turned off (3, 7).</summary>
    public static bool Enabled(byte[] state) => state.Length == 0 || (state[0] & 1) == 0;

    /// <summary>
    /// A command line as the Run keys hold it, split into the program and its arguments: the
    /// program is quoted, or runs up to the first ".exe" (paths with spaces are often left unquoted),
    /// or up to the first space. Null if empty.
    /// </summary>
    public static (string File, string Arguments)? Split(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return null;
        if (command[0] == '"')
        {
            var close = command.IndexOf('"', 1);
            return close < 0 ? (command[1..], "") : (command[1..close], command[(close + 1)..].Trim());
        }
        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0 && (exe + 4 == command.Length || command[exe + 4] == ' ')) return (command[..(exe + 4)], command[(exe + 4)..].Trim());
        var space = command.IndexOf(' ');
        return space < 0 ? (command, "") : (command[..space], command[(space + 1)..].Trim());
    }

    /// <summary>The volatile key (gone at sign-out) that says this sign-in's programs were started.</summary>
    private const string SessionKey = @"Software\HUMA\ShellSession";

    /// <summary>
    /// Starts every program once per sign-in (not again when HDE restarts), a little apart so they
    /// don't all start at the same moment; RunOnce's entries are removed as Explorer does. On a
    /// thread of its own. False if this sign-in's were started already.
    /// </summary>
    public static bool StartOncePerSession()
    {
        try
        {
            using (var existing = Registry.CurrentUser.OpenSubKey(SessionKey))
                if (existing is not null) return false;
            Registry.CurrentUser.CreateSubKey(SessionKey, true, RegistryOptions.Volatile)?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Marking this sign-in's startup programs failed; they're not started", ex);
            return false;
        }
        var entries = List();
        new Thread(() =>
        {
            foreach (var entry in entries)
            {
                try
                {
                    if (entry.RunOnce)
                    {
                        using var key = Registry.CurrentUser.OpenSubKey(RunOnceKey, writable: true);
                        key?.DeleteValue(entry.Name, throwOnMissingValue: false);
                    }
                    using var _ = Process.Start(new ProcessStartInfo(entry.File, entry.Arguments) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    Log.Error($"Starting the startup program {entry.Name} failed", ex);
                }
                Thread.Sleep(250);
            }
        }) { IsBackground = true, Name = "HUMA startup programs" }.Start();
        return true;
    }
}
