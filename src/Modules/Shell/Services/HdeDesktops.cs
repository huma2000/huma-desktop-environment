using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Shell.Services;

/// <summary>
/// HDE's own virtual desktops (v0.34), for when there's no Explorer: Windows' virtual desktops live in
/// Explorer, so without it there are none. As VirtuaWin and Dexpot did, switching hides the
/// windows of the desktop left and shows those of the desktop chosen, in their state and order,
/// with the one last used in front.
/// <para>
/// A window belongs to the desktop it was on when that desktop was left; a window's dialogs go
/// with it. Pinned windows show on every desktop. HDE's own windows, and tool windows that belong
/// to no program window, stay everywhere. Windows run as administrator can't be hidden by HDE
/// (they stay on every desktop).
/// </para>
/// <para>
/// Each screen can have its desktops of its own (v0.36, Settings → Desktops: "each screen switches
/// on its own", as macOS and Plasma can): then switching changes only the screen in use (the one of
/// the window in front, else the pointer's), and a window belongs to the screen it's on. Off, every
/// screen switches together (one "screen" for all, named "").
/// </para>
/// <para>
/// Hidden windows always come back: when HDE stops or ends, and, if it was killed, at its next
/// start (their handles are kept in a volatile registry key, gone at sign-out with the windows).
/// </para>
/// </summary>
public static class HdeDesktops
{
    private const string RecordKey = @"Software\HUMA HiddenWindows"; // its own volatile key: under Software\HUMA it could make that one volatile
    private const int MostDesktops = 9;

    private static readonly Dictionary<(string Screen, int Desktop), List<IntPtr>> Hidden = new();
    private static readonly Dictionary<(string Screen, int Desktop), IntPtr> Focus = new();
    private static readonly Dictionary<string, int> Shown = new();
    private static readonly HashSet<IntPtr> Pinned = new();
    private static bool _started, _perScreen;

    /// <summary>How many desktops there are (at least one); the same on every screen.</summary>
    public static int Count { get; private set; } = 1;

    /// <summary>The desktop shown, from 0 (on the screen in use, when each screen has its own).</summary>
    public static int Current => CurrentOn(ActiveScreen());

    /// <summary>Each screen switches on its own (Settings → Desktops). Changing it shows every window again, on one desktop.</summary>
    public static bool PerScreen
    {
        get => _perScreen;
        set
        {
            if (value == _perScreen) return;
            ShowEverything();
            _perScreen = value;
            Changed?.Invoke();
        }
    }

    /// <summary>The desktop shown on a screen.</summary>
    private static int CurrentOn(string screen) => Shown.TryGetValue(screen, out var index) ? index : 0;

    /// <summary>The screen a window counts on: its monitor's device name when each screen has its own desktops, else "".</summary>
    private static string ScreenOf(IntPtr hwnd) => _perScreen ? Monitors.DeviceOf(MonitorFromWindow(hwnd, 2 /* nearest */)) : "";

    /// <summary>The screen in use: the window in front's, else the pointer's ("" when screens switch together).</summary>
    private static string ActiveScreen()
    {
        if (!_perScreen) return "";
        var front = GetAncestor(NativeMethods.GetForegroundWindow(), 3);
        if (front != IntPtr.Zero && Belongs(front)) return ScreenOf(front);
        GetCursorPos(out var point);
        return Monitors.DeviceOf(MonitorFromPoint(point, 2));
    }

    /// <summary>A desktop was added, closed or switched to.</summary>
    public static event Action? Changed;

    /// <summary>HDE's desktops are in use (HDE as the shell, no Explorer): the rest of HDE follows them instead of Windows'.</summary>
    public static bool Running => _started;

    /// <summary>
    /// A desktop's ID, for gardens and widgets that show only on some desktops: the same for the
    /// same place in the row each time, so a garden kept for "desktop 2" finds it after a restart.
    /// </summary>
    public static Guid IdOf(int index) => new(0x48444531, 0x4445, 0x534B, 0, 0, 0, 0, 0, 0, 0, (byte)index);

    /// <summary>A desktop's name: the one given it (Settings → Desktops), else "Desktop N".</summary>
    public static string NameOf(int index)
    {
        var names = DesktopPlans.Current.HdeNames;
        return index < names.Count && !string.IsNullOrWhiteSpace(names[index]) ? names[index] : Loc.Format("HumaVirtualDesktopNumber", index + 1);
    }

