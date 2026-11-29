using System.IO;

namespace Jardines.Services;

internal static class Log
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jardines", "jardines.log");

    public static void Error(string message, Exception? ex = null)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:u}] {message}{(ex is null ? "" : Environment.NewLine + ex)}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
