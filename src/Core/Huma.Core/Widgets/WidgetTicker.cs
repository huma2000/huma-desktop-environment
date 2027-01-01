using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Huma.Core.Widgets;

/// <summary>
/// The one clock every widget updates by: a tick a second on the UI thread, only while some widget
/// is shown. Nothing ticks while a program runs full screen (a game, a video, a presentation), and in
/// battery saver widgets update once a minute (the clock's minutes stay right).
/// </summary>
public static class WidgetTicker
{
    private static readonly List<Action> Listeners = new();
    private static DispatcherTimer? _timer;
    private static bool _wasQuiet;

    /// <summary>Whether ticks are held back now (full screen); for tests and the settings page.</summary>
    public static bool Paused { get; private set; }

    /// <summary>Calls <paramref name="tick"/> on every tick while <paramref name="view"/> is shown (and once when it shows).</summary>
    public static void Follow(FrameworkElement view, Action tick)
    {
        void Changed(object? sender, DependencyPropertyChangedEventArgs e)
        {
            if (view.IsVisible) Add(tick);
            else Remove(tick);
        }
        view.IsVisibleChanged += Changed;
        if (view.IsVisible) Add(tick);
    }

    private static void Add(Action tick)
    {
        if (Listeners.Contains(tick)) return;
        Listeners.Add(tick);
        Safe(tick);
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) => Tick();
        }
        if (!_timer.IsEnabled) _timer.Start();
    }

    private static void Remove(Action tick)
    {
        Listeners.Remove(tick);
        if (Listeners.Count == 0) _timer?.Stop(); // nothing shown: nothing ticks
    }

    private static void Tick()
    {
        Paused = FullScreenNow();
        if (Paused)
        {
            _wasQuiet = true;
            return;
        }
        // Battery saver: once a minute (and right after a pause, to catch up). Told by the minute having
        // changed, not by the second being 0: the timer drifts, and now and then skips a second.
        var minute = DateTime.Now.Ticks / TimeSpan.TicksPerMinute;
        if (BatterySaverNow() && minute == _lastMinute && !_wasQuiet) return;
        _lastMinute = minute;
        _wasQuiet = false;
        foreach (var tick in Listeners.ToList()) Safe(tick);
    }

    /// <summary>The minute the widgets were last updated in.</summary>
    private static long _lastMinute;

    private static void Safe(Action tick)
    {
        try
        {
            tick();
        }
        catch (Exception ex)
        {
            Log.Error("A widget failed updating", ex);
        }
    }

    /// <summary>A program runs full screen: a game (Direct3D), a presentation, or anything covering the screen that asked for quiet.</summary>
    public static bool FullScreenNow() =>
        SHQueryUserNotificationState(out var state) == 0 && state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;

    /// <summary>Windows' battery saver (energy saver) is on.</summary>
    public static bool BatterySaverNow() => GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;

    private const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    [StructLayout(LayoutKind.Sequential)]
    internal struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] internal static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
}
