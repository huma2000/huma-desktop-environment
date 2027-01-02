using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using MagicDocks.Models;
using static Huma.Core.Native.NativeMethods;

namespace MagicDocks.Services;

/// <summary>
/// Hides Windows' taskbar on the screens where a dock takes over, and gives its band of the screen
/// to windows. Nothing of the user's settings changes (not even the taskbar's auto-hide): the
/// taskbar's window is hidden, and the screen's work area is widened without telling Explorer,
/// which would put both back. Explorer recomputes the work area now and then (an app bar moved, a
/// screen changed, it restarted), so that's watched and done again, for as long as a dock asks for
/// it: on a Windows build where the taskbar doesn't stay hidden, it's also made see-through and let
/// clicks pass. A taskbar that hides by itself (Windows' own setting) should have no band to give,
/// but on some builds Explorer keeps one clear for it all the same: that's given too.
/// <para>
/// The taskbar always comes back: when HUMA stops, crashes (the watchdog, <see cref="RunWatchdog"/>),
/// at the next start, on <c>--exit</c> and on uninstall. A marker file says it was hidden.
/// </para>
/// </summary>
internal sealed class TaskbarHider : IDisposable
{
    public const string WatchdogArgument = "--docks-watchdog";
    private const int SW_HIDE = 0, SW_SHOWNA = 8;
    private const int SPI_GETWORKAREA = 0x30, SPI_SETWORKAREA = 0x2F, SPIF_SENDCHANGE = 0x2;
    private const int WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E;
    private const uint EVENT_OBJECT_SHOW = 0x8002, WINEVENT_OUTOFCONTEXT = 0x0, WINEVENT_SKIPOWNPROCESS = 0x2;
    private const int OBJID_WINDOW = 0;
    private static readonly string[] Classes = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    private static TaskbarHider? _current;
    private readonly HwndSource _window;
    private readonly uint _taskbarCreated;
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly WinEventProc _onShow; // kept alive: Windows calls it
    private IntPtr _showHook;
    private uint _explorerPid;
    private HashSet<string> _wanted = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The taskbars hidden now, and their band (their place when hidden).</summary>
    private readonly Dictionary<IntPtr, Hidden> _hidden = new();
    /// <summary>The work area set per screen (Explorer's own differs: it recomputed).</summary>
    private readonly Dictionary<string, (RECT Work, int Kept)> _set = new(StringComparer.OrdinalIgnoreCase);
    private bool _watchdog;
    /// <summary>Explorer redoing it over and over (a loop): left alone for a while.</summary>
    private readonly Queue<long> _redone = new();
    private long _pausedUntil;
    /// <summary>
    /// Checks a moment after hiding that it worked, and every few seconds after: Windows updates can
    /// change the taskbar, and not every change of the work area is announced.
    /// </summary>
    private readonly DispatcherTimer _check = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private static readonly TimeSpan CheckSoon = TimeSpan.FromMilliseconds(1500), CheckLater = TimeSpan.FromSeconds(5);
    private int _failures;
    /// <summary>Hiding the window didn't hold: its taskbars are made see-through too.</summary>
    private bool _fade;
    private bool _bandSaid;

    /// <summary>A taskbar's place when it was hidden; with Windows' auto-hide, a band of nothing at the screen's edge (Explorer puts docks right at it). Thick: the taskbar's own.</summary>
    private sealed record Hidden(string Device, RECT Bar, DockEdge Edge, bool AutoHide, int Thick);

    /// <summary>How much of a screen's edge the docks there keep clear.</summary>
    private readonly Func<string, DockEdge, int> _kept;

    /// <summary>A screen's work area changed (docks there place themselves again).</summary>
    public event Action? WorkAreaChanged;