    /// <summary>Names a desktop ("" for "Desktop N" again); saved with HDE's settings.</summary>
    public static void Rename(int index, string name)
    {
        if (index < 0 || index >= MostDesktops) return;
        var names = DesktopPlans.Current.HdeNames;
        while (names.Count <= index) names.Add("");
        names[index] = name.Trim();
        DesktopPlans.Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// A window (with its dialogs) sent to desktop <paramref name="target"/> without switching there
    /// (an app that always opens there, an app set). False if it can't go.
    /// </summary>
    public static bool SendTo(IntPtr hwnd, int target)
    {
        hwnd = GetAncestor(hwnd, 3);
        if (!_started || target < 0 || target >= Count || !Belongs(hwnd) || Pinned.Contains(hwnd)) return false;
        var screen = ScreenOf(hwnd);
        if (target == CurrentOn(screen)) return true;
        foreach (var windows in Hidden.Values) windows.Remove(hwnd);
        var group = WithDialogs(hwnd);
        foreach (var window in group) ShowWindowAsync(window, 0);
        if (!Hidden.TryGetValue((screen, target), out var there)) Hidden[(screen, target)] = there = new List<IntPtr>();
        there.InsertRange(0, group);
        Record();
        return true;
    }

    /// <summary>Where a window is: the desktop it's hidden on, else the one shown; null for pinned windows and HDE's own.</summary>
    public static int? DesktopOf(IntPtr hwnd)
    {
        if (!_started) return null;
        var root = GetAncestor(hwnd, 3);
        if (root == IntPtr.Zero || Pinned.Contains(root) || !Belongs(root)) return null;
        foreach (var (place, windows) in Hidden)
            if (windows.Contains(root)) return place.Desktop;
        return CurrentOn(ScreenOf(root));
    }

    public static void Start()
    {
        if (_started) return;
        _started = true;
        ShowRecorded(); // windows a killed HDE left hidden
        _screens = Monitors.All();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ShowEverything();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => ShowEverything();
        Changed += OwnDesktops.RaiseChanged;
        OwnDesktops.Provide(new Provider()); // the core's desktop wrappers and app sets use them now
    }

    /// <summary>These desktops, for the core (<see cref="OwnDesktops"/>).</summary>
    private sealed class Provider : IOwnDesktops
    {
        public int Count => HdeDesktops.Count;
        public int Current => HdeDesktops.Current;
        public Guid IdOf(int index) => HdeDesktops.IdOf(index);
        public string NameOf(int index) => HdeDesktops.NameOf(index);
        public void Rename(int index, string name) => HdeDesktops.Rename(index, name);
        public void SwitchTo(int index) => HdeDesktops.SwitchTo(index);
        public void Add() => HdeDesktops.Add();
        public void CloseCurrent() => HdeDesktops.CloseCurrent();
        public bool SendTo(IntPtr hwnd, int target) => HdeDesktops.SendTo(hwnd, target);
        public bool MoveWindow(IntPtr hwnd, int target) => HdeDesktops.MoveWindow(hwnd, target);
        public int? DesktopOf(IntPtr hwnd) => HdeDesktops.DesktopOf(hwnd);
        public bool IsAway(IntPtr hwnd) => HdeDesktops.IsAway(hwnd);
        public void Pin(IntPtr hwnd) { if (!HdeDesktops.IsPinned(hwnd)) HdeDesktops.TogglePin(hwnd); }
    }

    public static void Stop()
    {
        if (!_started) return;
        ShowEverything();
        _started = false;
        Changed -= OwnDesktops.RaiseChanged;
        OwnDesktops.Provide(null);
    }

    /// <summary>Shows desktop <paramref name="index"/> (on the screen in use): this one's windows hidden, that one's shown.</summary>
    public static void SwitchTo(int index) => SwitchTo(ActiveScreen(), index);

    private static void SwitchTo(string screen, int index)
    {
        var current = CurrentOn(screen);
        if (!_started || index == current || index < 0 || index >= Count) return;
        var leaving = Leaving(screen);
        Focus[(screen, current)] = NativeMethods.GetForegroundWindow();
        foreach (var hwnd in leaving) ShowWindowAsync(hwnd, 0 /* SW_HIDE */);
        // All recorded, even before they've hidden (ShowWindowAsync returns at once). Those that won't
        // (run as administrator) stay on every desktop, and showing them again does nothing.
        Hidden[(screen, current)] = leaving;
        Shown[screen] = index;
        Arrive(screen, index);
        Record();
        Changed?.Invoke();
    }

    /// <summary>One along (Win+Ctrl+Left/Right); not past the first or last.</summary>
    public static void Step(int step) => SwitchTo(Math.Clamp(Current + step, 0, Count - 1));

    /// <summary>A new desktop, switched to (Win+Ctrl+D).</summary>
    public static void Add()
    {
        if (!_started || Count >= MostDesktops) return;
        Count++;
        SwitchTo(Count - 1);
    }

    /// <summary>
    /// The desktop shown closed (Win+Ctrl+F4), on every screen: its windows join the one before (or
    /// after). A screen showing it shows that one; elsewhere its windows wait on that one.
    /// </summary>
    public static void CloseCurrent()
    {
        if (!_started || Count <= 1) return;
        var closing = Current;
        var into = closing > 0 ? closing - 1 : 1;
        var screens = Shown.Keys.Concat(Hidden.Keys.Select(k => k.Screen)).Append(ActiveScreen()).Distinct().ToList();
        foreach (var screen in screens)
        {
            var shown = CurrentOn(screen);
            if (shown == closing)
            {
                // The neighbour's windows come out; the closing desktop's stay where they are, now on it.
                Arrive(screen, into);
                Shown[screen] = into;
            }
            else if (Hidden.Remove((screen, closing), out var orphans))
            {
                if (shown == into) foreach (var hwnd in Enumerable.Reverse(orphans).Where(IsWindow)) ShowWindowAsync(hwnd, 8);
                else
                {
                    if (!Hidden.TryGetValue((screen, into), out var there)) Hidden[(screen, into)] = there = new List<IntPtr>();
                    there.AddRange(orphans);
                }
            }
        }
        var renumbered = Hidden.Where(h => h.Key.Desktop != closing)
            .ToDictionary(h => (h.Key.Screen, h.Key.Desktop > closing ? h.Key.Desktop - 1 : h.Key.Desktop), h => h.Value);
        Hidden.Clear();
        foreach (var (place, windows) in renumbered) Hidden[place] = windows;
        foreach (var screen in Shown.Keys.ToList()) if (Shown[screen] > closing) Shown[screen]--;
        Focus.Clear();
        var plans = DesktopPlans.Current;
        if (closing < plans.HdeNames.Count || closing < plans.HdeWallpapers.Count)
        {
            // The names and pictures after it move up with their desktops.
            if (closing < plans.HdeNames.Count) plans.HdeNames.RemoveAt(closing);
            if (closing < plans.HdeWallpapers.Count) plans.HdeWallpapers.RemoveAt(closing);
            DesktopPlans.Save();
        }
        Count--;
        Record();
        Changed?.Invoke();
    }

    /// <summary>The window in front moved to the desktop before or after (Win+Ctrl+Shift+Left/Right), which is then shown.</summary>
    public static void MoveForeground(int step) => MoveWindow(NativeMethods.GetForegroundWindow(), Current + step);

    /// <summary>
    /// A window (with its dialogs) moved to desktop <paramref name="target"/>, which is then shown with
    /// it in front; one past the last makes a new desktop. False if it can't go (pinned, HDE's own).
    /// </summary>
    public static bool MoveWindow(IntPtr hwnd, int target)
    {
        hwnd = GetAncestor(hwnd, 3);
        if (!_started || target < 0 || target > Count || (target == Count && Count >= MostDesktops) || !Belongs(hwnd) || Pinned.Contains(hwnd)) return false;
        var screen = ScreenOf(hwnd);
        if (target == CurrentOn(screen)) return true;
        if (target == Count) Count++;
        foreach (var windows in Hidden.Values) windows.Remove(hwnd); // on another desktop: taken from there
        var group = WithDialogs(hwnd);
        foreach (var window in group) ShowWindowAsync(window, 0);
        if (!Hidden.TryGetValue((screen, target), out var there)) Hidden[(screen, target)] = there = new List<IntPtr>();
        there.InsertRange(0, group);
        Focus[(screen, target)] = hwnd;
        SwitchTo(screen, target);
        return true;
    }

    /// <summary>The window (with its dialogs) shows on every desktop, or no longer does. True if it's pinned now.</summary>
    public static bool TogglePin(IntPtr hwnd)
    {
        hwnd = GetAncestor(hwnd, 3);
        if (!_started || !Belongs(hwnd)) return false;
        if (Pinned.Remove(hwnd)) return false;
        Pinned.Add(hwnd);
        return true;
    }

    /// <summary>The window is on another of HDE's desktops (hidden by HDE, not closed).</summary>
    public static bool IsAway(IntPtr hwnd) => _started && Hidden.Values.Any(w => w.Contains(hwnd));

    public static bool IsPinned(IntPtr hwnd) => Pinned.Contains(GetAncestor(hwnd, 3));

    /// <summary>The windows to hide when this desktop is left (on that screen): program windows and their dialogs, top first, not pinned, not HDE's.</summary>
    private static List<IntPtr> Leaving(string screen)
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            var root = GetAncestor(hwnd, 3 /* GA_ROOTOWNER */);
            if (IsWindowVisible(hwnd) && Belongs(root) && !Pinned.Contains(root) && ScreenOf(root) == screen) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>A program's window that changes desktops: one a taskbar would show, not HDE's own.</summary>
    private static bool Belongs(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !TaskSwitcher.IsSwitchable(hwnd)) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != Environment.ProcessId;
    }

