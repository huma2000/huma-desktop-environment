using MagicDocks.Models;

namespace MagicDocks.Services;

/// <summary>An app's open windows, as one button on a dock (or a window group's, whatever their apps).</summary>
/// <param name="Group">What its windows have in common: their app ID, or else their program (or their window group).</param>
/// <param name="Windows">Its windows, oldest first (a window group's: the one in front, then the others in their tabs' order).</param>
/// <param name="WindowGroup">The window group they make; null for an app's windows.</param>
internal sealed record RunningGroup(string Group, IReadOnlyList<TrackedWindow> Windows, WindowGroupView? WindowGroup = null)
{
    public TrackedWindow First => Windows[0];
}

/// <summary>
/// What a pinned item starts, to know its windows: an app ID (a store app, or a shortcut that sets
/// one) or a program file. With an app ID, only windows that give that ID are the item's.
/// </summary>
internal sealed record AppKey(string? AppId, string? Program)
{
    public bool Matches(TrackedWindow window) => AppId is not null
        ? string.Equals(window.AppId, AppId, StringComparison.OrdinalIgnoreCase)
        : Program is not null && string.Equals(window.ProgramPath, Program, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Open windows grouped by app, as the taskbar does. A group keeps its place while any of its windows
/// is open (new apps go at the end), and windows keep the order they opened in. Also remembers which
/// window of an app was in front last, so clicking the app brings that one back.
/// </summary>
internal sealed class RunningApps
{
    private readonly List<string> _order = new();
    private readonly Dictionary<IntPtr, long> _opened = new(), _active = new();
    private long _clock;

    /// <summary>A window came to the front.</summary>
    public void Activated(IntPtr window) => _active[window] = ++_clock;

    /// <summary>
    /// The groups of <paramref name="all"/> windows open (their places kept up to date), with only
    /// the windows <paramref name="shows"/> lets through; groups left empty aren't listed.
    /// </summary>
    public IReadOnlyList<RunningGroup> Groups(IEnumerable<TrackedWindow> all, Func<TrackedWindow, bool> shows)
    {
        var windows = all.ToList();
        var open = windows.Select(w => w.Handle).ToHashSet();
        foreach (var gone in _opened.Keys.Where(h => !open.Contains(h)).ToList())
        {
            _opened.Remove(gone);
            _active.Remove(gone);
        }
        // Windows never listed (dialogs, menus, the Start menu) are forgotten too, all but the one in
        // front last, which may just not be listed yet.
        var last = _active.Count > 0 ? _active.Values.Max() : 0;
        foreach (var h in _active.Where(a => !open.Contains(a.Key) && a.Value != last).Select(a => a.Key).ToList()) _active.Remove(h);
        foreach (var w in windows) if (!_opened.ContainsKey(w.Handle)) _opened[w.Handle] = ++_clock;

        // A window group's windows are one button, whatever their apps.
        var inGroup = new Dictionary<IntPtr, WindowGroupView>();
        foreach (var w in windows)
            if (WindowGroupInfo.Of(w.Handle) is { } view) inGroup[w.Handle] = view;
        var keys = new Dictionary<IntPtr, string>(); // each window's group, worked out once (a window listed twice just keeps its key)
        foreach (var w in windows) keys[w.Handle] = inGroup.TryGetValue(w.Handle, out var view) ? WindowGroupInfo.KeyPrefix + view.Key : w.Group;
        string KeyOf(TrackedWindow w) => keys[w.Handle];

        var groups = keys.Values.ToHashSet(StringComparer.Ordinal);
        _order.RemoveAll(g => !groups.Contains(g));
        foreach (var w in windows.OrderBy(w => _opened[w.Handle]))
            if (!_order.Contains(KeyOf(w))) _order.Add(KeyOf(w));

        return _order
            .Select(g =>
            {
                var members = windows.Where(w => KeyOf(w) == g && shows(w));
                if (!g.StartsWith(WindowGroupInfo.KeyPrefix, StringComparison.Ordinal))
                    return new RunningGroup(g, members.OrderBy(w => _opened[w.Handle]).ToList());
                var view = inGroup.Values.First(v => WindowGroupInfo.KeyPrefix + v.Key == g);
                var ordered = members.OrderBy(w => w.Handle == view.Front ? -1 : Index(view.Members, w.Handle)).ToList();
                return new RunningGroup(g, ordered, view);
            })
            .Where(g => g.Windows.Count > 0)
            .ToList();
    }

    private static int Index(IReadOnlyList<IntPtr> list, IntPtr item)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == item) return i;
        return int.MaxValue;
    }

    /// <summary>
    /// The window clicking a group brings forward: if one of them is in front, the next one (round
    /// and round); otherwise the one that was in front last.
    /// </summary>
    public TrackedWindow Next(RunningGroup group, IntPtr foreground)
    {
        var at = group.Windows.ToList().FindIndex(w => w.Handle == foreground);
        if (at >= 0) return group.Windows[(at + 1) % group.Windows.Count];
        return group.Windows.OrderByDescending(w => _active.GetValueOrDefault(w.Handle)).ThenByDescending(w => _opened.GetValueOrDefault(w.Handle)).First();
    }

    /// <summary>Each window on a button of its own, in the same order (apps' windows not combined).</summary>
    public static IReadOnlyList<RunningGroup> Separate(IReadOnlyList<RunningGroup> groups) =>
        groups.SelectMany(g => g.Windows.Count == 1 || g.WindowGroup is not null ? new[] { g }
            : g.Windows.Select(w => new RunningGroup($"{g.Group}#{w.Handle}", new[] { w }))).ToList();

    /// <summary>
    /// Pinned items and open windows together: each pinned item's windows (null: none open, or it
    /// isn't an app), and the groups left with the windows no item took. An earlier item takes a
    /// window before a later one.
    /// </summary>
    public static (IReadOnlyList<RunningGroup?> Pinned, IReadOnlyList<RunningGroup> Others) Split(IReadOnlyList<RunningGroup> groups, IReadOnlyList<AppKey?> pinned)
    {
        var taken = new HashSet<IntPtr>();
        var mine = new List<RunningGroup?>();
        foreach (var key in pinned)
        {
            var windows = key is null ? new List<TrackedWindow>()
                : groups.Where(g => g.WindowGroup is null).SelectMany(g => g.Windows).Where(w => !taken.Contains(w.Handle) && key.Matches(w)).ToList();
            foreach (var w in windows) taken.Add(w.Handle);
            mine.Add(windows.Count == 0 ? null : new RunningGroup(windows[0].Group, windows));
        }
        var rest = groups
            .Select(g => g with { Windows = g.Windows.Where(w => !taken.Contains(w.Handle)).ToList() })
            .Where(g => g.Windows.Count > 0)
            .ToList();
        return (mine, rest);
    }

    /// <summary>Whether a window belongs on a dock that shows <paramref name="which"/> windows.</summary>
    public static bool Shows(DockWindows which, TrackedWindow window, string dockScreen, string? windowScreen, Guid? currentDesktop)
    {
        var screenOk = windowScreen is null || string.Equals(windowScreen, dockScreen, StringComparison.OrdinalIgnoreCase);
        var desktopOk = window.Desktop is null || currentDesktop is null || window.Desktop == currentDesktop;
        return which switch
        {
            DockWindows.All => true,
            DockWindows.ThisDesktop => desktopOk,
            DockWindows.ThisScreen => screenOk,
            DockWindows.ThisScreenAndDesktop => screenOk && desktopOk,
            _ => false,
        };
    }
}
