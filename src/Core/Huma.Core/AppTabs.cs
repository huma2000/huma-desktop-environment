using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Huma.Core;

/// <summary>
/// Other programs' windows with a Haiku tab instead of their title bar (experimental, a theme
/// setting): for windows whose title bar Windows draws, the caption is taken off from outside (the
/// window's style), and a tab of HUMA's, owned by the window (so it stays above it, minimizes and
/// goes with it), sits on its top left: dragged, it moves the window; its close box closes it, its
/// zoom box (or a double click) zooms it. Nothing is put into the other program. Zoomed, a window
/// has its own title bar back while it fills the screen. Windows that draw their own title bar,
/// run as administrator, stay on top, are tool windows, or full screen, are left alone (the tint
/// still colours theirs). Every change is written down first (<see cref="TitleBarRecord"/>), so a
/// watchdog puts the title bars back if HUMA ends without doing it.
/// </summary>
public static class AppTabs
{
    private const long WS_CAPTION = 0x00C00000, WS_CHILD = 0x40000000;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const uint EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018;

    /// <summary>Windows whose title bar is drawn by the program itself, or that aren't programs' windows.</summary>
    private static readonly HashSet<string> SkippedClasses = new(StringComparer.Ordinal)
    {
        "ApplicationFrameWindow", "Windows.UI.Core.CoreWindow", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "#32768",
    };

    private static readonly Dictionary<IntPtr, Tabbed> Tabs = new();
    private static readonly HashSet<IntPtr> Refused = new();
    private static readonly List<IntPtr> Hooks = new();
    private static WinEventProc? _proc;
    private static bool _exitHooked;
    private static HashSet<string> _except = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For live tests: only the window with this title gets a tab, so nobody else's windows change.</summary>
    private static readonly string? OnlyTitle = Environment.GetEnvironmentVariable("HUMA_TEST_TINT_ONLY");

    public static bool On { get; private set; }

    /// <summary>This window's caption is off for its tab now.</summary>
    internal static bool HasTab(IntPtr hwnd) => Tabs.TryGetValue(hwnd, out var t) && t.CaptionOff;

    /// <summary>Turns the tabs on (every window that can take one gets one, new ones as they open) or off (every title bar back).</summary>
    public static void Update(bool on)
    {
        if (on)
        {
            Start();
            EnumWindows((hwnd, _) =>
            {
                Consider(hwnd);
                return true;
            }, IntPtr.Zero);
            foreach (var tab in Tabs.Values) tab.Window?.Relayout(); // the theme's colours and font now
        }
        else Stop();
    }

    private static void Start()
    {
        if (On) return;
        On = true;
        _except = Exceptions.Load();
        _proc = OnEvent;
        AdminWindows.Started -= Retry;
        AdminWindows.Started += Retry;
        foreach (var (from, to) in new[]
                 {
                     (EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND), (EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND),
                     (EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE), (EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_NAMECHANGE),
                     (EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED),
                 })
        {
            var hook = SetWinEventHook(from, to, IntPtr.Zero, _proc, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);
            if (hook == IntPtr.Zero) Log.Error($"Following windows for their tabs (events {from:X}-{to:X}) isn't possible");
            else Hooks.Add(hook);
        }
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
        foreach (var hook in Hooks) UnhookWinEvent(hook);
        Hooks.Clear();
        foreach (var tab in Tabs.Values.ToList()) Release(tab);
        Tabs.Clear();
        Refused.Clear();
    }

    // ------------------------------------------------------------ which windows

    private static void Consider(IntPtr hwnd)
    {
        if (!On || Tabs.ContainsKey(hwnd) || Refused.Contains(hwnd) || !Eligible(hwnd)) return;
        var tab = new Tabbed(hwnd);
        Tabs[hwnd] = tab;
        if (!IsZoomed(hwnd) && !TakeCaption(tab))
        {
            Tabs.Remove(hwnd);
            Refused.Add(hwnd);
            return;
        }
        try
        {
            tab.Window = new AppTab(tab);
            Follow(tab);
        }
        catch (Exception ex)
        {
            Log.Error("A window's tab couldn't be made", ex);
            Release(tab);
            Tabs.Remove(hwnd);
            Refused.Add(hwnd);
        }
    }

