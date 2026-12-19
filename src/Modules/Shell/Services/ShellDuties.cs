using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Shell.Services;

/// <summary>
/// HDE as this account's shell, in Explorer's place (experimental, v0.32): what Explorer does at
/// sign-in and while it runs, and Windows does not do itself. Tells Windows the shell is ready,
/// starts the startup programs once per sign-in, starts the system's tray icons
/// (<see cref="ShellServices"/>), sends new windows the taskbar's greeting (programs wait for it
/// before showing progress on their button), and takes the Windows-key shortcuts nobody owns
/// without Explorer (Win+D, Win+E, Win+R, Win+I, Win+P, Win+Shift+S; the docks take Win+number,
/// Win+T and Win+B). The host's ShellMode makes HDE the shell; this runs only when it is.
/// </summary>
internal static class ShellDuties
{
    private static readonly List<GlobalHotkey> Keys = new();
    private static WinEventProc? _proc;
    private static IntPtr _hook;
    private static bool _desktops;
    private static readonly HashSet<IntPtr> Greeted = new();
    private static uint _buttonCreated;

    /// <summary>Started as the shell: Explorer's sign-in duties, done once the modules run.</summary>
    public static void Start(Dispatcher ui)
    {
        SignalReady();
        StartupPrograms.StartOncePerSession();
        if (TrayService.ExplorerTray() == IntPtr.Zero)
        {
            ShellServices.Start();
            WindowsNotifications.Start(ui); // Windows still keeps them; showing them was Explorer's
            TaskSwitcher.Start(ui); // Alt+Tab with live pictures (Windows' own falls back to the old one)
            HdeDesktops.Start(); // Windows' virtual desktops are Explorer's
            DesktopWallpapers.Start(); // their pictures, and switching per screen if set
            Drives.Start(ui); // AutoPlay is Explorer's
            WallpaperSlideshow.Start(); // so is changing the wallpaper
            BrightnessOverlay.Start(); // and the brightness keys' overlay
            _desktops = true;
            HumaActions.Register(ShellPanels.PinCommand, () => Loc.Get("ShellDesktopPin"), () => KeyOverlay.ShowPinned(HdeDesktops.TogglePin(NativeMethods.GetForegroundWindow())));
            HumaActions.Register(ShellPanels.NotificationsCommand, () => Loc.Get("HumaNoteCenter"), NotificationCenter.Toggle);
        }
        HumaActions.Register(LanguageCommand, () => Loc.Get("ShellLanguageNext"), LanguageSwitcher.Next);
        Greet();
        TakeKeys();
    }

    /// <summary>The next keyboard language for the window in front (for a dock button, the magic wheel, a shortcut).</summary>
    public const string LanguageCommand = "huma.language.next";

    public static void Stop()
    {
        HumaActions.Unregister(ShellPanels.PinCommand);
        HumaActions.Unregister(ShellPanels.NotificationsCommand);
        HumaActions.Unregister(LanguageCommand);
        LanguageSwitcher.CloseNow();
        WindowsNotifications.Stop();
        TaskSwitcher.Stop();
        DesktopWallpapers.Stop(); // the wallpaper from before put back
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
        Key("Win+A", () => HumaActions.RunCommand(ShellPanels.QuickSettingsCommand), 0x5341); // the QuickSettings module's, if on
        Key("Win+Tab", TaskSwitcher.Overview, 0x5354);
        // The input language switcher: Explorer's (to Windows' own input switcher if it still takes the keys first).
        Key("Win+Space", () => LanguageSwitcher.Step(1), 0x5320);
        Key("Win+Shift+Space", () => LanguageSwitcher.Step(-1), 0x5321);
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
        Key("Win+R", () => { if (HumaActions.Offers("magicstart.search")) HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = "magicstart.search" }); }, 0x5352);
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
            if (ShellDuties.TaskbarWindow(hwnd) && !IsIconic(hwnd) && Process(hwnd) != Environment.ProcessId) list.Add(hwnd);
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
