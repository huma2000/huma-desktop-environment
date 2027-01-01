using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using MagicTabs.Models;
using MagicTabs.Views;

namespace MagicTabs.Services;

/// <summary>
/// The window groups: windows of different programs gathered into one, a tab for each. The tab in
/// front is the window shown; the others wait right behind it, at the same place and size, so
/// nothing is hidden from Windows (Alt+Tab and the taskbar still list every window, and if HDE
/// ends, every window is simply there). Windows are followed through Windows' accessibility
/// events: a few kinds for every window (which is in front, moving, minimizing), and the rest only
/// for the programs that have a window in a group.
/// </summary>
internal sealed class GroupManager : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    /// <summary>How long a saved group's programs have to show their windows once it's opened.</summary>
    private static readonly TimeSpan OpeningTime = TimeSpan.FromSeconds(45);

    private readonly TabsStore _store;
    private readonly Dispatcher _ui;
    private readonly List<WindowGroup> _groups = new();
    private readonly Dictionary<IntPtr, WindowGroup> _of = new();
    private readonly Win.WinEventProc _proc;
    private readonly List<IntPtr> _hooks = new();
    private readonly Dictionary<int, (IntPtr Gone, IntPtr Moved)> _processHooks = new();
    private IntPtr _showHook;
    private bool _started;

    // Dragging a window by its title bar onto another's.
    private IntPtr _dragged;
    private Win.Rect _dragStart;
    private (IntPtr Window, Win.Rect Band)? _target;
    private readonly DispatcherTimer _dragTimer;
    private DropHint? _hint;
    private WindowGroup? _frontMoving;

    // Rules and saved groups being opened.
    private readonly Dictionary<string, IntPtr> _waiting = new(StringComparer.CurrentCultureIgnoreCase);
    /// <summary>Programs of saved groups being opened: the group, until when, and how many of its windows are still to come.</summary>
    private readonly Dictionary<string, (string Group, DateTime Until, int Left)> _opening = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _shownTimer;
    private readonly Dictionary<IntPtr, long> _shown = new();
    private IntPtr _lastForeground;
    private bool _dragWasZoomed;
    private readonly Dictionary<IntPtr, bool> _dragGroupable = new();
    private readonly Dictionary<WindowGroup, int> _retries = new();

    public GroupManager(TabsStore store, Dispatcher ui)
    {
        _store = store;
        _ui = ui;
        Settings = store.Load();
        _proc = OnEvent;
        _dragTimer = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(40) };
        _dragTimer.Tick += (_, _) => FollowDrag();
        // Written a moment after the last change (switching tabs quickly writes once).
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(2) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveLive();
        };
        _shownTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(100) };
        _shownTimer.Tick += (_, _) => ConsiderShown();
    }

    public TabsSettings Settings { get; private set; }

    /// <summary>The groups changed (one made, joined, left, renamed, or its tab in front).</summary>
    public event Action? Changed;

    public IReadOnlyList<WindowGroup> Groups => _groups;

    public WindowGroup? GroupOf(IntPtr hwnd) => _of.GetValueOrDefault(hwnd);

    // ------------------------------------------------------------ start and stop

    public void Start()
    {
        if (_started) return;
        _started = true;
        foreach (var (from, to) in new[]
                 {
                     (EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND), (EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND),
                     (EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND),
                 })
        {
            var hook = Win.SetWinEventHook(from, to, IntPtr.Zero, _proc, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);
            if (hook == IntPtr.Zero) Log.Error($"Window groups can't follow windows (events {from:X}-{to:X})");
            else _hooks.Add(hook);
        }
        WindowGroupInfo.Lookup = hwnd => _of.TryGetValue(hwnd, out var g)
            ? new WindowGroupView(g.Id.ToString("N"), g.Name, g.Members.ToList(), g.Front)
            : null;
        HumaSearch.AddSource("magictabs", () => Settings.Saved.Select(s => new HumaFind(
            "magictabs:" + s.Name, Loc.Format("TabsFindOpen", s.Name),
            string.Join(", ", s.Members.Select(m => Path.GetFileNameWithoutExtension(m.Program))), "", "magictabs", () => Open(s.Name))));
        Restore();
        FollowNewWindows();
    }

    public void Dispose()
    {
        if (!_started) return;
        _started = false;
        _dragTimer.Stop();
        _saveTimer.Stop();
        _shownTimer.Stop();
        _shown.Clear();
        _hint?.CloseQuietly();
        _hint = null;
        SaveLive(); // grouped again if HDE starts again while the windows are there
        foreach (var hook in _hooks) Win.UnhookWinEvent(hook);
        _hooks.Clear();
        if (_showHook != IntPtr.Zero) Win.UnhookWinEvent(_showHook);
        _showHook = IntPtr.Zero;
        foreach (var (gone, moved) in _processHooks.Values)
        {
            Win.UnhookWinEvent(gone);
            Win.UnhookWinEvent(moved);
        }
        _processHooks.Clear();
        foreach (var g in _groups) g.Strip?.CloseQuietly();
        _groups.Clear();
        _of.Clear();
        _pids.Clear();
        WindowGroupInfo.Lookup = null;
        WindowGroupInfo.RaiseChanged();
        HumaSearch.RemoveSource("magictabs");
    }

    /// <summary>The settings changed (on their page): saved, and the tabs and rules follow them.</summary>
    public void Apply()
    {
        Settings.Normalize();
        _store.Save(Settings);
        FollowNewWindows();
        foreach (var g in _groups) g.Strip?.Place();
    }

    /// <summary>The groups from before HDE (re)started whose windows are still there, grouped again.</summary>
    private void Restore()
    {
        foreach (var live in Settings.Live)
        {
            if (GroupLogic.StillThere(live, (hwnd, pid) => Win.IsWindow(hwnd) && Win.ProcessOf(hwnd) == pid && Win.Groupable(hwnd) && !_of.ContainsKey(hwnd)) is not { } found) continue;
            var g = new WindowGroup { Name = live.Name, Front = found.Front };
            foreach (var m in found.Members) Add(g, m);
            _groups.Add(g);
            Show(g);
            Sync(g);
        }
        Settings.Live.Clear();
        TabsChanged();
    }

    // ------------------------------------------------------------ grouping

    /// <summary>
    /// <paramref name="window"/> joins <paramref name="target"/>'s group (a new one with both if
    /// it has none), as the tab in front.
    /// </summary>
    public void Join(IntPtr window, IntPtr target)
    {
        if (window == target || !Win.IsWindow(window) || !Win.IsWindow(target)) return;
        if (_of.TryGetValue(target, out var g))
        {
            JoinGroup(window, g, g.Members.Count);
            return;
        }
        if (_of.ContainsKey(window)) Remove(window, aside: false);
        g = new WindowGroup { Front = target };
        Add(g, target);
        _groups.Add(g);
        Show(g);
        JoinGroup(window, g, 1);
    }

    /// <summary><paramref name="window"/> joins <paramref name="g"/> at <paramref name="at"/>, as the tab in front.</summary>
    public void JoinGroup(IntPtr window, WindowGroup g, int at)
    {
        if (_of.TryGetValue(window, out var was))
        {
            if (was == g) return;
            Remove(window, aside: false);
        }
        if (!_groups.Contains(g) || !Win.IsWindow(window)) return;
        var old = g.Front;
        Add(g, window, Math.Clamp(at, 0, g.Members.Count));
        SwitchTo(g, window, activate: true, from: old);
        TabsChanged();
    }

    private void Add(WindowGroup g, IntPtr hwnd, int? at = null)
    {
        if (at is { } i) g.Members.Insert(i, hwnd);
        else g.Members.Add(hwnd);
        _of[hwnd] = g;
        var pid = Win.ProcessOf(hwnd);
        _pids[hwnd] = pid;
        Watch(pid);
    }

    /// <summary>Each member's program, noted when it joined: once a window is gone, Windows can't say whose it was.</summary>
    private readonly Dictionary<IntPtr, int> _pids = new();

    private void Unwatch(IntPtr member)
    {
        if (_pids.Remove(member, out var pid)) Unwatch(pid);
    }

    /// <summary>
    /// Takes <paramref name="hwnd"/> out of its group (a group of one is no group). Set aside (moved
    /// a little, so it's seen apart) when it's taken out by the user and still there.
    /// </summary>
    public void Remove(IntPtr hwnd, bool aside)
    {
        if (!_of.TryGetValue(hwnd, out var g)) return;
        var front = GroupLogic.FrontAfterRemoving(g.Members, hwnd, g.Front);
        g.Members.Remove(hwnd);
        _of.Remove(hwnd);
        Unwatch(hwnd);
        if (aside && Win.IsWindow(hwnd) && !Win.IsIconic(hwnd))
        {
            var r = Win.WindowRect(hwnd);
            var step = (int)Math.Round(32 * Win.Scale(hwnd));
            Win.SetWindowPos(hwnd, IntPtr.Zero, r.Left + step, r.Top + step, 0, 0, Win.SWP_NOSIZE | Win.SWP_NOACTIVATE | Win.SWP_NOZORDER | Win.SWP_ASYNCWINDOWPOS);
        }
        if (g.Members.Count < 2)
        {
            Dissolve(g);
            return;
        }
        if (front != g.Front) SwitchTo(g, front, activate: false, from: IntPtr.Zero);
        else g.Strip?.Refresh();
        TabsChanged();
    }

    /// <summary>Every window of the group goes back to being on its own (where it is).</summary>
    public void Dissolve(WindowGroup g)
    {
        foreach (var m in g.Members)
        {
            _of.Remove(m);
            Unwatch(m);
        }
        g.Members.Clear();
        g.Strip?.CloseQuietly();
        g.Strip = null;
        _groups.Remove(g);
        _retries.Remove(g);
        TabsChanged();
    }

    /// <summary>
    /// <paramref name="hwnd"/> becomes the tab in front: where the one in front was (maximized if
    /// it was), with the rest behind it.
    /// </summary>
    public void SwitchTo(WindowGroup g, IntPtr hwnd, bool activate, IntPtr? from = null)
    {
        if (!g.Members.Contains(hwnd)) return;
        var old = from ?? g.Front;
        g.Front = hwnd;
        g.QuietUntil = Environment.TickCount64 + 400;
        if (old != IntPtr.Zero && old != hwnd && Win.IsWindow(old))
        {
            if (Win.IsZoomed(old))
            {
                if (Win.IsIconic(hwnd) || !Win.IsZoomed(hwnd)) Win.ShowWindowAsync(hwnd, Win.SW_MAXIMIZE);
            }
            else if (!Win.IsIconic(old))
            {
                if (Win.IsZoomed(hwnd) || Win.IsIconic(hwnd)) Win.ShowWindowAsync(hwnd, Win.SW_RESTORE);
                Win.Cover(hwnd, Win.Frame(old), IntPtr.Zero);
            }
        }
        if (activate) Win.Activate(hwnd);
        g.Strip?.OwnedBy(hwnd);
        // The rest behind it, once Windows has done what was asked.
        _ui.BeginInvoke(() => Sync(g), DispatcherPriority.Background);
        g.Strip?.Refresh();
        TabsChanged();
    }

    /// <summary>The tab <paramref name="delta"/> on from the one in front, in the group of the window in front.</summary>
    public void Step(int delta)
    {
        if (!_of.TryGetValue(Win.GetForegroundWindow(), out var g) || g.Members.Count < 2) return;
        var at = g.Members.IndexOf(g.Front);
        SwitchTo(g, g.Members[GroupLogic.Step(g.Members.Count, at, delta)], activate: true);
    }

    /// <summary>The window in front leaves its group.</summary>
    public void UngroupForeground()
    {
        var hwnd = Win.GetForegroundWindow();
        if (_of.ContainsKey(hwnd)) Remove(hwnd, aside: true);
    }

    public void Close(IntPtr hwnd) => Win.Close(hwnd);

    public void CloseOthers(WindowGroup g, IntPtr keep)
    {
        foreach (var m in g.Members.Where(m => m != keep).ToList()) Win.Close(m);
    }

    public void Rename(WindowGroup g, string? name)
    {
        g.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        TabsChanged();
    }

    /// <summary>Moves a tab along its group's strip.</summary>
    public void MoveTab(WindowGroup g, int from, int to)
    {
        GroupLogic.Move(g.Members, from, to);
        g.Strip?.Refresh();
        TabsChanged();
    }

    /// <summary>"Never group this program": its windows leave their groups and aren't grouped again.</summary>
    public void Never(IntPtr hwnd)
    {
        if (Win.ExeOf(hwnd) is not { } exe) return;
        if (!GroupLogic.IsNever(exe, Settings.Never)) Settings.Never.Add(exe);
        foreach (var m in _of.Keys.Where(m => string.Equals(Win.ExeOf(m), exe, StringComparison.OrdinalIgnoreCase)).ToList()) Remove(m, aside: true);
        Apply();
    }

    // ------------------------------------------------------------ saved groups

    /// <summary>Remembers the group by its programs, as <paramref name="name"/> (replacing one of that name).</summary>
    public void Save(WindowGroup g, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var members = g.Members.Select(m => (Program: Win.ProgramOf(m), Title: Win.TitleOf(m)))
            .Where(m => m.Program is not null)
            .Select(m => new SavedMember { Program = m.Program!, Title = m.Title }).ToList();
        if (members.Count == 0) return;
        Settings.Saved.RemoveAll(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase));
        Settings.Saved.Add(new SavedGroup { Name = name, Members = members });
        g.Name = name;
        Apply();
        TabsChanged();
    }

    /// <summary>Starts every program of the saved group; their new windows are grouped as they show.</summary>
    public bool Open(string name)
    {
        if (Settings.Saved.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase)) is not { } saved) return false;
        var until = DateTime.UtcNow + OpeningTime;
        foreach (var m in saved.Members)
        {
            try
            {
                // As Windows names the program of a window (to know its window when it shows).
                var program = Path.GetFullPath(Environment.ExpandEnvironmentVariables(m.Program));
                using var _ = Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(program) ?? "" });
                // A program in the group twice (two of its windows) has two windows to wait for.
                var left = _opening.TryGetValue(program, out var already) && already.Group == saved.Name ? already.Left + 1 : 1;
                _opening[program] = (saved.Name, until, left);
            }
            catch (Exception ex)
            {
                Log.Error("A program of a saved window group couldn't be started", ex);
            }
        }
        FollowNewWindows();
        return true;
    }

    // ------------------------------------------------------------ rules: new windows

    /// <summary>New windows are followed only while a rule or an opening saved group needs them.</summary>
    private void FollowNewWindows()
    {
        foreach (var expired in _opening.Where(o => o.Value.Until < DateTime.UtcNow).Select(o => o.Key).ToList()) _opening.Remove(expired);
        var needed = _started && (Settings.Rules.Count > 0 || _opening.Count > 0);
        if (needed && _showHook == IntPtr.Zero)
        {
            _showHook = Win.SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, 0, 0, 0);
            if (_showHook == IntPtr.Zero) Log.Error("Window groups can't see new windows for their rules");
        }
        else if (!needed && _showHook != IntPtr.Zero)
        {
            Win.UnhookWinEvent(_showHook);
            _showHook = IntPtr.Zero;
        }
    }

    /// <summary>
    /// A window was shown (any window: menus and tooltips too, so the check here is cheap). One that
    /// could be a program's main window waits the delay, then <see cref="Consider"/> decides.
    /// </summary>
    private void Shown(IntPtr hwnd)
    {
        if (_of.ContainsKey(hwnd) || !Win.MaybeMain(hwnd)) return;
        _shown[hwnd] = Environment.TickCount64 + Settings.JoinDelayMilliseconds;
        if (!_shownTimer.IsEnabled) _shownTimer.Start();
    }

    private void ConsiderShown()
    {
        var now = Environment.TickCount64;
        foreach (var (hwnd, due) in _shown.Where(s => s.Value <= now).ToList())
        {
            _shown.Remove(hwnd);
            try { Consider(hwnd); }
            catch (Exception ex) { Log.Error("A new window couldn't be grouped by its rule", ex); }
        }
        if (_shown.Count == 0) _shownTimer.Stop();
    }

    /// <summary>A new window, grouped if a rule or an opening saved group says so.</summary>
    private void Consider(IntPtr hwnd)
    {
        if (_of.ContainsKey(hwnd) || !Win.Groupable(hwnd)) return;
        var program = Win.ProgramOf(hwnd);
        var exe = program is null ? null : Path.GetFileName(program);
        if (GroupLogic.IsNever(exe, Settings.Never)) return;
        if (program is not null && _opening.TryGetValue(program, out var opening) && opening.Until >= DateTime.UtcNow)
        {
            // The program's window: joined (or the first, waiting for the next); its later windows are its own.
            JoinNamed(hwnd, opening.Group);
            if (opening.Left > 1) _opening[program] = opening with { Left = opening.Left - 1 };
            else _opening.Remove(program);
            FollowNewWindows();
            return;
        }
        if (GroupLogic.RuleFor(exe, Settings.Rules, Settings.Never) is not { } rule) return;
        if (rule.Mode == RuleMode.IntoGroup && rule.Group is { } name)
        {
            JoinNamed(hwnd, name);
            return;
        }
        // With the program's other windows: its group if one is in one, else another of its windows.
        var same = _groups.FirstOrDefault(g => g.Members.Any(m => string.Equals(Win.ExeOf(m), exe, StringComparison.OrdinalIgnoreCase)));
        if (same is not null)
        {
            JoinGroup(hwnd, same, same.Members.Count);
            return;
        }
        var exes = new Dictionary<int, string?>();
        string? ExeOfProcess(IntPtr w)
        {
            var pid = Win.ProcessOf(w);
            return exes.TryGetValue(pid, out var known) ? known : exes[pid] = Win.ExeOf(w);
        }
        var other = Win.TopLevel().FirstOrDefault(w => w != hwnd && !_of.ContainsKey(w) && Win.MaybeMain(w)
            && string.Equals(ExeOfProcess(w), exe, StringComparison.OrdinalIgnoreCase) && Win.Groupable(w));
        if (other != IntPtr.Zero) Join(hwnd, other);
    }

    /// <summary>Into the group of that name; the first window of a group not there yet waits for a second.</summary>
    private void JoinNamed(IntPtr hwnd, string name)
    {
        if (_groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase)) is { } g)
        {
            JoinGroup(hwnd, g, g.Members.Count);
            return;
        }
        if (_waiting.TryGetValue(name, out var first) && first != hwnd && Win.IsWindow(first) && !_of.ContainsKey(first) && Win.Groupable(first))
        {
            _waiting.Remove(name);
            Join(hwnd, first);
            if (_of.TryGetValue(hwnd, out var made)) Rename(made, name);
            return;
        }
        _waiting[name] = hwnd;
    }

    // ------------------------------------------------------------ following the windows

    private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != 0 /* OBJID_WINDOW */ || idChild != 0) return;
        try
        {
            switch (type)
            {
                case EVENT_SYSTEM_FOREGROUND:
                    // Only the strips whose window was or is in front look different.
                    if (_of.TryGetValue(_lastForeground, out var was)) was.Strip?.Refresh();
                    _lastForeground = hwnd;
                    if (_of.TryGetValue(hwnd, out var fg))
                    {
                        if (fg.Front != hwnd && !Quiet(fg)) SwitchTo(fg, hwnd, activate: false);
                        else if (fg != was) fg.Strip?.Refresh();
                    }
                    break;
                case EVENT_SYSTEM_MOVESIZESTART:
                    MoveStarted(hwnd);
                    break;
                case EVENT_SYSTEM_MOVESIZEEND:
                    MoveEnded(hwnd);
                    break;
                case EVENT_SYSTEM_MINIMIZESTART when _of.TryGetValue(hwnd, out var mg) && mg.Front == hwnd && !Quiet(mg):
                    // The group minimizes as one.
                    mg.QuietUntil = Environment.TickCount64 + 600;
                    foreach (var m in mg.Members.Where(m => m != hwnd)) Win.ShowWindowAsync(m, Win.SW_SHOWMINNOACTIVE);
                    break;
                case EVENT_SYSTEM_MINIMIZEEND when _of.TryGetValue(hwnd, out var rg) && !Quiet(rg):
                    // One restored (from the taskbar, say): it's in front, and the rest come back behind it.
                    rg.QuietUntil = Environment.TickCount64 + 600;
                    rg.Front = hwnd;
                    rg.Strip?.OwnedBy(hwnd);
                    foreach (var m in rg.Members.Where(m => m != hwnd && Win.IsIconic(m))) Win.ShowWindowAsync(m, Win.SW_SHOWNOACTIVATE);
                    SyncSoon(rg, 250);
                    TabsChanged();
                    break;
                case EVENT_OBJECT_SHOW when hook == _showHook:
                    Shown(hwnd);
                    break;
                case EVENT_OBJECT_DESTROY when _of.ContainsKey(hwnd):
                    Remove(hwnd, aside: false);
                    break;
                case EVENT_OBJECT_HIDE when _of.ContainsKey(hwnd):
                    // Hidden for good (closed to the notification area, say), not for a moment.
                    _ui.BeginInvoke(() =>
                    {
                        if (_of.ContainsKey(hwnd) && !Win.IsWindowVisible(hwnd)) Remove(hwnd, aside: false);
                    }, DispatcherPriority.ApplicationIdle);
                    break;
                case EVENT_OBJECT_NAMECHANGE when _of.TryGetValue(hwnd, out var ng):
                    ng.Strip?.Refresh(); // the docks read titles themselves; nothing to save
                    break;
                case EVENT_OBJECT_LOCATIONCHANGE when _of.TryGetValue(hwnd, out var lg) && lg.Front == hwnd:
                    lg.Strip?.Place();
                    if (_frontMoving != lg) SyncSoon(lg, 0); // moved or resized by other means (maximized, snapped, by the program)
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Window groups couldn't follow a window", ex);
        }
    }

    private static bool Quiet(WindowGroup g) => Environment.TickCount64 < g.QuietUntil;

    private readonly HashSet<WindowGroup> _syncSoon = new();

    private void SyncSoon(WindowGroup g, int milliseconds)
    {
        if (!_syncSoon.Add(g)) return;
        void Run()
        {
            _syncSoon.Remove(g);
            if (_groups.Contains(g)) Sync(g);
        }
        if (milliseconds <= 0)
        {
            _ui.BeginInvoke(Run, DispatcherPriority.Background);
            return;
        }
        var timer = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Run();
        };
        timer.Start();
    }

    /// <summary>Every tab not in front put right behind the one in front, exactly over it; the strip on it.</summary>
    private void Sync(WindowGroup g)
    {
        foreach (var gone in g.Members.Where(m => !Win.IsWindow(m)).ToList()) Remove(gone, aside: false);
        if (!_groups.Contains(g)) return;
        var front = g.Front;
        if (!Win.IsIconic(front))
        {
            var frame = Win.Frame(front);
            var again = false;
            foreach (var m in g.Members.Where(m => m != front))
            {
                if (Win.IsIconic(m) || Win.IsZoomed(m))
                {
                    // Restored first (not brought forward); covered once Windows has done it.
                    Win.ShowWindowAsync(m, Win.SW_SHOWNOACTIVATE);
                    again = true;
                    continue;
                }
                Win.Cover(m, frame, front);
            }
            // A window that won't come out of maximized (or minimized) is tried a few times, not for ever.
            var tries = again ? _retries.GetValueOrDefault(g) + 1 : 0;
            if (tries is > 0 and <= 5)
            {
                _retries[g] = tries;
                SyncSoon(g, 200);
            }
            else
            {
                _retries.Remove(g);
                if (!again) FitSoon(g);
            }
        }
        g.Strip?.Place();
    }

    private readonly HashSet<WindowGroup> _fitSoon = new();

    /// <summary>Checks, once the tabs have been moved, that none sticks out from behind the one in front.</summary>
    private void FitSoon(WindowGroup g)
    {
        if (!_fitSoon.Add(g)) return;
        var timer = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _fitSoon.Remove(g);
            Fit(g);
        };
        timer.Start();
    }

    /// <summary>
    /// A tab that can't be made as small as the group (its program won't go smaller) would stick out
    /// from behind the one in front: the one in front grows to it instead, as a window with tabs
    /// is never smaller than its biggest tab's smallest size. Tried once for each size, so a window
    /// in front that can't grow either is left as it is.
    /// </summary>
    private void Fit(WindowGroup g)
    {
        if (!_groups.Contains(g) || _frontMoving == g || Win.IsIconic(g.Front) || Win.IsZoomed(g.Front)) return;
        var front = Win.Frame(g.Front);
        var need = GroupLogic.Fit(front.Tuple, g.Members
            .Where(m => m != g.Front && Win.IsWindow(m) && !Win.IsIconic(m) && !Win.IsZoomed(m))
            .Select(m => Win.Frame(m).Tuple));
        if (need is not { } size)
        {
            g.Grown = null;
            return;
        }
        if (g.Grown == size) return;
        g.Grown = size;
        Win.Cover(g.Front, new Win.Rect(front.Left, front.Top, front.Left + size.Width, front.Top + size.Height), IntPtr.Zero);
    }

    // ------------------------------------------------------------ dragging a window onto another

    private void MoveStarted(IntPtr hwnd)
    {
        if (_of.TryGetValue(hwnd, out var g))
        {
            // A group's window in front is moved: the strip follows, the rest catch up at the end.
            if (g.Front == hwnd) _frontMoving = g;
            return;
        }
        if (!Settings.GroupByDragging || !Win.Groupable(hwnd, orAsk: true) || GroupLogic.IsNever(Win.ExeOf(hwnd), Settings.Never)) return;
        _dragged = hwnd;
        _dragStart = Win.Frame(hwnd);
        _dragWasZoomed = Win.IsZoomed(hwnd);
        _dragGroupable.Clear();
        _target = null;
        _dragTimer.Start();
    }

    private void MoveEnded(IntPtr hwnd)
    {
        if (_frontMoving is { } moving && moving.Front == hwnd)
        {
            _frontMoving = null;
            Sync(moving);
        }
        if (hwnd != _dragged) return;
        _dragTimer.Stop();
        var target = HoldingKey() ? null : _target;
        _dragged = IntPtr.Zero;
        _target = null;
        _hint?.Hide();
        if (target is { } t) JoinAskingForAdmin(hwnd, t.Window);
    }

    /// <summary>
    /// Joins a dragged window to another; if either runs as administrator, only once HDE's helper
    /// for those runs (the user is asked, then Windows asks).
    /// </summary>
    private async void JoinAskingForAdmin(IntPtr hwnd, IntPtr target)
    {
        var admin = Win.Elevated((uint)Win.ProcessOf(hwnd)) || (!_of.ContainsKey(target) && Win.Elevated((uint)Win.ProcessOf(target)));
        if (admin && !await AdminWindows.StartAsync(AdminAsk.Ask)) return;
        if (Win.IsWindow(hwnd) && Win.IsWindow(target)) Join(hwnd, target);
    }

    private bool HoldingKey() => Settings.HoldToNotGroup switch
    {
        HoldKey.Shift => Win.KeyDown(VK_SHIFT),
        HoldKey.Ctrl => Win.KeyDown(VK_CONTROL),
        HoldKey.Alt => Win.KeyDown(VK_MENU),
        _ => false,
    };

    /// <summary>While a window is dragged: is it over another's title bar (or a group's tabs)? The hint shows where it would go.</summary>
    private void FollowDrag()
    {
        if (_dragged == IntPtr.Zero || !Win.IsWindow(_dragged))
        {
            _dragTimer.Stop();
            _hint?.Hide();
            return;
        }
        var now = Win.Frame(_dragged);
        if (_dragWasZoomed && !Win.IsZoomed(_dragged))
        {
            // A maximized window dragged by its title bar comes out of maximized first: its new size is the one it's moved at.
            _dragWasZoomed = false;
            _dragStart = now;
        }
        if (Math.Abs(now.Width - _dragStart.Width) > 2 || Math.Abs(now.Height - _dragStart.Height) > 2)
        {
            // Resized, not moved: nothing to group.
            _dragTimer.Stop();
            _dragged = IntPtr.Zero;
            _target = null;
            _hint?.Hide();
            return;
        }
        var (x, y) = Win.Cursor();
        _target = HoldingKey() ? null : TargetAt(x, y);
        if (_target is { } t)
        {
            _hint ??= new DropHint();
            _hint.ShowAt(t.Band);
        }
        else _hint?.Hide();
    }

    /// <summary>The window whose title bar (or group's tabs) is at the point, as seen: the first window there from the front.</summary>
    private (IntPtr Window, Win.Rect Band)? TargetAt(int x, int y)
    {
        var hint = _hint?.Handle ?? IntPtr.Zero;
        foreach (var top in Win.TopLevel())
        {
            if (top == _dragged || top == hint || !Win.IsWindowVisible(top) || Win.IsIconic(top)) continue;
            if (_groups.FirstOrDefault(g => g.Strip?.Handle == top) is { } stripGroup)
            {
                var strip = Win.WindowRect(top);
                if (strip.Contains(x, y)) return (stripGroup.Front, strip);
                continue;
            }
            var frame = Win.Frame(top);
            if (!frame.Contains(x, y) || Win.Cloaked(top)) continue;
            // The first window under the pointer decides: what's behind it can't be seen.
            var grouped = _of.TryGetValue(top, out var g) && g.Front == top;
            if (!grouped && !GroupableTarget(top)) return null;
            var band = new Win.Rect(frame.Left, frame.Top, frame.Right, Math.Min(frame.Bottom, frame.Top + Win.CaptionHeight(top)));
            return band.Contains(x, y) ? (top, band) : null;
        }
        return null;
    }

    /// <summary>Whether a window may be dropped on, asked once per drag (the pointer passes over the same windows again and again).</summary>
    private bool GroupableTarget(IntPtr hwnd)
    {
        if (_dragGroupable.TryGetValue(hwnd, out var known)) return known;
        return _dragGroupable[hwnd] = Win.Groupable(hwnd, orAsk: true) && !GroupLogic.IsNever(Win.ExeOf(hwnd), Settings.Never);
    }

    // ------------------------------------------------------------ the programs followed closely

    /// <summary>Destroyed, hidden, moved and renamed windows, followed only for the programs with a window in a group.</summary>
    private void Watch(int pid)
    {
        if (pid == 0) return;
        if (_processHooks.ContainsKey(pid))
        {
            _watchers[pid] = _watchers.GetValueOrDefault(pid) + 1;
            return;
        }
        var gone = Win.SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE, IntPtr.Zero, _proc, (uint)pid, 0, 0);
        var moved = Win.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_NAMECHANGE, IntPtr.Zero, _proc, (uint)pid, 0, 0);
        _processHooks[pid] = (gone, moved);
        _watchers[pid] = 1;
    }

    private readonly Dictionary<int, int> _watchers = new();

    private void Unwatch(int pid)
    {
        if (!_watchers.TryGetValue(pid, out var n)) return;
        if (n > 1)
        {
            _watchers[pid] = n - 1;
            return;
        }
        _watchers.Remove(pid);
        if (_processHooks.Remove(pid, out var hooks))
        {
            Win.UnhookWinEvent(hooks.Gone);
            Win.UnhookWinEvent(hooks.Moved);
        }
    }

    // ------------------------------------------------------------ strips and saving

    /// <summary>A group's strip was destroyed with the window that owned it: made again for the window in front now.</summary>
    public void StripLost(WindowGroup g)
    {
        g.Strip = null;
        _ui.BeginInvoke(() =>
        {
            if (_started && _groups.Contains(g) && g.Strip is null) Show(g);
        }, DispatcherPriority.Background);
    }

    private void Show(WindowGroup g)
    {
        try
        {
            g.Strip = new TabStrip(this, g);
            g.Strip.OwnedBy(g.Front);
            g.Strip.Refresh();
            g.Strip.Place();
        }
        catch (Exception ex)
        {
            Log.Error("A window group's tabs couldn't be made", ex);
        }
    }

    private void TabsChanged()
    {
        Changed?.Invoke();
        WindowGroupInfo.RaiseChanged();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>The groups as they are now, written down (grouped again after a restart, even an unexpected one).</summary>
    private void SaveLive()
    {
        Settings.Live = _groups.Where(g => g.Members.Count >= 2).Select(g => new LiveGroup
        {
            Name = g.Name,
            Front = Math.Max(0, g.Members.IndexOf(g.Front)),
            Members = g.Members.Select(m => new LiveMember { Window = m.ToInt64(), ProcessId = Win.ProcessOf(m) }).ToList(),
        }).ToList();
        _store.Save(Settings);
    }
}