    /// <summary>Another program's window with a title bar Windows draws, that a tab can take the place of.</summary>
    private static bool Eligible(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd) return false;
        if (TitleBarRecord.ProcessOf(hwnd) == Environment.ProcessId) return false; // HUMA's own have the decor's frames
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((style & WS_CAPTION) != WS_CAPTION || (style & WS_CHILD) != 0) return false;
        if ((ex & (WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE)) != 0) return false;
        if (Cloaked(hwnd) || SkippedClasses.Contains(TitleBarRecord.ClassOf(hwnd))) return false;
        var title = TitleOf(hwnd);
        if (title.Length == 0 || (OnlyTitle is not null && title != OnlyTitle)) return false;
        GetWindowRect(hwnd, out var rect);
        var dpi = Math.Max(96, GetDpiForWindow(hwnd));
        if (rect.Right - rect.Left < 120 * dpi / 96 || rect.Bottom - rect.Top < 60 * dpi / 96) return false;
        // Windows draws its title bar: the program's own area starts below it. (Programs that draw
        // their own title bar, as browsers do, have theirs start at the window's top.)
        var origin = new Point32();
        ClientToScreen(hwnd, ref origin);
        if (origin.Y - rect.Top < GetSystemMetricsForDpi(4 /* SM_CYCAPTION */, dpi) * 0.7) return false;
        if (FullScreen(hwnd, rect)) return false;
        if (ExeOf(hwnd) is { } exe && _except.Contains(exe)) return false;
        return true;
    }

    private static bool FullScreen(IntPtr hwnd, Rect32 rect)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return false;
        return rect.Left <= info.Monitor.Left && rect.Top <= info.Monitor.Top && rect.Right >= info.Monitor.Right && rect.Bottom >= info.Monitor.Bottom;
    }

    // ------------------------------------------------------------ the caption off and back

    /// <summary>Takes the window's caption off (written down first); false if Windows didn't let it (a window run as administrator).</summary>
    private static bool TakeCaption(Tabbed tab)
    {
        var hwnd = tab.Hwnd;
        TitleBarRecord.Add(hwnd, captionOff: true);
        if (AdminWindows.Handles(hwnd))
        {
            // Run as administrator: HDE's helper takes it off, in a moment (the style still has it till then).
            if (!AdminWindows.SetCaption(hwnd, on: false))
            {
                Forget(hwnd);
                return false;
            }
            tab.CaptionOff = true;
            tab.Settling = DateTime.UtcNow.AddSeconds(1);
            return true;
        }
        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        SetWindowLongPtr(hwnd, -16, new IntPtr(style & ~WS_CAPTION));
        if ((GetWindowLongPtr(hwnd, -16).ToInt64() & WS_CAPTION) != 0)
        {
            Forget(hwnd);
            return false;
        }
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020); // NOSIZE NOMOVE NOZORDER NOACTIVATE FRAMECHANGED
        tab.CaptionOff = true;
        return true;
    }

    private static void GiveCaption(Tabbed tab)
    {
        TitleBarRecord.ShowCaption(tab.Hwnd);
        tab.CaptionOff = false;
        Forget(tab.Hwnd);
    }

    /// <summary>The window's caption is on: the record keeps it only while it's tinted.</summary>
    private static void Forget(IntPtr hwnd)
    {
        TitleBarRecord.CaptionBack(hwnd);
        if (!TitleBarTint.IsTinted(hwnd)) TitleBarRecord.Remove(hwnd);
    }

    /// <summary>Its title bar back, its tab gone.</summary>
    private static void Release(Tabbed tab)
    {
        try
        {
            if (tab.CaptionOff && IsWindow(tab.Hwnd)) GiveCaption(tab);
            else Forget(tab.Hwnd);
        }
        catch (Exception ex)
        {
            Log.Error("A window's title bar couldn't be put back", ex);
        }
        tab.Window?.CloseQuietly();
        tab.Window = null;
    }

    /// <summary>"No tab for this app": its windows keep their title bars, from now on.</summary>
    internal static void Exclude(Tabbed tab)
    {
        if (ExeOf(tab.Hwnd) is { } exe)
        {
            _except.Add(exe);
            Exceptions.Save(_except);
        }
        foreach (var other in Tabs.Values.Where(t => ExeOf(t.Hwnd) is { } e && _except.Contains(e)).ToList())
        {
            Release(other);
            Tabs.Remove(other.Hwnd);
            Refused.Add(other.Hwnd);
        }
    }

    /// <summary>The apps left out ("No tab for this app").</summary>
    public static int ExceptionCount => Exceptions.Load().Count;

    /// <summary>Every app may have tabs again.</summary>
    public static void ClearExceptions()
    {
        _except.Clear();
        Exceptions.Save(_except);
        Refused.Clear();
        if (On) Update(true);
    }

    // ------------------------------------------------------------ following the windows

    private static void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != 0 /* OBJID_WINDOW */ || idChild != 0) return;
        try
        {
            if (type == EVENT_SYSTEM_FOREGROUND)
            {
                foreach (var tab in Tabs.Values) tab.Window?.Repaint(); // which tab is in front
                if (Tabs.TryGetValue(hwnd, out var front)) Follow(front); // its tab comes up with it
                else Consider(hwnd);
                return;
            }
            if (type == EVENT_OBJECT_DESTROY) Refused.Remove(hwnd); // its number may be a new window's later
            if (!Tabs.TryGetValue(hwnd, out var known))
            {
                if (type is EVENT_OBJECT_SHOW or EVENT_SYSTEM_MINIMIZEEND or EVENT_OBJECT_UNCLOAKED) Consider(hwnd);
                return;
            }
            switch (type)
            {
                case EVENT_OBJECT_DESTROY:
                    Gone(known);
                    break;
                case EVENT_OBJECT_NAMECHANGE:
                    known.Window?.Relayout();
                    Follow(known);
                    break;
                default:
                    Follow(known);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("A window's tab couldn't follow it", ex);
        }
    }

    /// <summary>The tab where the window is now, or hidden; the caption back while the window is zoomed.</summary>
    private static void Follow(Tabbed tab)
    {
        var hwnd = tab.Hwnd;
        if (!IsWindow(hwnd))
        {
            Gone(tab);
            return;
        }
        var zoomed = IsZoomed(hwnd);
        var captionOn = (GetWindowLongPtr(hwnd, -16).ToInt64() & WS_CAPTION) == WS_CAPTION;
        if (tab.CaptionOff && captionOn && !zoomed && DateTime.UtcNow >= tab.Settling)
        {
            // The program put its caption back itself: it wants it, so it keeps it.
            tab.CaptionOff = false;
            Forget(hwnd);
            tab.Window?.CloseQuietly();
            Tabs.Remove(hwnd);
            Refused.Add(hwnd);
            return;
        }
        if (zoomed && tab.CaptionOff) GiveCaption(tab);
        else if (!zoomed && !tab.CaptionOff && !TakeCaption(tab))
        {
            tab.Window?.CloseQuietly();
            Tabs.Remove(hwnd);
            Refused.Add(hwnd);
            return;
        }
        GetWindowRect(hwnd, out var rect);
        var shown = tab.CaptionOff && IsWindowVisible(hwnd) && !IsIconic(hwnd) && !Cloaked(hwnd) && !FullScreen(hwnd, rect);
        if (!shown)
        {
            tab.Window?.Hide();
            return;
        }
        var frame = new Rect32();
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out frame, Marshal.SizeOf<Rect32>()) != 0) frame = rect;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
        tab.Window?.PlaceAt(frame, info.Monitor.Top);
    }

    private static void Gone(Tabbed tab)
    {
        tab.Window?.CloseQuietly();
        tab.Window = null;
        Tabs.Remove(tab.Hwnd);
        TitleBarRecord.Remove(tab.Hwnd);
    }

    // ------------------------------------------------------------ what the tab does to its window

    // A window run as administrator: through HDE's helper for those (Windows lets nothing else do it).

    internal static void Move(IntPtr hwnd)
    {
        SetForegroundWindow(hwnd);
        ReleaseCapture();
        if (AdminWindows.Handles(hwnd)) AdminWindows.StartMove(hwnd);
        else PostMessage(hwnd, 0x0112 /* WM_SYSCOMMAND */, new IntPtr(0xF012) /* SC_MOVE | HTCAPTION */, IntPtr.Zero);
    }

    internal static void Close(IntPtr hwnd)
    {
        if (AdminWindows.Handles(hwnd)) AdminWindows.Close(hwnd, viaMenu: false);
        else PostMessage(hwnd, 0x0010 /* WM_CLOSE: SC_CLOSE needs a caption */, IntPtr.Zero, IntPtr.Zero);
    }

    internal static void Zoom(IntPtr hwnd) => Show(hwnd, IsZoomed(hwnd) ? 9 /* SW_RESTORE */ : 3 /* SW_MAXIMIZE */);

    internal static void Minimize(IntPtr hwnd) => Show(hwnd, 6 /* SW_MINIMIZE */);

    private static void Show(IntPtr hwnd, int command)
    {
        if (AdminWindows.Handles(hwnd)) AdminWindows.ShowWindow(hwnd, command);
        else ShowWindowAsync(hwnd, command);
    }

    /// <summary>HDE's helper for windows run as administrator started: those left alone get their tabs now.</summary>
    private static void Retry()
    {
        Refused.Clear();
        if (On) Update(true);
    }

    internal static bool InFront(IntPtr hwnd) => GetForegroundWindow() == hwnd;

    internal static string TitleOf(IntPtr hwnd)
    {
        var text = new StringBuilder(512);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    /// <summary>The window's program, as a file name ("notepad.exe").</summary>
    internal static string? ExeOf(IntPtr hwnd)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)TitleBarRecord.ProcessOf(hwnd));
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? Path.GetFileName(path.ToString()) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static bool Cloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    internal sealed class Tabbed(IntPtr hwnd)
    {
        public IntPtr Hwnd { get; } = hwnd;
        public bool CaptionOff { get; set; }

        /// <summary>Until then the caption may still show as on: the helper for windows run as administrator is taking it off.</summary>
        public DateTime Settling { get; set; }
        public AppTab? Window { get; set; }
    }

    /// <summary>The apps left out, by program file name (app-tabs.json).</summary>
    internal static class Exceptions
    {
        private static string FilePath => Path.Combine(HumaPaths.DataFolder, "app-tabs.json");

        public static HashSet<string> Load()
        {
            try
            {
                if (File.Exists(FilePath) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) is { } list)
                    return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Error("Reading the apps left without tabs failed", ex);
            }
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public static void Save(HashSet<string> except)
        {
            try
            {
                if (except.Count == 0)
                {
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    return;
                }
                Directory.CreateDirectory(HumaPaths.DataFolder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(except.Order(StringComparer.OrdinalIgnoreCase).ToList()));
            }
            catch (Exception ex)
            {
                Log.Error("Writing the apps left without tabs failed", ex);
            }
        }
    }

    // ------------------------------------------------------------ native

    [StructLayout(LayoutKind.Sequential)] internal struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point32 { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect32 Monitor, Work;
        public uint Flags;
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref Point32 point);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect32 value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}

