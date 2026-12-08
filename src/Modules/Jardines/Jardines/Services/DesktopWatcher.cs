using System.IO;
using System.Windows.Threading;

namespace Jardines.Services;

/// <summary>Watches the user's Desktop folder to drive auto-sort rules and keep gardens in sync.</summary>
public sealed class DesktopWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;

    public DesktopWatcher(GardenManager manager, Dispatcher dispatcher)
    {
        _watcher = new FileSystemWatcher(DesktopPaths.UserDesktop)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = false,
        };

        _watcher.Created += (_, e) =>
        {
            var path = e.FullPath;
            // Let downloads/copies finish writing before we act on the file.
            Task.Delay(800).ContinueWith(_ => dispatcher.InvokeAsync(() => manager.OnDesktopItemCreated(path)));
        };
        _watcher.Renamed += (_, e) => dispatcher.InvokeAsync(() => manager.OnDesktopItemRenamed(e.OldFullPath, e.FullPath));
        _watcher.Deleted += (_, e) => dispatcher.InvokeAsync(() => manager.OnDesktopItemDeleted(e.FullPath));
        _watcher.Error += (_, e) =>
        {
            // Usually a buffer overflow (many changes at once): some events were lost, so re-check.
            Log.Error("Desktop watcher error", e.GetException());
            dispatcher.InvokeAsync(manager.OnDesktopWatcherError);
        };

        _watcher.EnableRaisingEvents = true;
    }

    public void Dispose() => _watcher.Dispose();
}
