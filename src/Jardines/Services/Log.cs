using System.IO;

namespace Jardines.Services;

/// <summary>
/// The error log (%APPDATA%\Jardines\jardines.log). Written from several threads (UI, mouse hook,
/// backdrops), so writes are serialized; kept small by rolling over to jardines.old.log at 1 MB.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 1024 * 1024;

    /// <summary>Where the log goes. The unit tests point it elsewhere so they never write into the user's log.</summary>
    internal static string LogPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines", "jardines.log");

    private static readonly object Gate = new();

    public static void Error(string message, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(LogPath, Path.ChangeExtension(LogPath, ".old.log"), overwrite: true);
                File.AppendAllText(LogPath, $"[{DateTime.Now:u}] {message}{(ex is null ? "" : Environment.NewLine + ex)}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
