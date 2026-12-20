using System.IO;
using System.Windows.Threading;

namespace Shell.Services;

/// <summary>
/// Windows' notifications shown by HDE when there's no Explorer to show them (HDE as the shell,
/// v0.34). Windows still receives and keeps them (in its database, <see cref="ToastStore"/>); only
/// showing them is Explorer's. HDE watches the database, shows new ones as pop-ups
/// (<see cref="ToastPopup"/>) and keeps them all in its notification center
/// (<see cref="NotificationCenter"/>). Clicking one tells its program (<see cref="ToastActivation"/>);
/// closing or clearing one removes it from Windows' list too (<see cref="NotificationListener"/>).
/// </summary>
public static class WindowsNotifications
{
    private static Dispatcher? _ui;
    private static FileSystemWatcher? _watcher;
    private static DispatcherTimer? _settle, _safety;
    private static List<WindowsToast> _current = [];
    private static HashSet<long> _seen = [];
    private static bool _reading, _again;
    private static DateTime _startedUtc;

    /// <summary>The notifications Windows keeps, newest first.</summary>
    public static IReadOnlyList<WindowsToast> Current => _current;

    /// <summary>Running: Windows' notifications are HDE's to show.</summary>
    public static bool Running => _ui is not null;

    /// <summary>No pop-ups (they still go to the notification center). Until HDE closes.</summary>
    public static bool DoNotDisturb
    {
        get => _doNotDisturb;
        set
        {
            _doNotDisturb = value;
            Changed?.Invoke();
        }
    }

    private static bool _doNotDisturb;

    /// <summary>A new notification came (on the UI thread): <see cref="ToastPopup"/> shows it unless <see cref="DoNotDisturb"/>.</summary>
    public static event Action<WindowsToast>? Arrived;

    /// <summary>The list or Do not disturb changed (on the UI thread).</summary>
    public static event Action? Changed;

    public static void Start(Dispatcher ui)
    {
        if (_ui is not null) return;
        _ui = ui;
        _startedUtc = DateTime.UtcNow;
        Arrived += ToastPopup.Show;
        _settle = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(300) };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Refresh();
        };
        // The database changes as Windows writes it; a look now and then too, in case a change wasn't seen.
        _safety = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(5) };
        _safety.Tick += (_, _) => { if (Stamp() != _stamp) Refresh(); }; // read only if the database changed
        _safety.Start();
        try
        {
            var folder = Path.GetDirectoryName(ToastStore.DatabasePath)!;
            _watcher = new FileSystemWatcher(folder, "wpndatabase.db*") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
            _watcher.Changed += (_, _) => ui.BeginInvoke(() => { _settle?.Stop(); _settle?.Start(); });
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Log.Error("Watching Windows' notifications failed; they're looked at every few seconds instead", ex);
        }
        Refresh(first: true);
    }

    public static void Stop()
    {
        if (_ui is null) return;
        Arrived -= ToastPopup.Show;
        _watcher?.Dispose();
        _watcher = null;
        _settle?.Stop();
        _safety?.Stop();
        ToastPopup.CloseAll();
        NotificationCenter.CloseNow();
        _ui = null;
    }

    /// <summary>Reads the database again (off the UI thread); new notifications arrive, gone ones leave.</summary>
    private static void Refresh(bool first = false)
    {
        if (_ui is not { } ui) return;
        if (_reading)
        {
            _again = true;
            return;
        }
        _reading = true;
        _stamp = Stamp();
        Task.Run(() => ToastStore.Read()).ContinueWith(task =>
        {
            ui.BeginInvoke(() =>
            {
                _reading = false;
                if (task.IsCompletedSuccessfully) Apply(task.Result, first);
                if (_again)
                {
                    _again = false;
                    Refresh();
                }
            });
        });
    }

    private static (DateTime, long, DateTime, long) _stamp;

    /// <summary>When the database and its write-ahead log were last written, and their sizes: a change in either means a new read.</summary>
    private static (DateTime, long, DateTime, long) Stamp()
    {
        try
        {
            var db = new FileInfo(ToastStore.DatabasePath);
            var log = new FileInfo(ToastStore.DatabasePath + "-wal");
            return (db.Exists ? db.LastWriteTimeUtc : default, db.Exists ? db.Length : -1, log.Exists ? log.LastWriteTimeUtc : default, log.Exists ? log.Length : -1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return default; // can't tell: read
        }
    }

    private static void Apply(List<WindowsToast> read, bool first)
    {
        var fresh = New(_seen, read, first, _startedUtc);
        var changed = read.Count != _current.Count || read.Any(t => !_seen.Contains(t.Id));
        _seen = read.Select(t => t.Id).ToHashSet();
        _current = read.OrderByDescending(t => t.Arrived).ToList();
        if (changed) Changed?.Invoke();
        foreach (var toast in fresh) Arrived?.Invoke(toast);
    }

    /// <summary>
    /// The ones to pop up: not seen before, not from the first look (those were there before HDE),
    /// and not older than HDE's start (an old one written again isn't new).
    /// </summary>
    public static List<WindowsToast> New(IReadOnlySet<long> seen, IReadOnlyList<WindowsToast> read, bool first, DateTime startedUtc) =>
        first ? [] : read.Where(t => !seen.Contains(t.Id) && t.Arrived >= startedUtc.AddMinutes(-1)).OrderBy(t => t.Arrived).ToList();

    /// <summary>Gone from HDE and from Windows' list (closed, or dealt with).</summary>
    public static void Dismiss(WindowsToast toast)
    {
        _current = _current.Where(t => t.Id != toast.Id).ToList();
        Changed?.Invoke();
        ToastPopup.Close(toast.Id);
        Task.Run(() => NotificationListener.Remove(toast.Id));
    }

    /// <summary>Every notification cleared, here and in Windows' list.</summary>
    public static void ClearAll()
    {
        var all = _current;
        _current = [];
        Changed?.Invoke();
        ToastPopup.CloseAll();
        Task.Run(() =>
        {
            foreach (var toast in all) NotificationListener.Remove(toast.Id);
        });
    }

    /// <summary>The notification (or a button on it) clicked: its program told, and the notification gone, as Windows does.</summary>
    public static void Activate(WindowsToast toast, ToastAction? action, IReadOnlyDictionary<string, string> inputs)
    {
        var arguments = action?.Arguments ?? toast.Launch;
        var type = action?.ActivationType ?? toast.ActivationType;
        ToastActivation.Activate(toast, arguments, type, inputs); // decided on its own thread (finding the activator reads shortcuts)
        Dismiss(toast);
    }
}