    /// <summary>The Windows build and its update ("26100.2605"), for the log: the taskbar may change with either.</summary>
    private static string WindowsBuild
    {
        get
        {
            var update = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null);
            return $"{Environment.OSVersion.Version.Build}.{update ?? 0}";
        }
    }

    public TaskbarHider(Func<string, DockEdge, int> kept)
    {
        _kept = kept;
        _window = new HwndSource(new HwndSourceParameters("HUMA taskbar")
        {
            WindowStyle = unchecked((int)0x80000000), // a popup, never shown
            ExtendedWindowStyle = (int)WS_EX_TOOLWINDOW,
            Width = 0, Height = 0,
        });
        _window.AddHook(OnMessage);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _onShow = OnShow;
        _soon.Tick += (_, _) =>
        {
            _soon.Stop();
            Apply();
        };
        _check.Tick += (_, _) =>
        {
            _check.Stop();
            Check();
        };
        if (_current is null)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => _current?.GiveBackAll();
            AppDomain.CurrentDomain.UnhandledException += (_, _) => _current?.GiveBackAll();
        }
        _current = this;
    }

    /// <summary>The marker: the taskbar was hidden and not given back yet.</summary>
    private static string MarkerPath => Path.Combine(HumaPaths.ModuleFolder("MagicDocks"), "taskbar-hidden");

    /// <summary>The screens (device names) whose taskbar is hidden from now on; the others get theirs back.</summary>
    public void Want(IEnumerable<string> devices)
    {
        var wanted = new HashSet<string>(devices, StringComparer.OrdinalIgnoreCase);
        if (wanted.SetEquals(_wanted)) return;
        _wanted = wanted;
        Apply();
    }

    /// <summary>How far a dock on <paramref name="device"/>'s <paramref name="edge"/> moves out: the hidden taskbar's thickness there.</summary>
    public int Offset(string device, DockEdge edge)
    {
        foreach (var hidden in _hidden.Values)
            if (hidden.Edge == edge && string.Equals(hidden.Device, device, StringComparison.OrdinalIgnoreCase))
                return Thickness(hidden.Bar, edge);
        return 0;
    }

    /// <summary>Hides what's wanted and shows the rest; widens the work areas Explorer narrowed again.</summary>
    private void Apply()
    {
        if (Environment.TickCount64 < _pausedUntil)
        {
            Soon(_pausedUntil - Environment.TickCount64 + 100);
            return;
        }
        var setup = DisplaySetup.Current();
        var changed = false;
        var bars = ExplorerTaskbars().ToList();
        Hook(bars.Count > 0 ? Pid(bars[0]) : 0);

        foreach (var (bar, gone) in _hidden.Where(h => !bars.Contains(h.Key) || !_wanted.Contains(h.Value.Device)).Select(h => (h.Key, h.Value)).ToList())
        {
            _hidden.Remove(bar);
            GiveBack(bar);
            changed |= GiveBackBand(gone, setup);
        }

        var autoHide = AutoHides();
        foreach (var bar in bars)
        {
            GetWindowRect(bar, out var rect);
            var monitor = setup.FromRect(rect);
            if (!_wanted.Contains(monitor.Device)) continue;
            if (!_hidden.ContainsKey(bar))
            {
                if (!_watchdog) StartWatchdog();
                WriteMarker();
                _hidden[bar] = BandOf(monitor, rect, autoHide);
            }
            else if (_hidden[bar].AutoHide != autoHide || _hidden[bar].Device != monitor.Device)
            {
                _hidden[bar] = BandOf(monitor, rect, autoHide); // its setting changed meanwhile
                _set.Remove(monitor.Device);
            }
            Hide(bar);
            changed |= TakeBand(_hidden[bar], monitor);
        }

        if (_hidden.Count == 0) DeleteMarker();
        else if (!_check.IsEnabled) CheckIn(CheckSoon);
        if (changed) WorkAreaChanged?.Invoke();
    }

    private static Hidden BandOf(MonitorInfo monitor, RECT rect, bool autoHide)
    {
        var edge = EdgeOf(rect, monitor.Bounds);
        return new Hidden(monitor.Device, autoHide ? AtEdge(monitor.Bounds, edge) : rect, edge, autoHide, Thickness(rect, edge));
    }

    /// <summary>The band a taskbar that hides by itself takes from windows: none, at its edge.</summary>
    internal static RECT AtEdge(RECT bounds, DockEdge edge)
    {
        switch (edge)
        {
            case DockEdge.Bottom: bounds.Top = bounds.Bottom; break;
            case DockEdge.Top: bounds.Bottom = bounds.Top; break;
            case DockEdge.Left: bounds.Right = bounds.Left; break;
            default: bounds.Left = bounds.Right; break;
        }
        return bounds;
    }

    /// <summary>
    /// Whether Windows' taskbar hides by itself (its own setting), as Explorer keeps it. Not asked with
    /// SHAppBarMessage: HDE's own tray answers that one.
    /// </summary>
    private static bool AutoHides() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3", "Settings", null) is byte[] { Length: > 8 } settings
        && (settings[8] & 1) != 0;

    private void Hide(IntPtr bar)
    {
        if (_fade) Fade(bar);
        if (IsWindowVisible(bar)) ShowWindow(bar, SW_HIDE);
    }

    /// <summary>See-through, with clicks passing to what's under it: for when Windows shows it whatever HDE does.</summary>
    private static void Fade(IntPtr bar)
    {
        var style = GetWindowLongPtr(bar, GWL_EXSTYLE).ToInt64();
        if ((style & Faded) != Faded) SetWindowLongPtr(bar, GWL_EXSTYLE, (IntPtr)(style | Faded));
        SetLayeredWindowAttributes(bar, 0, 0, LWA_ALPHA);
    }

    /// <summary>The taskbar as Windows had it: solid again (if it was faded) and shown.</summary>
    private static void GiveBack(IntPtr bar)
    {
        if (!IsWindow(bar)) return;
        var style = GetWindowLongPtr(bar, GWL_EXSTYLE).ToInt64();
        if ((style & Faded) == Faded) // Explorer's own has neither
        {
            SetLayeredWindowAttributes(bar, 0, 255, LWA_ALPHA);
            SetWindowLongPtr(bar, GWL_EXSTYLE, (IntPtr)(style & ~Faded));
        }
        ShowWindow(bar, SW_SHOWNA);
    }

    /// <summary>
    /// Whether the taskbars meant to be hidden are, and their band is the windows'. Done again if not,
    /// for as long as they're wanted hidden; a taskbar that keeps showing is made see-through too.
    /// </summary>
    private void Check()
    {
        if (_hidden.Count == 0) return;
        if (Environment.TickCount64 < _pausedUntil)
        {
            CheckIn(CheckSoon);
            return;
        }
        var setup = DisplaySetup.Current();
        var hidden = _hidden.Keys.All(bar => IsWindow(bar) && !IsWindowVisible(bar));
        var band = _hidden.Values.All(h => setup.ByDevice(h.Device) is { } monitor
            && (IsSet(h, monitor) || Wanted(h, monitor).Equals(monitor.Work)));
        if (hidden && band)
        {
            _failures = 0;
            CheckIn(CheckLater);
            return;
        }
        if (++_failures >= 3 && !hidden && !_fade)
        {
            _fade = true;
            Log.Error($"The Windows taskbar keeps showing on Windows build {WindowsBuild}: it's made see-through too");
        }
        if (_failures >= 4 && !band && !_bandSaid)
        {
            _bandSaid = true;
            Log.Error($"The space of the hidden taskbar doesn't stay with windows on Windows build {WindowsBuild}; it's tried again every few seconds");
        }
        Apply();
        CheckIn(_failures < 4 ? CheckSoon : CheckLater);
    }

    /// <summary>
    /// The screen's work area is the one HDE set, for as much as the docks keep now (another program's
    /// bar may keep more, so it can still stop before the taskbar's place).
    /// </summary>
    private bool IsSet(Hidden hidden, MonitorInfo monitor) =>
        _set.TryGetValue(hidden.Device, out var mine) && mine.Work.Equals(monitor.Work) && mine.Kept == _kept(hidden.Device, hidden.Edge);

    private RECT Wanted(Hidden hidden, MonitorInfo monitor)
    {
        var kept = _kept(hidden.Device, hidden.Edge);
        // Still the area HDE set, but the docks grew or shrank since: Explorer needn't do anything about
        // it (its own taskbar's band is thicker than both), so the area follows the docks here.
        return _set.TryGetValue(hidden.Device, out var mine) && mine.Work.Equals(monitor.Work)
            ? Follow(monitor.Work, monitor.Bounds, hidden.Edge, mine.Kept, kept)
            : Widen(monitor.Work, monitor.Bounds, hidden.Edge, hidden.Thick, kept, hidden.AutoHide);
    }

    /// <summary>The taskbar's band added to the screen's work area, unless it's in it already.</summary>
    private bool TakeBand(Hidden hidden, MonitorInfo monitor)
    {
        if (IsSet(hidden, monitor)) return false;
        var wider = Wanted(hidden, monitor);
        if (wider.Equals(monitor.Work)) return false;
        if (Redone()) return false;
        SystemParametersInfo(SPI_SETWORKAREA, 0, ref wider, 0); // Explorer isn't told: it would take the band back
        _set[monitor.Device] = (wider, _kept(hidden.Device, hidden.Edge));
        return true;
    }

    /// <summary>The band back to the taskbar; Explorer is told, and works the area out again itself.</summary>
    private bool GiveBackBand(Hidden hidden, DisplaySetup setup)
    {
        _set.Remove(hidden.Device);
        if (setup.ByDevice(hidden.Device) is not { } monitor) return false;
        var narrower = Narrow(monitor.Work, hidden.Bar, hidden.Edge);
        SystemParametersInfo(SPI_SETWORKAREA, 0, ref narrower, SPIF_SENDCHANGE);
        return true;
    }

    private void CheckIn(TimeSpan wait)
    {
        _check.Stop();
        _check.Interval = wait;
        _check.Start();
    }

    /// <summary>Explorer narrowed the area more than 8 times in 2 seconds: something answers every change; wait 5 seconds.</summary>
    private bool Redone()
    {
        var now = Environment.TickCount64;
        _redone.Enqueue(now);
        while (_redone.Count > 0 && now - _redone.Peek() > 2000) _redone.Dequeue();
        if (_redone.Count <= 8) return false;
        _redone.Clear();
        _pausedUntil = now + 5000;
        Log.Error("Explorer keeps taking the taskbar's band back; trying again in a moment");
        Soon(5100);
        return true;
    }

    /// <summary>
    /// The work area with the taskbar's band (<paramref name="thick"/>) in it, if the area stops at the
    /// band or before; never over what the docks there keep clear (<paramref name="kept"/>).
    /// A taskbar that hides by itself (<paramref name="autoHide"/>) needn't have one: only what's just
    /// as thick is taken for it, beyond the docks' or, as Explorer may put both in the same place, over them.
    /// An area that reaches under the docks stops at them.
    /// </summary>
    internal static RECT Widen(RECT work, RECT bounds, DockEdge edge, int thick, int kept, bool autoHide)
    {
        var clear = Clear(work, bounds, edge);
        if (clear < kept) return WithClear(work, bounds, edge, kept);
        if (clear < thick || autoHide && clear != thick + kept && (clear != thick || kept >= thick)) return work;
        return WithClear(work, bounds, edge, Math.Max(kept, clear - thick));
    }

    /// <summary>The work area once the docks that kept <paramref name="was"/> pixels keep <paramref name="kept"/>; what others keep beyond them stays.</summary>
    internal static RECT Follow(RECT work, RECT bounds, DockEdge edge, int was, int kept) =>
        WithClear(work, bounds, edge, Math.Max(kept, Clear(work, bounds, edge) - was + kept));

    /// <summary>How much of the screen's edge the work area leaves out.</summary>
    private static int Clear(RECT work, RECT bounds, DockEdge edge) => edge switch
    {
        DockEdge.Bottom => bounds.Bottom - work.Bottom, DockEdge.Top => work.Top - bounds.Top,
        DockEdge.Left => work.Left - bounds.Left, _ => bounds.Right - work.Right,
    };

    private static RECT WithClear(RECT work, RECT bounds, DockEdge edge, int clear)
    {
        switch (edge)
        {
            case DockEdge.Bottom: work.Bottom = bounds.Bottom - clear; break;
            case DockEdge.Top: work.Top = bounds.Top + clear; break;
            case DockEdge.Left: work.Left = bounds.Left + clear; break;
            default: work.Right = bounds.Right - clear; break;
        }
        return work;
    }

    /// <summary>The work area without the taskbar's band.</summary>
    internal static RECT Narrow(RECT work, RECT bar, DockEdge edge)
    {
        switch (edge)
        {
            case DockEdge.Bottom: work.Bottom = Math.Min(work.Bottom, bar.Top); break;
            case DockEdge.Top: work.Top = Math.Max(work.Top, bar.Bottom); break;
            case DockEdge.Left: work.Left = Math.Max(work.Left, bar.Right); break;
            default: work.Right = Math.Min(work.Right, bar.Left); break;
        }
        return work;
    }

    /// <summary>The screen edge a taskbar is on (the side its middle is nearer, along its long side).</summary>
    internal static DockEdge EdgeOf(RECT bar, RECT bounds)
    {
        if (bar.Width >= bar.Height)
            return bar.Top + bar.Bottom > bounds.Top + bounds.Bottom ? DockEdge.Bottom : DockEdge.Top;
        return bar.Left + bar.Right > bounds.Left + bounds.Right ? DockEdge.Right : DockEdge.Left;
    }

    private static int Thickness(RECT bar, DockEdge edge) => edge is DockEdge.Top or DockEdge.Bottom ? bar.Height : bar.Width;

    // ------------------------------------------------------------ watching Explorer

    /// <summary>Explorer shows its taskbar again now and then (a setting changed): hidden again at once.</summary>
    private void Hook(uint pid)
    {
        if (pid == _explorerPid && (_showHook != IntPtr.Zero || pid == 0)) return;
        if (_showHook != IntPtr.Zero) UnhookWinEvent(_showHook);
        _showHook = IntPtr.Zero;
        _explorerPid = pid;
        if (pid != 0) _showHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _onShow, pid, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    private void OnShow(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_WINDOW || !_hidden.ContainsKey(hwnd)) return;
        Hide(hwnd);
        Soon();
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)_taskbarCreated && _taskbarCreated != 0) Soon(); // Explorer restarted: new taskbars
        else if (msg == WM_SETTINGCHANGE && (int)wParam == SPI_SETWORKAREA || msg == WM_DISPLAYCHANGE) Soon();
        return IntPtr.Zero;
    }

    /// <summary>The docks keep more or less of an edge than before: the work area follows.</summary>
    public void KeptChanged() => Soon();

    private void Soon(long milliseconds = 80)
    {
        if (_wanted.Count == 0 && _hidden.Count == 0) return;
        _soon.Stop();
        _soon.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _soon.Start();
    }

    // ------------------------------------------------------------ giving it back

    /// <summary>Every taskbar back (HUMA stops or crashes).</summary>
    private void GiveBackAll()
    {
        if (_hidden.Count == 0) return;
        var setup = DisplaySetup.Current();
        foreach (var (bar, hidden) in _hidden.ToList())
        {
            GiveBack(bar);
            GiveBackBand(hidden, setup);
        }
        _hidden.Clear();
        DeleteMarker();
    }

    public void Dispose()
    {
        _soon.Stop();
        _check.Stop();
        GiveBackAll();
        if (_showHook != IntPtr.Zero) UnhookWinEvent(_showHook);
        _showHook = IntPtr.Zero;
        _window.Dispose();
        if (_current == this) _current = null;
    }

    /// <summary>
    /// With no HUMA running (after a crash, <c>--exit</c>, uninstall, or at start): if the marker
    /// says a taskbar was hidden, every hidden Explorer taskbar is shown and its band given back.
    /// </summary>
    public static void Recover()
    {
        if (!File.Exists(MarkerPath)) return;
        try
        {
            var setup = DisplaySetup.Current();
            var autoHide = AutoHides();
            foreach (var bar in ExplorerTaskbars())
            {
                var shown = IsWindowVisible(bar);
                GiveBack(bar);
                if (shown) continue;
                GetWindowRect(bar, out var rect);
                var monitor = setup.FromRect(rect);
                var band = BandOf(monitor, rect, autoHide);
                var narrower = Narrow(monitor.Work, band.Bar, band.Edge);
                SystemParametersInfo(SPI_SETWORKAREA, 0, ref narrower, SPIF_SENDCHANGE);
            }
            DeleteMarker();
        }
        catch (Exception ex)
        {
            Log.Error("Bringing the Windows taskbar back failed", ex);
        }
    }

    /// <summary>Explorer's taskbars (not HUMA's own window of that class, for programs' tray icons).</summary>
    private static IEnumerable<IntPtr> ExplorerTaskbars()
    {
        foreach (var cls in Classes)
            for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); window != IntPtr.Zero;
                 window = FindWindowEx(IntPtr.Zero, window, cls, null))
                if (Pid(window) != Environment.ProcessId) yield return window;
    }

    private static uint Pid(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid;
    }

    private static void WriteMarker()
    {
        try
        {
            if (File.Exists(MarkerPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
            File.WriteAllText(MarkerPath, "");
        }
        catch (Exception ex)
        {
            Log.Error("Noting that the taskbar is hidden failed", ex);
        }
    }

    private static void DeleteMarker()
    {
        try { File.Delete(MarkerPath); }
        catch (Exception ex) { Log.Error("Removing the taskbar note failed", ex); }
    }

    // ------------------------------------------------------------ the watchdog

    /// <summary>A small process that gives the taskbar back if HUMA ends without doing it (a crash, killed).</summary>
    private void StartWatchdog()
    {
        _watchdog = true;
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            Process.Start(new ProcessStartInfo(exe, $"{WatchdogArgument} {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Starting the taskbar watchdog failed", ex);
        }
    }

    /// <summary>In the watchdog process: waits for HUMA to end, then gives the taskbar back unless HUMA is back.</summary>
    public static void RunWatchdog(string[] args)
    {
        var i = Array.IndexOf(args, WatchdogArgument);
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return;
        try
        {
            using var main = Process.GetProcessById(pid);
            main.WaitForExit();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
        // Explorer may be restarting meanwhile: a few tries, unless HUMA started again (it does it itself).
        for (var attempt = 0; attempt < 30 && File.Exists(MarkerPath); attempt++)
        {
            if (Mutex.TryOpenExisting(HumaInstance.MutexName, out var running))
            {
                running.Dispose();
                return;
            }
            if (ExplorerTaskbars().Any()) Recover();
            if (File.Exists(MarkerPath)) Thread.Sleep(1000);
        }
    }

    private const int GWL_EXSTYLE = -20, LWA_ALPHA = 0x2;
    private const long Faded = WS_EX_LAYERED | WS_EX_TRANSPARENT;
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(int action, int param, ref RECT value, int flags);
}
