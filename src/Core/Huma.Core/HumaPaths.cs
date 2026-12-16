using System.IO;
using Microsoft.Win32;

namespace Huma.Core;

/// <summary>
/// Where HUMA keeps things: %APPDATA%\HUMA (huma.json, huma.log), each module in a folder of its
/// own inside it (%APPDATA%\HUMA\Gardens), and HKCU\Software\HUMA in the registry.
/// </summary>
public static class HumaPaths
{
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>HUMA's own folder. The unit tests point it elsewhere.</summary>
    public static string DataFolder { get; internal set; } = Path.Combine(AppData, "HUMA");

    /// <summary>HUMA had kept nothing for this user when it started: a new install, not an update.</summary>
    public static bool FirstStart { get; private set; }

    /// <summary>
    /// Finds out whether this is the first start: before any module runs (they make their folders).
    /// A log on its own doesn't count: it may be minutes old.
    /// </summary>
    public static void LookForFirstStart()
    {
        try
        {
            FirstStart = !Directory.Exists(DataFolder)
                || !Directory.EnumerateFileSystemEntries(DataFolder).Any(e => !e.EndsWith(".log", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            FirstStart = false; // there's something there, only not readable now
        }
    }

    /// <summary>A module's folder ("Gardens"): its settings, backups and the like.</summary>
    public static string ModuleFolder(string name) => Path.Combine(DataFolder, name);

    /// <summary>HKCU: where the program is (ExePath), for helpers that start it, such as the Command Palette extension.</summary>
    public const string RegistryKey = @"Software\HUMA";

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
    /// backups, snapshots, the log) and its registry key go. Logging stops first, so nothing writes the folder back.
    /// </summary>
    public static void RemoveEverything()
    {
        Log.Stop();
        DeleteFolder(DataFolder);
        try { Registry.CurrentUser.DeleteSubKeyTree(RegistryKey, throwOnMissingSubKey: false); }
        catch (Exception) { /* nothing to log to any more */ }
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
