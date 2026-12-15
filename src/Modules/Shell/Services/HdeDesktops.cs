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
/// Hidden windows always come back: when HDE stops or ends, and, if it was killed, at its next
/// start (their handles are kept in a volatile registry key, gone at sign-out with the windows).
/// </para>
/// </summary>
public static class HdeDesktops
{
    private const string RecordKey = @"Software\HUMA HiddenWindows"; // its own volatile key: under Software\HUMA it could make that one volatile
    private const int MostDesktops = 9;

    private static readonly Dictionary<int, List<IntPtr>> Hidden = new();
    private static readonly Dictionary<int, IntPtr> Focus = new();
    private static readonly HashSet<IntPtr> Pinned = new();
    private static bool _started;

    /// <summary>How many desktops there are (at least one).</summary>
    public static int Count { get; private set; } = 1;

    /// <summary>The desktop shown, from 0.</summary>
    public static int Current { get; private set; }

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
        if (target == Current) return true;
        foreach (var windows in Hidden.Values) windows.Remove(hwnd);
        var group = WithDialogs(hwnd);
        foreach (var window in group) ShowWindowAsync(window, 0);
        if (!Hidden.TryGetValue(target, out var there)) Hidden[target] = there = new List<IntPtr>();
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
        foreach (var (desktop, windows) in Hidden)
            if (windows.Contains(root)) return desktop;
        return Current;
    }

    public static void Start()
    {
        if (_started) return;
        _started = true;
        ShowRecorded(); // windows a killed HDE left hidden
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
    }

    public static void Stop()
    {
        if (!_started) return;
        ShowEverything();
        _started = false;
        Changed -= OwnDesktops.RaiseChanged;
        OwnDesktops.Provide(null);
    }

    /// <summary>Shows desktop <paramref name="index"/>: this one's windows hidden, that one's shown.</summary>
    public static void SwitchTo(int index)
    {
        if (!_started || index == Current || index < 0 || index >= Count) return;
        var leaving = Leaving();
        Focus[Current] = NativeMethods.GetForegroundWindow();
        foreach (var hwnd in leaving) ShowWindowAsync(hwnd, 0 /* SW_HIDE */);
        // All recorded, even before they've hidden (ShowWindowAsync returns at once). Those that won't
        // (run as administrator) stay on every desktop, and showing them again does nothing.
        Hidden[Current] = leaving;
        Current = index;
        Arrive(index);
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

    /// <summary>The desktop shown closed (Win+Ctrl+F4): its windows join the one before (or after), which is shown.</summary>
    public static void CloseCurrent()
    {
        if (!_started || Count <= 1) return;
        var closing = Current;
        var into = closing > 0 ? closing - 1 : 1;
        // The neighbour's windows come out; the closing desktop's stay where they are, now on it.
        Arrive(into);
        var renumbered = new Dictionary<int, List<IntPtr>>();
        foreach (var (desktop, windows) in Hidden)
            if (desktop != closing && desktop != into) renumbered[desktop > closing ? desktop - 1 : desktop] = windows;
        Hidden.Clear();
        foreach (var (desktop, windows) in renumbered) Hidden[desktop] = windows;
        Focus.Clear();
        var names = DesktopPlans.Current.HdeNames;
        if (closing < names.Count)
        {
            names.RemoveAt(closing); // the names after it move up with their desktops
            DesktopPlans.Save();
        }
        Count--;
        Current = into > closing ? into - 1 : into;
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
        if (target == Current) return true;
        if (target == Count) Count++;
        foreach (var windows in Hidden.Values) windows.Remove(hwnd); // on another desktop: taken from there
        var group = WithDialogs(hwnd);
        foreach (var window in group) ShowWindowAsync(window, 0);
        if (!Hidden.TryGetValue(target, out var there)) Hidden[target] = there = new List<IntPtr>();
        there.InsertRange(0, group);
        Focus[target] = hwnd;
        SwitchTo(target);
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

    /// <summary>The windows to hide when this desktop is left: program windows and their dialogs, top first, not pinned, not HDE's.</summary>
    private static List<IntPtr> Leaving()
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && Belongs(GetAncestor(hwnd, 3 /* GA_ROOTOWNER */)) && !Pinned.Contains(GetAncestor(hwnd, 3))) found.Add(hwnd);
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
    private static void Arrive(int index)
    {
        if (Hidden.Remove(index, out var windows))
            foreach (var hwnd in Enumerable.Reverse(windows).Where(IsWindow)) ShowWindowAsync(hwnd, 8 /* SW_SHOWNA: as it was, not activated */);
        if (Focus.TryGetValue(index, out var focus) && IsWindow(focus) && IsWindowVisible(focus)) WindowApps.Activate(focus);
    }

    /// <summary>Every hidden window shown (HDE stopping, ending, or a desktop setting turned off).</summary>
    public static void ShowEverything()
    {
        foreach (var windows in Hidden.Values)
            foreach (var hwnd in Enumerable.Reverse(windows).Where(IsWindow)) ShowWindowAsync(hwnd, 8);
        Hidden.Clear();
        Count = 1;
        Current = 0;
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
}
