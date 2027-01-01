using System.IO;
using System.Windows.Threading;

namespace Gardens.Services;

/// <summary>
/// Watches the Desktop folders (the user's and the one every user shares, whose items show on the
/// desktop too) to drive auto-sort rules and keep gardens in sync.
/// </summary>
public sealed class DesktopWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();

    public DesktopWatcher(GardenManager manager, Dispatcher dispatcher)
    {
        foreach (var folder in new[] { DesktopPaths.UserDesktop, DesktopPaths.PublicDesktop }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (Directory.Exists(folder)) _watchers.Add(Watch(folder, manager, dispatcher));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Error($"The desktop folder {folder} can't be watched", ex);
            }
        }
    }

    private static FileSystemWatcher Watch(string folder, GardenManager manager, Dispatcher dispatcher)
    {
        var watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = false,
        };

        watcher.Created += (_, e) =>
        {
            var path = e.FullPath;
            // Let downloads/copies finish writing before we act on the file.
            Task.Delay(800).ContinueWith(_ => dispatcher.InvokeAsync(() => manager.OnDesktopItemCreated(path)));
        };
        watcher.Renamed += (_, e) => dispatcher.InvokeAsync(() => manager.OnDesktopItemRenamed(e.OldFullPath, e.FullPath));
        watcher.Deleted += (_, e) => dispatcher.InvokeAsync(() => manager.OnDesktopItemDeleted(e.FullPath));
        watcher.Error += (_, e) =>
        {
            // Usually a buffer overflow (many changes at once): some events were lost, so re-check.
            Log.Error("Desktop watcher error", e.GetException());
            dispatcher.InvokeAsync(manager.OnDesktopWatcherError);
        };

        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
    }
}