/// <summary>
/// The tab on another program's window: Haiku's yellow tab with the window's title, its close box
/// on the left and zoom box on the right. Owned by that window, never taking the focus itself.
/// </summary>
internal sealed class AppTab : Window
{
    private readonly AppTabs.Tabbed _tab;
    private readonly Face _face;
    private readonly HaikuBox _close;
    private readonly HaikuBox _zoom;
    private bool _closing;

    public AppTab(AppTabs.Tabbed tab)
    {
        _tab = tab;
        Title = "HUMA tab";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Brushes.Transparent;
        _face = new Face(this);
        _close = new HaikuBox(zoom: false, () => TabColor, () => AppTabs.Close(tab.Hwnd), Loc.Get("HaikuClose"))
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        _zoom = new HaikuBox(zoom: true, () => TabColor, () => AppTabs.Zoom(tab.Hwnd), Loc.Get("HaikuZoom"))
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        };
        Content = new Grid { Children = { _face, _close, _zoom } };
        // Not owned by its window: a window owned by another program's attaches the two threads' input,
        // so a program that hung would freeze HDE's docks, Start and desktop with it. It's kept just above
        // its window instead (see PlaceAt), and hidden and closed with it by AppTabs' following.
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(hwnd, -20, new IntPtr(GetWindowLongPtr(hwnd, -20).ToInt64() | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */));
        };
        Closed += (_, _) => _closing = true;
        _face.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2) AppTabs.Zoom(tab.Hwnd);
            else AppTabs.Move(tab.Hwnd);
        };
        _face.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Menu().IsOpen = true;
        };
        Relayout();
    }

    internal Color TabColor => HaikuFrame.TabColorFor(AppTabs.InFront(_tab.Hwnd));

    private ContextMenu Menu()
    {
        var menu = new ContextMenu { PlacementTarget = _face };
        void Add(string text, Action run)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Add(Loc.Get("AppTabMinimize"), () => AppTabs.Minimize(_tab.Hwnd));
        Add(Loc.Get("HaikuZoom"), () => AppTabs.Zoom(_tab.Hwnd));
        Add(Loc.Get("HaikuClose"), () => AppTabs.Close(_tab.Hwnd));
        menu.Items.Add(new Separator());
        var exe = AppTabs.ExeOf(_tab.Hwnd);
        Add(exe is null ? Loc.Get("AppTabNoTab") : Loc.Format("AppTabNoTabFor", exe), () => AppTabs.Exclude(_tab));
        return menu;
    }

    // ------------------------------------------------------------ sizes (as HUMA's own Haiku tabs)

    private FormattedText _title = null!;
    private double _height, _offset, _button, _gap, _width, _line;

    /// <summary>Measured again: the title or the theme changed.</summary>
    public void Relayout()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var font = Theme.FontSize;
        _line = Math.Max(1, Math.Round(scale * font / ThemeSpec.DefaultFontSize)) / scale;
        var border = 5 * _line;
        _title = new FormattedText(AppTabs.TitleOf(_tab.Hwnd), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), font, Theme.Brush(ThemeColor.TitleTabText), scale)
        { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        _height = Math.Ceiling(_title.Height + border * 1.4);
        _offset = Math.Floor(font / 2.3);
        _button = _height - 2 * _offset + Math.Floor(font / 6);
        _gap = border * 1.6;
        _width = Math.Round(_offset + _button + _gap + _title.WidthIncludingTrailingWhitespace + _gap + _button + _offset);
        _close.Width = _close.Height = _zoom.Width = _zoom.Height = _button;
        _close.Margin = new Thickness(_offset, _offset, 0, 0);
        _zoom.Margin = new Thickness(0, _offset, _offset, 0);
        Repaint();
    }

    public void Repaint()
    {
        _face.InvalidateVisual();
        _close.InvalidateVisual();
        _zoom.InvalidateVisual();
    }

    /// <summary>On the window's top left, above it (or over it, when there's no room above it on its screen).</summary>
    public void PlaceAt(AppTabs.Rect32 frame, int screenTop)
    {
        if (_closing) return;
        var scale = Math.Max(96, GetDpiForWindow(_tab.Hwnd)) / 96.0;
        var frameWidth = (frame.Right - frame.Left) / scale;
        var width = Math.Min(_width, frameWidth);
        _title.MaxTextWidth = Math.Max(1, width - (_offset + _button + _gap) * 2);
        var w = (int)Math.Round(width * scale);
        var h = (int)Math.Round(_height * scale);
        var y = frame.Top - h >= screenTop ? frame.Top - h : frame.Top;
        if (!IsVisible) Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowPos(hwnd, Above(hwnd), frame.Left, y, w, h, 0x0010 | 0x0040 /* NOACTIVATE SHOWWINDOW */ | (Above(hwnd) == Keep ? 0x0004u /* NOZORDER */ : 0));
        Repaint();
    }

    private static readonly IntPtr Keep = new(-99);

    /// <summary>
    /// Where the tab goes in the windows' order: just above its window (after the one above that), or to
    /// the top of the ordinary windows; <see cref="Keep"/> if it's there already.
    /// </summary>
    private IntPtr Above(IntPtr tab)
    {
        var over = GetWindow(_tab.Hwnd, 3 /* GW_HWNDPREV */);
        if (over == tab) return Keep;
        if (over == IntPtr.Zero || (GetWindowLongPtr(over, -20).ToInt64() & 0x8 /* WS_EX_TOPMOST */) != 0) return IntPtr.Zero; // HWND_TOP: never made always-on-top itself
        return over;
    }

    public void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); }
        catch (InvalidOperationException) { } // already closing
    }

    private sealed class Face(AppTab tab) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            HaikuFrame.DrawTab(dc, w, h, tab._line, tab.TabColor);
            dc.DrawText(tab._title, new Point(tab._offset + tab._button + tab._gap, Math.Round((h - tab._title.Height) / 2 + tab._line / 2)));
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
}
