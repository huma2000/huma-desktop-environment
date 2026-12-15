using System.Runtime.InteropServices;
using static Huma.Core.Native.NativeMethods;

namespace Gestures.Services;

/// <summary>
/// What gestures usually do, offered as commands to every action (a gesture, a dock button, the
/// radial menu): the overview, show desktop, the desktop beside, the window used before, and
/// minimizing or maximizing the window in front. Beside Explorer they press Windows' own keys; as
/// the shell they reach HDE's overview and desktops.
/// </summary>
internal static class GestureCommands
{
    public const string Prefix = "gestures.";
    public const string Overview = "gestures.overview", ShowDesktop = "gestures.showdesktop",
        NextDesktop = "gestures.desktop.next", PreviousDesktop = "gestures.desktop.previous",
        LastWindow = "gestures.window.last", Minimize = "gestures.window.minimize", Maximize = "gestures.window.maximize";

    public static void Register()
    {
        HumaActions.Register(Overview, () => Loc.Get("GesturesCmdOverview"), VirtualDesktopControl.TaskView);
        // Win+D: Explorer's beside it, HDE's own (a hotkey of the Shell module) as the shell.
        HumaActions.Register(ShowDesktop, () => Loc.Get("GesturesCmdShowDesktop"), () => HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = "Win+D" }));
        HumaActions.Register(NextDesktop, () => Loc.Get("GesturesCmdNextDesktop"), () => _ = VirtualDesktopControl.Switch(1));
        HumaActions.Register(PreviousDesktop, () => Loc.Get("GesturesCmdPreviousDesktop"), () => _ = VirtualDesktopControl.Switch(-1));
        HumaActions.Register(LastWindow, () => Loc.Get("GesturesCmdLastWindow"), SwitchToLast);
        HumaActions.Register(Minimize, () => Loc.Get("GesturesCmdMinimize"), () => Show(GetForegroundWindow(), 6 /* SW_MINIMIZE */));
        HumaActions.Register(Maximize, () => Loc.Get("GesturesCmdMaximize"), () =>
        {
            var hwnd = GetForegroundWindow();
            Show(hwnd, IsZoomed(hwnd) ? 9 /* SW_RESTORE */ : 3 /* SW_MAXIMIZE */);
        });
    }

    public static void Unregister() => HumaActions.Unregister(Prefix);

    /// <summary>A window of another program the user works with (the taskbar would show it), not the desktop.</summary>
    private static bool Usable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || GetAncestor(hwnd, GA_ROOT) != hwnd) return false;
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0 || (ex & 0x08000000 /* WS_EX_NOACTIVATE */) != 0) return false;
        if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        return (ex & 0x40000 /* WS_EX_APPWINDOW */) != 0 || GetWindow(hwnd, 4 /* GW_OWNER */) == IntPtr.Zero;
    }

    private static void Show(IntPtr hwnd, int how)
    {
        if (Usable(hwnd)) ShowWindowAsync(hwnd, how);
    }

    /// <summary>The window used before the one in front (the next one down in the windows' order), brought forward.</summary>
    private static void SwitchToLast()
    {
        var front = GetForegroundWindow();
        IntPtr next = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (hwnd == front || !Usable(hwnd) || OwnDesktops.IsAway(hwnd)) return true;
            next = hwnd;
            return false;
        }, IntPtr.Zero);
        if (next == IntPtr.Zero) return;
        WindowApps.Activate(next);
    }

    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int how);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