    /// <summary>The window and the visible windows it owns (its dialogs).</summary>
    private static List<IntPtr> WithDialogs(IntPtr owner)
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetAncestor(hwnd, 3) == owner) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        if (!found.Contains(owner)) found.Add(owner);
        return found;
    }

    /// <summary>A desktop's windows shown again, bottom first so their order comes back, the last used in front.</summary>
    private static void Arrive(string screen, int index)
    {
        if (Hidden.Remove((screen, index), out var windows))
            foreach (var hwnd in Enumerable.Reverse(windows).Where(IsWindow)) ShowWindowAsync(hwnd, 8 /* SW_SHOWNA: as it was, not activated */);
        if (Focus.TryGetValue((screen, index), out var focus) && IsWindow(focus) && IsWindowVisible(focus)) WindowApps.Activate(focus);
    }

    private static HashSet<string>? _screens;

    /// <summary>
    /// The display settings changed. When a screen came or went while each screen has its own
    /// desktops, every window is shown again, on one desktop (one hidden on a screen that's gone
    /// could otherwise not be reached), and that is announced. A new resolution or scaling alone
    /// changes nothing.
    /// </summary>
    public static void ScreensChanged()
    {
        var now = Monitors.All();
        if (_screens is not null && _screens.SetEquals(now)) return;
        _screens = now;
        if (!_perScreen) return;
        ShowEverything();
        Changed?.Invoke();
    }

    /// <summary>Every hidden window shown (HDE stopping, ending, or a desktop setting turned off).</summary>
    public static void ShowEverything()
    {
        foreach (var windows in Hidden.Values)
            foreach (var hwnd in Enumerable.Reverse(windows).Where(IsWindow)) ShowWindowAsync(hwnd, 8);
        Hidden.Clear();
        Focus.Clear();
        Shown.Clear();
        Count = 1;
        Record();
    }

    /// <summary>The hidden windows' handles kept in a volatile key, for the next HDE if this one is killed.</summary>
    private static void Record()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKey(RecordKey, throwOnMissingSubKey: false);
            var all = Hidden.Values.SelectMany(w => w).ToList();
            if (all.Count == 0) return;
            using var key = Registry.CurrentUser.CreateSubKey(RecordKey, true, RegistryOptions.Volatile);
            key?.SetValue("Windows", string.Join(",", all.Select(h => ((long)h).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException)
        {
            Log.Error("Keeping the list of hidden windows failed", ex);
        }
    }

    private static void ShowRecorded()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RecordKey);
            if (key?.GetValue("Windows") is string list)
                foreach (var hwnd in Parse(list).Where(h => IsWindow(h) && !IsWindowVisible(h))) ShowWindowAsync(hwnd, 8);
            Registry.CurrentUser.DeleteSubKey(RecordKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException)
        {
            Log.Error("Showing windows hidden before failed", ex);
        }
    }

    /// <summary>The handles in the record (numbers, comma-separated); what isn't one is skipped.</summary>
    public static List<IntPtr> Parse(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(s => long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? (IntPtr?)n : null)
        .Where(h => h is { } v && v != IntPtr.Zero).Select(h => h!.Value).ToList();

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }
}

/// <summary>Screens by their device name ("\\.\DISPLAY2"), which stays the same while the screen stays connected.</summary>
internal static class Monitors
{
    /// <summary>The device names of the screens connected now.</summary>
    public static HashSet<string> All()
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) => { all.Add(DeviceOf(monitor)); return true; }, IntPtr.Zero);
        return all;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);

    public static string DeviceOf(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) ? info.szDevice : "";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public int l1, t1, r1, b1, l2, t2, r2, b2;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);
}
