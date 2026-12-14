using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Jardines.Services;

/// <summary>
/// A zip to attach to a bug report: Jardines' log, its settings, what it sees of the desktop
/// (<c>--diag</c>) and the system it runs on. Made on the user's desktop; nothing is sent anywhere.
/// </summary>
internal static class DebugPackage
{
    /// <summary>Makes the zip and returns its path, or null if it couldn't be made (logged).</summary>
    public static string? Create(GardenManager manager)
    {
        manager.SaveNow(); // the settings as they are right now
        var folder = manager.Store.Folder;
        RunDiag(folder);

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var path = Path.Combine(desktop, $"Jardines debug {DateTime.Now:yyyy-MM-dd HH-mm-ss}.zip");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var file in new[]
                {
                    Path.Combine(HumaPaths.DataFolder, "huma.log"), Path.Combine(HumaPaths.DataFolder, "huma.old.log"),
                    Path.Combine(folder, "config.json"), Path.Combine(folder, "diag.txt"),
                })
                {
                    var name = Path.GetFileName(file);
                    if (!File.Exists(file)) continue;
                    // Shared read: the log can be written to while it's copied.
                    using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var entry = zip.CreateEntry(name).Open();
                    source.CopyTo(entry);
                }
                using var writer = new StreamWriter(zip.CreateEntry("system.txt").Open(), Encoding.UTF8);
                writer.Write(SystemInfo(manager));
            }
            return path;
        }
        catch (Exception ex)
        {
            Log.Error("Creating the debug package failed", ex);
            try { File.Delete(path); } catch (IOException) { }
            return null;
        }
    }

    /// <summary>Version, Windows, screens and the settings that shape what Jardines does.</summary>
    internal static string SystemInfo(GardenManager manager)
    {
        var sb = new StringBuilder();
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString();
        sb.AppendLine($"Jardines {version}");
        sb.AppendLine($"Windows {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture}), process {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($".NET {Environment.Version}");
        sb.AppendLine($"Language {Loc.Culture.Name}, setting {manager.Config.Language}");
        sb.AppendLine($"Made {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine();
        sb.AppendLine($"Display setup {manager.Display.Key}");
        foreach (var m in manager.Display.Monitors)
            sb.AppendLine($"  {m.Device}{(m.IsPrimary ? " (primary)" : "")}: {m.Bounds.Width}x{m.Bounds.Height} at {m.Bounds.Left},{m.Bounds.Top}, work {m.Work.Width}x{m.Work.Height}, {Math.Round(m.Scale * 100)}%");
        sb.AppendLine();
        sb.AppendLine($"Gardens {manager.Config.Gardens.Count}, pages {manager.Config.Pages.Count}, rules {manager.Config.Rules.Count}");
        sb.AppendLine($"Hidden {manager.GardensHidden}, peeking {manager.IsPeeking}, auto arrange blocking {manager.ArrangeBlocked}");
        sb.AppendLine($"Desktop icon size {manager.DesktopIconSize}, Windows' icon spacing setting {manager.IconSpacingNow?.ToString() ?? "unknown"}");
        using var self = Process.GetCurrentProcess();
        sb.AppendLine($"Memory: working set {self.WorkingSet64 / (1024 * 1024)} MB, private {self.PrivateMemorySize64 / (1024 * 1024)} MB");
        return sb.ToString();
    }

    /// <summary><c>Huma.exe --diag</c> in a process of its own (it switches languages to test them, which this one mustn't).</summary>
    private static void RunDiag(string folder)
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            File.Delete(Path.Combine(folder, "diag.txt"));
            using var diag = Process.Start(new ProcessStartInfo(exe, "--diag") { UseShellExecute = false, CreateNoWindow = true });
            if (diag is not null && !diag.WaitForExit(15000)) diag.Kill();
        }
        catch (Exception ex)
        {
            Log.Error("Running --diag for the debug package failed", ex);
        }
    }
}
