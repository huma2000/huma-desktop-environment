using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Desktops.Services;

/// <summary>
/// Apps that always open on one desktop (v0.35): each new window of such an app is sent to its
/// desktop as it appears, without switching there (Explorer's internal interface beside Explorer,
/// HDE's own desktops as the shell; the public way, which switches, when neither can). Windows open
/// when HDE starts (or when the first rule is made) are left where they are. Windows' events are
/// listened to only while there are rules: every program's windows showing is a lot of events.
/// </summary>
public static class AppDesktopRules
{
    private static readonly HashSet<IntPtr> Seen = new();
    private static IntPtr _hook;
    private static WinEventProc? _proc;
    private static Dispatcher? _ui;

    public static void Start(Dispatcher ui)
    {
        if (_ui is not null) return;
        _ui = ui;
        DesktopPlans.Changed += Follow;
        Follow();
    }

    public static void Stop()
    {
        if (_ui is null) return;
        DesktopPlans.Changed -= Follow;
        _ui = null;
        Unhook();
    }

    /// <summary>Listening while there are rules, not otherwise.</summary>
    private static void Follow()
    {
        var wanted = _ui is not null && DesktopPlans.Current.Rules.Count > 0;
        if (wanted == (_hook != IntPtr.Zero)) return;
        if (!wanted)
        {
            Unhook();
            return;
        }
        Seen.Clear();
        foreach (var hwnd in Huma.Core.Native.TaskSwitcher.Windows()) Seen.Add(hwnd);
        foreach (var hwnd in OpenWindows.Handles()) Seen.Add(hwnd);
        _proc ??= (_, type, hwnd, idObject, idChild, _, _) =>
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (type == 0x8001 /* EVENT_OBJECT_DESTROY */) Seen.Remove(hwnd);
            else Shown(hwnd);
        };
        _hook = SetWinEventHook(0x8001, 0x8002 /* EVENT_OBJECT_DESTROY, EVENT_OBJECT_SHOW */, IntPtr.Zero, _proc, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);
    }

    private static void Unhook()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        Seen.Clear();
    }

    /// <summary>The rule for an app, if it has one.</summary>
    public static AppDesktopRule? RuleFor(IReadOnlyList<AppDesktopRule> rules, string? appId, string? program) =>
        rules.FirstOrDefault(r => DesktopPlans.SameApp(r.AppId, r.Program, appId, program));

    private static void Shown(IntPtr hwnd)
    {
        var rules = DesktopPlans.Current.Rules;
        if (rules.Count == 0 || Seen.Contains(hwnd) || !Huma.Core.Native.TaskSwitcher.IsSwitchable(hwnd)) return;
        Seen.Add(hwnd);
        if (OpenWindows.Of(hwnd) is not { } window || window.ProcessId == Environment.ProcessId) return;
        if (RuleFor(rules, window.AppId, window.Program) is not { } rule) return;
        var desktops = VirtualDesktops.List();
        var index = DesktopPlans.Resolve(desktops, rule.DesktopId, rule.DesktopName);
        if (index < 0 || index == VirtualDesktopControl.CurrentIndex(desktops)) return;
        _ = SendLater(hwnd, index, desktops[index].Id);
    }

    /// <summary>Sent once Explorer knows the new window (it makes its view a moment later): tried a few times before the public way.</summary>
    private static async Task SendLater(IntPtr hwnd, int index, Guid desktop)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(250 + 250 * attempt);
            if (!IsWindow(hwnd)) return;
            if (Huma.Core.Native.HdeDesktops.Running)
            {
                Huma.Core.Native.HdeDesktops.SendTo(hwnd, index);
                return;
            }
            if (!ExplorerDesktops.Available) break;
            if (ExplorerDesktops.Move(hwnd, desktop)) return;
        }
        if (IsWindow(hwnd)) await VirtualDesktopControl.Send(hwnd, index);
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
}
