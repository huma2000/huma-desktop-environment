using System.IO;
using Microsoft.Win32;

namespace Huma.Core;

/// <summary>
/// Where HUMA keeps things: %APPDATA%\HUMA (huma.json, huma.log), each module in a folder of its
/// own inside it (%APPDATA%\HUMA\Jardines), and HKCU\Software\HUMA in the registry.
/// </summary>
public static class HumaPaths
{
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>HUMA's own folder. The unit tests point it elsewhere.</summary>
    public static string DataFolder { get; internal set; } = Path.Combine(AppData, "HUMA");

    /// <summary>A module's folder ("Jardines"): its settings, backups and the like.</summary>
    public static string ModuleFolder(string name) => Path.Combine(DataFolder, name);

    /// <summary>Where Jardines 0.19 and older kept everything.</summary>
    internal static string LegacyFolder { get; set; } = Path.Combine(AppData, "Jardines");

    /// <summary>HKCU: where the program is (ExePath), for helpers that start it, such as the Command Palette extension.</summary>
    public const string RegistryKey = @"Software\HUMA";

    /// <summary>The key Jardines 0.19 and older wrote.</summary>
    public const string LegacyRegistryKey = @"Software\Jardines";

    /// <summary>
    /// First start after the upgrade from Jardines: copies %APPDATA%\Jardines into
    /// %APPDATA%\HUMA\Jardines (huma.json goes to HUMA itself). The old folder stays, untouched, as
    /// a backup. Nothing happens once %APPDATA%\HUMA\Jardines exists (HUMA's own folder may exist
    /// before: an error logged early on makes it).
    /// </summary>
    public static void MoveFromJardines()
    {
        var module = ModuleFolder("Jardines");
        if (Directory.Exists(module) || !Directory.Exists(LegacyFolder)) return;
        // Built next to it and renamed in one step, so a second start at the same moment, or a
        // copy cut short, never leaves half a folder behind as the module's.
        var staging = module + ".moving-" + Environment.ProcessId;
        try
        {
            CopyFolder(LegacyFolder, staging);
            foreach (var log in new[] { "jardines.log", "jardines.old.log" })
                File.Delete(Path.Combine(staging, log));
            var hostSettings = Path.Combine(staging, "huma.json");
            if (File.Exists(hostSettings))
            {
                var target = Path.Combine(DataFolder, "huma.json");
                if (File.Exists(target)) File.Delete(hostSettings);
                else File.Move(hostSettings, target);
            }
            Directory.Move(staging, module);
        }
        catch (Exception ex)
        {
            Log.Error(@"Copying the settings from %APPDATA%\Jardines failed", ex);
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception) { /* left for next time; harmless */ }
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.GetDirectories(from))
            CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    /// <summary>Writes where this program is (HKCU\Software\HUMA, ExePath).</summary>
    public static void RememberExePath()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RegistryKey);
            var exe = Environment.ProcessPath;
            if (exe is not null && !Equals(key.GetValue("ExePath"), exe)) key.SetValue("ExePath", exe);
        }
        catch (Exception ex)
        {
            Log.Error("Writing the program's path to the registry failed", ex);
        }
    }

    /// <summary>
    /// The last step of uninstalling: nothing of HUMA is left for this user. Its folder (settings,
    /// backups, snapshots, the log) and Jardines 0.19's, and its registry keys and Jardines 0.19's,
    /// all go. Logging stops first, so nothing writes the folder back.
    /// </summary>
    public static void RemoveEverything()
    {
        Log.Stop();
        DeleteFolder(DataFolder);
        DeleteFolder(LegacyFolder);
        foreach (var key in new[] { RegistryKey, LegacyRegistryKey })
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false); }
            catch (Exception) { /* nothing to log to any more */ }
        }
    }

    /// <summary>A folder and everything in it, read-only files too; a file still open is tried again for a few seconds.</summary>
    public static void DeleteFolder(string path)
    {
        for (var attempt = 0; attempt < 10 && Directory.Exists(path); attempt++)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(300);
            }
        }
    }
}
