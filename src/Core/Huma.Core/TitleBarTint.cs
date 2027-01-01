using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Huma.Core;

/// <summary>
/// Other apps' title bars in the theme's tab colours, when the theme asks for it: the window in
/// front in the tab colour (BeOS's yellow), the others in light grey, square corners. Only what
/// Windows offers every app's frame (its caption, text and border colours and corner rounding),
/// set from outside: nothing is put into other programs. Everything goes back to Windows' own when
/// this is turned off or HUMA ends.
/// </summary>
public static class TitleBarTint
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35, DWMWA_TEXT_COLOR = 36;
    private const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, WINEVENT_OUTOFCONTEXT = 0;
    private const int OBJID_WINDOW = 0;

    private static readonly HashSet<IntPtr> Tinted = new();
    private static readonly List<IntPtr> Hooks = new();
    private static WinEventProc? _proc;
    private static IntPtr _front;
    private static bool _exitHooked;

    /// <summary>For live tests: only the window with this title is tinted, so nobody else's windows change.</summary>
    private static readonly string? OnlyTitle = Environment.GetEnvironmentVariable("HUMA_TEST_TINT_ONLY");

    public static bool On { get; private set; }

    /// <summary>This window's title bar is tinted now.</summary>
    internal static bool IsTinted(IntPtr hwnd) => Tinted.Contains(hwnd);

    /// <summary>Turns the tint on (and repaints it in the theme's colours now) or off (everything back to Windows').</summary>
    public static void Update(bool on)
    {
        if (on)
        {
            Start();
            PaintAll();
        }
        else Stop();
    }

    private static void Start()
    {
        if (On) return;
        On = true;
        _proc = OnEvent;
        foreach (var type in new[] { EVENT_SYSTEM_FOREGROUND, EVENT_OBJECT_DESTROY, EVENT_OBJECT_SHOW })
        {
            var hook = SetWinEventHook(type, type, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
            if (hook == IntPtr.Zero) Log.Error("Following windows for their title bars isn't possible");
            else Hooks.Add(hook);
        }
        Watch(true);
        if (!_exitHooked && Application.Current is { } app)
        {
            _exitHooked = true;
            app.Exit += (_, _) => Stop();
        }
    }

    private static void Stop()
    {
        if (!On) return;
        On = false;
        Watch(false);
        foreach (var hook in Hooks) UnhookWinEvent(hook);
        Hooks.Clear();
        foreach (var hwnd in Tinted)
        {
            if (IsWindow(hwnd)) TitleBarRecord.ResetColours(hwnd);
            if (!AppTabs.HasTab(hwnd)) TitleBarRecord.Remove(hwnd);
        }
        Tinted.Clear();
    }

    private static void PaintAll()
    {
        foreach (var gone in Tinted.Where(h => !IsWindow(h)).ToList())
        {
            Tinted.Remove(gone);
            TitleBarRecord.Remove(gone);
        }
        _front = GetForegroundWindow();
        // Every window repainted (in the theme's colours now): the one in front tinted as such.
        EnumWindows((hwnd, _) =>
        {
            Paint(hwnd, hwnd == _front);
            return true;
        }, IntPtr.Zero);
    }

    private static void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;
        try
        {
            if (type == EVENT_OBJECT_DESTROY)
            {
                // Forgotten once it's gone, here and in the record: its number may be a new window's later.
                if (Tinted.Remove(hwnd)) TitleBarRecord.Remove(hwnd);
            }
            else if (type == EVENT_SYSTEM_FOREGROUND)
            {
                // The event can name another window than the one Windows has in front by the time it
                // arrives (and the other way round): what Windows says now is what counts.
                Sync();
            }
            // A window often comes to the front before it shows (when it can't be tinted yet): it's still the one in front.
            else if (GetAncestor(hwnd, 2 /* GA_ROOT */) == hwnd) Paint(hwnd, hwnd == _front || hwnd == GetForegroundWindow());
        }
        catch (Exception ex)
        {
            Log.Error("A title bar couldn't be tinted", ex);
        }
    }

    /// <summary>The window in front in the tab colour, the one before it grey again.</summary>
    private static void Sync()
    {
        if (!On) return;
        var now = GetForegroundWindow();
        if (now == IntPtr.Zero) return;
        if (now == _front) return;
        if (_front != IntPtr.Zero) Paint(_front, active: false);
        _front = now;
        Paint(now, active: true);
    }

    /// <summary>
    /// Windows doesn't always tell when another window comes to the front (a click can make one
    /// active with no event to show for it): asked twice a second too, which is cheap.
    /// </summary>
    private static System.Windows.Threading.DispatcherTimer? _watch;

    private static void Watch(bool on)
    {
        if (on)
        {
            _watch ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(500), System.Windows.Threading.DispatcherPriority.Background, (_, _) => Sync(), System.Windows.Threading.Dispatcher.CurrentDispatcher);
            _watch.Start();
        }
        else _watch?.Stop();
    }

    /// <summary>The colours of one title bar: the front window's in the tab colour, the others' light grey.</summary>
    internal static (Color Caption, Color Text, Color Border) Colours(bool active)
    {
        var panel = Theme.Color(ThemeColor.Menu);
        return active
            ? (Theme.Color(ThemeColor.TitleTab), Theme.Color(ThemeColor.TitleTabText), Theme.Tint(panel, Theme.Darken3))
            : (Theme.Tint(panel, Theme.Lighten1), Theme.Tint(panel, Theme.Darken4), Theme.Tint(panel, Theme.Darken2));
    }

    /// <summary>A colour as Windows takes one here: 0x00BBGGRR.</summary>
    internal static uint ColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

    private static void Paint(IntPtr hwnd, bool active)
    {
        if (!Eligible(hwnd)) return;
        var (caption, text, border) = Colours(active);
        var c = ColorRef(caption);
        var t = ColorRef(text);
        var b = ColorRef(border);
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref c, sizeof(uint));
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref t, sizeof(uint));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref b, sizeof(uint));
        var square = 1u; // DWMWCP_DONOTROUND
        if (Tinted.Add(hwnd)) TitleBarRecord.Add(hwnd, captionOff: false); // written down once, before HUMA could end with it tinted
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref square, sizeof(uint));
    }

    /// <summary>Another program's visible top-level window with a title bar of Windows'.</summary>
    private static bool Eligible(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || GetAncestor(hwnd, 2) != hwnd) return false;
        const long WS_CAPTION = 0x00C00000;
        if ((GetWindowLongPtr(hwnd, -16).ToInt64() & WS_CAPTION) != WS_CAPTION) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return false; // HUMA's own windows have the decor's frames
        if (OnlyTitle is not null)
        {
            var title = new StringBuilder(256);
            GetWindowText(hwnd, title, title.Capacity);
            if (title.ToString() != OnlyTitle) return false;
        }
        return true;
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);
}
