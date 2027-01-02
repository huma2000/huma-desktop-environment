using System.IO;
using System.Windows.Threading;

namespace Gardens.Services;

/// <summary>
/// Watches the Desktop folders (the user's and the one every user shares, whose items show on the
/// desktop too) to drive auto-sort rules and keep gardens in sync.
/// </summary>
public sealed class DesktopWatcher : IDisposable
{
    private readonly GardenManager _manager;
    private readonly Dispatcher _ui;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _retry;
    private readonly string[] _folders = new[] { DesktopPaths.UserDesktop, DesktopPaths.PublicDesktop }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private bool _disposed;

    public DesktopWatcher(GardenManager manager, Dispatcher dispatcher)
    {
        _manager = manager;
        _ui = dispatcher;
        _retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(10) };
        _retry.Tick += (_, _) =>
        {
            // A folder that wasn't there or stopped being watched is back: what came meanwhile too.
            if (WatchAll()) manager.OnDesktopWatcherError();
        };
        WatchAll();
    }

    /// <summary>Watches the folders that aren't; tries again in a while those that can't be. True: one is watched now that wasn't.</summary>
    private bool WatchAll()
    {
        var added = false;
        foreach (var folder in _folders.Where(f => !_watchers.ContainsKey(f)))
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                _watchers[folder] = Watch(folder);
                added = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (!_retry.IsEnabled) Log.Error($"The desktop folder {folder} can't be watched; it's tried again", ex);
            }
        }
        if (_watchers.Count < _folders.Length) _retry.Start();
        else _retry.Stop();
        return added;
    }

    private FileSystemWatcher Watch(string folder)
    {
        var watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = false,
            InternalBufferSize = 64 * 1024, // many files at once (an archive opened onto the desktop)
        };

        watcher.Created += (_, e) =>
        {
            var path = e.FullPath;
            // Let downloads/copies finish writing before we act on the file.
            Task.Delay(800).ContinueWith(_ => _ui.InvokeAsync(() => _manager.OnDesktopItemCreated(path)));
        };
        watcher.Renamed += (_, e) => _ui.InvokeAsync(() => _manager.OnDesktopItemRenamed(e.OldFullPath, e.FullPath));
        watcher.Deleted += (_, e) => _ui.InvokeAsync(() => _manager.OnDesktopItemDeleted(e.FullPath));
        watcher.Error += (_, e) =>
        {
            // A buffer overflow (many changes at once: some were lost), or the folder went, which ends
            // the watching: a new watcher takes its place, and everything is checked again.
            Log.Error("Desktop watcher error", e.GetException());
            _ui.InvokeAsync(() =>
            {
                if (_disposed || !_watchers.TryGetValue(folder, out var current) || current != watcher) return;
                _watchers.Remove(folder);
                watcher.Dispose();
                WatchAll();
                _manager.OnDesktopWatcherError();
            });
        };

        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    public void Dispose()
    {
        _disposed = true;
        _retry.Stop();
        foreach (var watcher in _watchers.Values) watcher.Dispose();
        _watchers.Clear();
    }
}
