using System.Runtime.InteropServices;
using System.Windows.Threading;
using Huma.Core.Native;
using Microsoft.Win32;

namespace Huma;

/// <summary>
/// HDE as this account's shell, in Explorer's place (experimental, v0.32): Windows starts
/// <c>Huma.exe --shell</c> at sign-in instead of <c>explorer.exe</c> (the per-user
/// <c>Winlogon\Shell</c> value). Explorer then still opens folders, as a file manager only. Started
/// as the shell, HDE does what Explorer does at sign-in and while it runs, and Windows does not do
/// itself: tells Windows the shell is ready, starts the startup programs once per sign-in, starts
/// the system's tray icons (<see cref="ShellServices"/>), sends
/// new windows the taskbar's greeting (programs wait for it before showing progress on their button),
/// and takes the Windows-key shortcuts nobody owns without Explorer (Win+D, Win+E, Win+R, Win+I,
/// Win+P, Win+Shift+S; the docks take Win+number, Win+T and Win+B).
/// </summary>
internal static class ShellMode
{
    public const string Argument = "--shell";
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";

    /// <summary>This HDE was started as the shell.</summary>
    public static bool Active { get; private set; }

    /// <summary>What Windows starts as the shell for this account; null: the machine's (Explorer).</summary>
    public static string? Configured()
    {
        using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey);
        return key?.GetValue("Shell") as string;
    }

    /// <summary>HDE is this account's shell (from the next sign-in).</summary>
    public static bool IsSet => Configured() is { } shell && Environment.ProcessPath is { } exe && shell.Contains(exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value Windows runs: HDE, quoted, as the shell.</summary>
    public static string Command(string exe) => $"\"{exe}\" {Argument}";

    /// <summary>Makes HDE this account's shell, or gives the place back to Explorer (only if it's HDE's: another program's is left alone).</summary>
    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true);
        if (on && Environment.ProcessPath is { } exe) key.SetValue("Shell", Command(exe));
        else if (!on && Configured() is { } shell && shell.Contains("Huma.exe", StringComparison.OrdinalIgnoreCase)) key.DeleteValue("Shell", throwOnMissingValue: false);
    }

    private static readonly List<GlobalHotkey> Keys = new();
    private static WinEventProc? _proc;
    private static IntPtr _hook;
    private static bool _desktops;
    private static readonly HashSet<IntPtr> Greeted = new();
    private static uint _buttonCreated;

    /// <summary>Started as the shell: Explorer's sign-in duties, done once the modules run.</summary>
    /// <summary>HDE's commands for its own panels: for docks, the radial menu, shortcuts and searches.</summary>
    public const string QuickSettingsCommand = "huma.quicksettings", NotificationsCommand = "huma.notifications", PinCommand = "huma.desktops.pin";

    public static void Start(string[] args, Dispatcher ui)
    {
        // Quick settings help beside Explorer too (brightness of external screens, the sound output).
        HumaActions.Register(QuickSettingsCommand, () => Loc.Get("HumaQsTitle"), QuickSettings.Toggle);
        Active = args.Contains(Argument);
        if (!Active) return;
        SignalReady();
        StartupPrograms.StartOncePerSession();
        if (TrayService.ExplorerTray() == IntPtr.Zero)
        {
            ShellServices.Start();
            WindowsNotifications.Start(ui); // Windows still keeps them; showing them was Explorer's
            TaskSwitcher.Start(ui); // Alt+Tab with live pictures (Windows' own falls back to the old one)
            HdeDesktops.Start(); // Windows' virtual desktops are Explorer's
            Drives.Start(ui); // AutoPlay is Explorer's
            WallpaperSlideshow.Start(); // so is changing the wallpaper
            BrightnessOverlay.Start(); // and the brightness keys' overlay
            _desktops = true;
            HumaActions.Register(PinCommand, () => Loc.Get("HumaDesktopPin"), () => KeyOverlay.ShowPinned(HdeDesktops.TogglePin(NativeMethods.GetForegroundWindow())));
            HumaActions.Register(NotificationsCommand, () => Loc.Get("HumaNoteCenter"), NotificationCenter.Toggle);
        }
        Greet();
        TakeKeys();
    }

    public static void Stop()
    {
        WindowsNotifications.Stop();
        TaskSwitcher.Stop();
        HdeDesktops.Stop(); // every hidden window shown again
        Drives.Stop();
        WallpaperSlideshow.Stop();
        BrightnessOverlay.Stop();
        _desktops = false;
        foreach (var key in Keys) key.Dispose();
        Keys.Clear();
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    /// <summary>The sign-in screen waits for the shell to say it's ready (Explorer does): the events it waits on, set.</summary>
    private static void SignalReady()
    {
        foreach (var name in new[] { "Global\\msgina: ShellReadyEvent", "msgina: ShellReadyEvent", "ShellDesktopSwitchEvent", "Global\\ShellDesktopSwitchEvent" })
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(name, out var ready))
                    using (ready)
                        ready.Set();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
            {
                // Not ours to set (or not there): nothing waits on it then.
            }
        }
    }

    /// <summary>
    /// "TaskbarButtonCreated", which Explorer's taskbar sends each new window: programs wait for it
    /// before they report progress or badges. Sent once to each program's window as it's shown.
    /// </summary>
    private static void Greet()
    {
        _buttonCreated = RegisterWindowMessage("TaskbarButtonCreated");
        _proc = (_, type, hwnd, idObject, idChild, _, _) =>
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (type == 0x8001 /* EVENT_OBJECT_DESTROY */)
            {
                Greeted.Remove(hwnd);
                return;
            }
            if (!TaskbarWindow(hwnd) || !Greeted.Add(hwnd)) return;
            SendNotifyMessage(hwnd, _buttonCreated, IntPtr.Zero, IntPtr.Zero);
        };
        _hook = SetWinEventHook(0x8001, 0x8002 /* EVENT_OBJECT_DESTROY, EVENT_OBJECT_SHOW */, IntPtr.Zero, _proc, 0, 0, 0);
    }

    /// <summary>A window the taskbar would show a button for: shown, top-level, not owned (or marked as an app window), not a tool window.</summary>
    internal static bool TaskbarWindow(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd) return false;
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0 || (ex & 0x08000000 /* WS_EX_NOACTIVATE */) != 0) return false;
        return (ex & 0x40000 /* WS_EX_APPWINDOW */) != 0 || GetWindow(hwnd, 4 /* GW_OWNER */) == IntPtr.Zero;
    }

    /// <summary>The Windows-key shortcuts Explorer owns, which nobody owns without it.</summary>
    private static void TakeKeys()
    {
        void Key(string keys, Action run, int id)
        {
            var hotkey = new GlobalHotkey(keys, () =>
            {
                try { run(); }
                catch (Exception ex) { Log.Error($"{keys} failed", ex); }
            }, keys + " (as the shell)", id);
            Keys.Add(hotkey);
        }
        Key("Win+D", ShowDesktop.Toggle, 0x5344);
        Key("Win+E", () => Launch.Explorer(""), 0x5345);
        Key("Win+I", () => Launch.Open("ms-settings:"), 0x5349);
        Key("Win+P", () => Launch.Open(System.IO.Path.Combine(Environment.SystemDirectory, "DisplaySwitch.exe")), 0x5350);
        Key("Win+Shift+S", () => Launch.Open("ms-screenclip:"), 0x5353);
        Key("Win+N", () => { if (WindowsNotifications.Running) NotificationCenter.Toggle(); }, 0x534E);
        Key("Win+A", QuickSettings.Toggle, 0x5341);
        Key("Win+Tab", TaskSwitcher.Overview, 0x5354);
        if (_desktops)
        {
            void Desktops(string keys, Action change, int id) => Key(keys, () =>
            {
                change();
                KeyOverlay.ShowDesktop(HdeDesktops.Current, HdeDesktops.Count);
            }, id);
            Desktops("Win+Ctrl+D", HdeDesktops.Add, 0x5360);
            Desktops("Win+Ctrl+F4", HdeDesktops.CloseCurrent, 0x5361);
            Desktops("Win+Ctrl+Left", () => HdeDesktops.Step(-1), 0x5362);
            Desktops("Win+Ctrl+Right", () => HdeDesktops.Step(1), 0x5363);
            Desktops("Win+Ctrl+Shift+Left", () => HdeDesktops.MoveForeground(-1), 0x5364);
            Desktops("Win+Ctrl+Shift+Right", () => HdeDesktops.MoveForeground(1), 0x5365);
            // Snap: Explorer's. FancyZones, if it takes these keys, gets them first (its hook runs before hotkeys).
            Key("Win+Left", () => WindowSnap.Press(WindowSnap.Key.Left), 0x5370);
            Key("Win+Right", () => WindowSnap.Press(WindowSnap.Key.Right), 0x5371);
            Key("Win+Up", () => WindowSnap.Press(WindowSnap.Key.Up), 0x5372);
            Key("Win+Down", () => WindowSnap.Press(WindowSnap.Key.Down), 0x5373);
        }
        // Run: HDE's Start search starts what's typed (no Explorer, no Run dialog of its own).
        Key("Win+R", () => { if (HumaActions.Offers("start.search")) HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = "start.search" }); }, 0x5352);
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool SendNotifyMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
}

/// <summary>
/// Win+D without Explorer: every program's window minimized, and pressed again (before any was
/// brought back), the same windows restored.
/// </summary>
internal static class ShowDesktop
{
    private static List<IntPtr>? _minimized;

    public static void Toggle()
    {
        if (_minimized is { } before && before.Any(h => IsWindow(h) && IsIconic(h)))
        {
            foreach (var hwnd in before.Where(h => IsWindow(h) && IsIconic(h))) ShowWindowAsync(hwnd, 4 /* SW_SHOWNOACTIVATE */);
            _minimized = null;
            return;
        }
        var list = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (ShellMode.TaskbarWindow(hwnd) && !IsIconic(hwnd) && Process(hwnd) != Environment.ProcessId) list.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        foreach (var hwnd in list) ShowWindowAsync(hwnd, 7 /* SW_SHOWMINNOACTIVE */);
        _minimized = list;
    }

    private static int Process(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
