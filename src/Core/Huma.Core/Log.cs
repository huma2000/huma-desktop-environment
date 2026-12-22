using System.IO;

namespace Huma.Core;

/// <summary>
/// The error log (%APPDATA%\HUMA\huma.log). Written from several threads (UI, mouse hook,
/// backdrops), so writes are serialized; kept small by rolling over to huma.old.log at 1 MB.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;

    /// <summary>Where the log goes. The unit tests point it elsewhere so they never write into the user's log.</summary>
    internal static string LogPath { get; set; } = Path.Combine(HumaPaths.DataFolder, "huma.log");

    private static readonly object Gate = new();
    private static bool _stopped;

    /// <summary>No more logging (uninstalling: HUMA's folder is about to go, and must stay gone).</summary>
    public static void Stop()
    {
        lock (Gate) _stopped = true;
    }

    /// <summary>With HUMA_TIMINGS=1 (tools/MemorySandbox sets it): how long things take, in the log. Off otherwise.</summary>
    public static readonly bool Timings = Environment.GetEnvironmentVariable("HUMA_TIMINGS") == "1";

    /// <summary>How long <paramref name="what"/> took, when <see cref="Timings"/> are on.</summary>
    public static void Time(string what, TimeSpan took)
    {
        if (Timings) Error($"time: {what}: {took.TotalMilliseconds:N0} ms");
    }

    /// <summary>How long since the process started, until <paramref name="what"/>, when <see cref="Timings"/> are on.</summary>
    public static void Since(string what)
    {
        if (Timings) Time(what, DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime);
    }

    public static void Error(string message, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                if (_stopped) return;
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
