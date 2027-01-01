using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MagicDesktops.Services;

/// <summary>
/// Window rules (v0.36; in v0.35 only "this app opens on that desktop"), as Plasma's: each new window
/// of an app with a rule is put where the rule says as it appears: its screen, place and size,
/// maximized or minimized, kept on top, on every desktop (HDE's own desktops), and sent to its
/// desktop without switching there (Explorer's internal interface beside Explorer, HDE's own desktops
/// as the shell; the public way, which switches, when neither can). Windows open when HDE starts (or
/// when the first rule is made) are left alone, unless a rule is applied to them on purpose. Windows'
/// events are listened to only while there are rules: every program's windows showing is a lot of events.
/// </summary>
public static class WindowRules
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
    public static WindowRule? RuleFor(IReadOnlyList<WindowRule> rules, string? appId, string? program) =>
        rules.FirstOrDefault(r => DesktopPlans.SameApp(r.AppId, r.Program, appId, program));

    /// <summary>Whether a rule does anything at all.</summary>
    public static bool DoesSomething(WindowRule rule) =>
        rule.HasDesktop || rule.Frame is not null || rule.State is not null || rule.OnTop || rule.EveryDesktop;

    private static void Shown(IntPtr hwnd)
    {
        var rules = DesktopPlans.Current.Rules;
        if (rules.Count == 0 || Seen.Contains(hwnd) || !Huma.Core.Native.TaskSwitcher.IsSwitchable(hwnd)) return;
        Seen.Add(hwnd);
        if (OpenWindows.Of(hwnd) is not { } window || window.ProcessId == Environment.ProcessId) return;
        if (RuleFor(rules, window.AppId, window.Program) is not { } rule || !DoesSomething(rule)) return;
        _ = ApplyLater(hwnd, rule);
    }

    /// <summary>The rule applied to the app's windows open now ("Apply now" on the Magic desktops page); how many it found.</summary>
    public static int ApplyNow(WindowRule rule)
    {
        var windows = OpenWindows.All().Where(w => w.ProcessId != Environment.ProcessId && DesktopPlans.SameApp(rule.AppId, rule.Program, w.AppId, w.Program)).ToList();
        foreach (var window in windows) _ = Apply(window.Handle, rule, settle: false);
        return windows.Count;
    }

    /// <summary>A new window: given a moment to finish showing (many programs move their window just after), then put in place.</summary>
    private static async Task ApplyLater(IntPtr hwnd, WindowRule rule)
    {
        await Task.Delay(300);
        if (IsWindow(hwnd)) await Apply(hwnd, rule, settle: true);
    }

    private static async Task Apply(IntPtr hwnd, WindowRule rule, bool settle)
    {
        try
        {
            if (rule.Frame is { } frame)
            {
                var to = Placement(rule, frame, OpenWindows.Screens());
                Huma.Core.Native.WindowApps.RestoreNow(hwnd); // before it's placed: a restore handled later would undo the place
                Place(hwnd, to);
                if (settle)
                {
                    // Some programs put back their own place once more; put again if it moved.
                    await Task.Delay(700);
                    if (!IsWindow(hwnd)) return;
                    var now = Huma.Core.Native.WindowFrames.Frame(hwnd);
                    if (Math.Abs(now.Left - to.Left) > 2 || Math.Abs(now.Top - to.Top) > 2 || Math.Abs(now.Right - to.Right) > 2 || Math.Abs(now.Bottom - to.Bottom) > 2)
                        Place(hwnd, to);
                }
            }
            switch (rule.State)
            {
                case SetWindowState.Maximized: Huma.Core.Native.WindowApps.Maximize(hwnd); break;
                case SetWindowState.Minimized: Huma.Core.Native.WindowApps.Minimize(hwnd); break;
                case SetWindowState.Normal when rule.Frame is null: Huma.Core.Native.WindowApps.Restore(hwnd); break;
            }
            if (rule.OnTop) SetWindowPos(hwnd, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE | NOMOVE | NOACTIVATE */);
            if (rule.EveryDesktop && OwnDesktops.Running)
            {
                OwnDesktops.Pin(hwnd);
                return; // on every desktop: no desktop of its own
            }
            if (rule.HasDesktop) await SendToDesktop(hwnd, rule);
        }
        catch (Exception ex)
        {
            Log.Error($"A window rule for {rule.Title} failed", ex);
        }
    }

    /// <summary>Where the rule puts a window now: on its screen if it's there (in proportion if its work area changed), else on the main screen.</summary>
    public static ScreenRect Placement(WindowRule rule, ScreenRect frame, IReadOnlyList<(string Device, ScreenRect Work, bool Main)> screens)
    {
        if (screens.Count == 0) return frame;
        var screen = screens.FirstOrDefault(s => string.Equals(s.Device, rule.Screen, StringComparison.OrdinalIgnoreCase));
        if (screen.Device is null) screen = screens.FirstOrDefault(s => s.Main) is { Device: not null } main ? main : screens[0];
        var work = rule.ScreenWork.Width > 0 ? rule.ScreenWork : screen.Work;
        return OpenWindows.Map(frame, work, screen.Work);
    }

    private static void Place(IntPtr hwnd, ScreenRect to) =>
        Huma.Core.Native.WindowFrames.Place(hwnd, new Huma.Core.Native.WindowFrames.RECT { Left = to.Left, Top = to.Top, Right = to.Right, Bottom = to.Bottom });

    /// <summary>Sent once Explorer knows the new window (it makes its view a moment later): tried a few times before the public way.</summary>
    private static async Task SendToDesktop(IntPtr hwnd, WindowRule rule)
    {
        var desktops = VirtualDesktops.List();
        var index = DesktopPlans.Resolve(desktops, rule.DesktopId, rule.DesktopName);
        if (index < 0 || VirtualDesktopControl.DesktopOf(hwnd) == desktops[index].Id) return;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (attempt > 0) await Task.Delay(250 * attempt);
            if (!IsWindow(hwnd)) return;
            if (OwnDesktops.Running)
            {
                OwnDesktops.SendTo(hwnd, index);
                return;
            }
            if (!ExplorerDesktops.Available) break;
            if (ExplorerDesktops.Move(hwnd, desktops[index].Id)) return;
        }
        if (IsWindow(hwnd)) await VirtualDesktopControl.Send(hwnd, index);
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
