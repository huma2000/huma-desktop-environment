using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// HDE's Alt+Tab and Win+Tab (v0.34), for when there's no Explorer: without it Windows falls back to
/// its old Alt+Tab, and Task view is gone. Live pictures of the windows (DWM thumbnails), the most
/// recently used first.
/// - Alt+Tab: Tab (Shift+Tab back, or the arrows) moves along while Alt is held; letting go of Alt
///   brings the chosen window forward; Esc gives up.
/// - Win+Tab: the same view, staying open until a window is chosen (click, Enter) or Esc, with the
///   virtual desktops above it (v0.36): a click goes to one, a window's picture dragged onto one
///   sends the window there, and a new desktop is added from there too.
/// The keys come through a low-level keyboard hook on a thread of its own, and only while there's
/// no Explorer taskbar (otherwise Explorer's switcher is there).
/// </summary>
public static class TaskSwitcher
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private const int VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B,
        VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LMENU = 0xA4, VK_RMENU = 0xA5;
    private const ushort VK_DUMMY = 0xFF;

    private enum Mode { None, Alt, Sticky }

    private static Dispatcher? _ui;
    private static Thread? _thread;
    private static uint _threadId;
    private static IntPtr _hook;
    private static HookProc? _proc;
    private static volatile int _mode; // Mode, shared with the hook's thread
    private static SwitcherWindow? _window;

    /// <summary>Starts catching Alt+Tab (HDE as the shell); once.</summary>
    public static void Start(Dispatcher ui)
    {
        if (_thread is not null) return;
        _ui = ui;
        _proc = OnKey;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Error($"Alt+Tab can't be HDE's (error {Marshal.GetLastWin32Error()})");
            ready.Set();
            if (_hook == IntPtr.Zero) return;
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "HUMA Alt+Tab" };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    public static void Stop()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        _threadId = 0;
        _window?.Close();
        _window = null;
    }

    /// <summary>Win+Tab: every window, staying open until one is chosen or Esc.</summary>
    public static void Overview()
    {
        if (_window is not null)
        {
            Cancel();
            return;
        }
        _mode = (int)Mode.Sticky;
        Open(0, sticky: true);
    }

    private static IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
            var msg = (int)message;
            var down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            var up = msg is WM_KEYUP or WM_SYSKEYUP;
            if (key.vkCode != VK_DUMMY && (key.flags & 0x10 /* injected */) == 0 && Catch((int)key.vkCode, down, up)) return 1;
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    /// <summary>True: the key is the switcher's, kept from everyone else.</summary>
    private static bool Catch(int vk, bool down, bool up)
    {
        var mode = (Mode)_mode;
        if (mode == Mode.None)
        {
            if (!down || vk != VK_TAB || !Held(VK_MENU) || Held(VK_CONTROL) || Held(VK_LWIN) || Held(VK_RWIN)) return false;
            if (TrayService.ExplorerTray() != IntPtr.Zero) return false; // Explorer's own switcher is there
            _mode = (int)Mode.Alt;
            var back = Held(VK_SHIFT);
            _ui?.BeginInvoke(() => Open(back ? -1 : 1, sticky: false));
            return true;
        }
        if (mode == Mode.Alt && down && vk is not (VK_MENU or VK_LMENU or VK_RMENU) && !Held(VK_MENU))
        {
            // Alt was let go where the hook didn't see it (the screen locked, a secure desktop):
            // closed, and the key goes through, instead of keys being kept from everyone.
            Post(Cancel);
            return false;
        }
        switch (vk)
        {
            case VK_TAB:
                if (down) Post(() => _window?.Move(Held(VK_SHIFT) ? -1 : 1));
                return true;
            case VK_LEFT or VK_UP or VK_RIGHT or VK_DOWN:
                if (down) Post(() => _window?.Move(vk is VK_LEFT or VK_UP ? -1 : 1));
                return true;
            case VK_ESCAPE:
                if (down) Post(Cancel);
                return true;
            case VK_RETURN:
                if (down) Post(Commit);
                return true;
            case VK_MENU or VK_LMENU or VK_RMENU when up && mode == Mode.Alt:
                // Alt let go: the window chosen comes forward. A dummy key first, or the window in
                // front would take Alt's release as "open the menu bar".
                Dummy();
                Post(Commit);
                return false;
            default:
                return false;
        }
    }

    private static void Post(Action action) => _ui?.BeginInvoke(action);

    private static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void Open(int step, bool sticky)
    {
        var windows = Windows();
        if (windows.Count == 0 && !sticky) // Win+Tab opens on an empty desktop too: its desktops are there
        {
            _mode = (int)Mode.None;
            return;
        }
        _window?.Close();
        _window = new SwitcherWindow(windows, sticky);
        _window.Show();
        _window.Select(FirstChoice(windows.Count, step, sticky));
    }

    /// <summary>Alt+Tab starts on the window used before the one in front (Shift: the oldest); Win+Tab on the one in front.</summary>
    public static int FirstChoice(int count, int step, bool sticky) => count > 1 && !sticky ? (step > 0 ? 1 : count - 1) : 0;

    /// <summary>One along, round at either end.</summary>
    public static int Wrap(int index, int step, int count) => count <= 0 ? 0 : ((index + step) % count + count) % count;

    private static void Commit()
    {
        var chosen = _window?.Chosen;
        Cancel();
        if (chosen is { } hwnd) Bring(hwnd);
    }

    internal static void Choose(IntPtr hwnd)
    {
        Cancel();
        Bring(hwnd);
    }

    /// <summary>Win+Tab's desktops: goes to one, and shows the overview again there.</summary>
    internal static async void GoTo(int index)
    {
        Cancel();
        try { await VirtualDesktopControl.SwitchTo(index); }
        catch (Exception ex) { Log.Error("Going to a desktop from the overview failed", ex); }
        Reopen();
    }

    /// <summary>A window dragged onto a desktop in Win+Tab: sent there (not going with it), the overview shown again.</summary>
    internal static async void SendTo(IntPtr hwnd, int index)
    {
        Cancel();
        try { await VirtualDesktopControl.Send(hwnd, index); }
        catch (Exception ex) { Log.Error("Sending a window to a desktop from the overview failed", ex); }
        Reopen();
    }

    /// <summary>A new desktop, from Win+Tab (staying on this one, as Task view does).</summary>
    internal static void AddDesktop()
    {
        Cancel();
        VirtualDesktopControl.New();
        Reopen();
    }

    /// <summary>The overview again, once Windows (or HDE) has shown and hidden the windows.</summary>
    private static void Reopen() => _ui?.BeginInvoke(() =>
    {
        if (_window is not null) return;
        _mode = (int)Mode.Sticky;
        Open(0, sticky: true);
    }, DispatcherPriority.Background);

    private static void Cancel()
    {
        _mode = (int)Mode.None;
        _window?.Close();
        _window = null;
    }

    private static void Bring(IntPtr hwnd)
    {
        // Windows lets the program that got the last input bring a window forward: an empty mouse input makes it HDE.
        var input = new INPUT[1];
        SendInput(1, input, Marshal.SizeOf<INPUT>());
        WindowApps.Activate(hwnd);
    }

    /// <summary>The windows to switch between, the most recent first (Windows' order of windows, top to bottom).</summary>
    public static List<IntPtr> Windows()
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (IsSwitchable(hwnd)) found.Add(hwnd);
            return found.Count < 40;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>A window the taskbar would show: shown, not cloaked (other virtual desktops, suspended apps), top-level, not a tool window, with a title.</summary>
    internal static bool IsSwitchable(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || GetAncestor(hwnd, 2) != hwnd || GetWindowTextLength(hwnd) == 0) return false;
        var ex = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((ex & 0x80) != 0 || (ex & 0x08000000) != 0) return false; // tool, no-activate
        if ((ex & 0x40000) == 0 && GetWindow(hwnd, 4) != IntPtr.Zero) return false; // owned, not an app window
        if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid != Environment.ProcessId || IsHdeWindowShown(hwnd);
    }

    /// <summary>HDE's own windows count only if they're ordinary ones (its settings), not its panels.</summary>
    private static bool IsHdeWindowShown(IntPtr hwnd) => HwndSource.FromHwnd(hwnd)?.RootVisual is Window { ShowInTaskbar: true };

    private static void Dummy()
    {
        var inputs = new INPUT[2];
        inputs[0].type = inputs[1].type = 1;
        inputs[0].ki.wVk = inputs[1].ki.wVk = VK_DUMMY;
        inputs[1].ki.dwFlags = 0x2;
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>The tiles: each window's live picture, icon and title, the chosen one marked; centered on the main screen.</summary>
    private sealed class SwitcherWindow : Window
    {
        private const double TileWidth = 236, PictureWidth = 220, PictureHeight = 140;
        private readonly List<IntPtr> _windows;
        private readonly List<(Border Tile, Border Picture, WindowThumbnail? Thumbnail)> _tiles = new();
        private readonly List<(Border Button, int Index)> _desktops = new();
        private int _selected, _currentDesktop = -1;
        private (int Tile, Point From)? _press;
        private bool _dragging;

        public IntPtr? Chosen => _selected >= 0 && _selected < _windows.Count ? _windows[_selected] : null;

        public SwitcherWindow(List<IntPtr> windows, bool sticky)
        {
            _windows = windows;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            var area = SystemParameters.WorkArea;
            var perRow = Math.Max(1, Math.Min(windows.Count, (int)((area.Width * 0.9 - 32) / TileWidth)));
            var wrap = new WrapPanel { Width = perRow * TileWidth };
            var text = TryFindResource("Huma.MenuForeground") as Brush ?? Brushes.White;
            foreach (var hwnd in windows)
            {
                var picture = new Border { Width = PictureWidth, Height = PictureHeight };
                var icon = WindowApps.Icon(hwnd, null, null, 16, 1.0);
                var title = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                if (icon is not null) title.Children.Add(new Image { Source = icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0) });
                title.Children.Add(new TextBlock { Text = TitleOf(hwnd), Foreground = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var tile = new Border
                {
                    Width = TileWidth - 8, Margin = new Thickness(4), Padding = new Thickness(4), BorderThickness = new Thickness(2),
                    BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(Theme.Corners.Small + 2), Background = Brushes.Transparent,
                    Child = new StackPanel { Children = { title, picture } },
                };
                System.Windows.Automation.AutomationProperties.SetName(tile, TitleOf(hwnd));
                var index = _tiles.Count;
                tile.MouseLeftButtonDown += (_, e) =>
                {
                    // Chosen when the button comes up without moving; dragged onto a desktop, sent there.
                    e.Handled = true;
                    _press = (index, e.GetPosition(this));
                    CaptureMouse();
                };
                tile.MouseEnter += (_, _) => { if (sticky) Select(index); };
                wrap.Children.Add(tile);
                _tiles.Add((tile, picture, null));
            }
            var content = new StackPanel();
            if (sticky) content.Children.Add(DesktopStrip(text, wrap.Width));
            content.Children.Add(wrap);
            var panel = new Border { Padding = new Thickness(12), BorderThickness = new Thickness(1), Child = content };
            MouseMove += (_, e) => Drag(e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed);
            MouseLeftButtonUp += (_, e) => Drop(e.GetPosition(this));
            LostMouseCapture += (_, _) => EndDrag();
            panel.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
            panel.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
            panel.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
            Content = panel;

            SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                var style = GetWindowLongPtr(handle, -20).ToInt64();
                SetWindowLongPtr(handle, -20, new IntPtr(style | 0x08000000 | 0x80)); // never activated, not in Alt+Tab
            };
            Loaded += (_, _) =>
            {
                Left = area.Left + (area.Width - ActualWidth) / 2;
                Top = area.Top + (area.Height - ActualHeight) / 2;
                Dispatcher.BeginInvoke(ShowPictures, DispatcherPriority.Loaded);
            };
            Closed += (_, _) =>
            {
                foreach (var (_, _, thumbnail) in _tiles) thumbnail?.Dispose();
            };
        }

        /// <summary>Each window's picture drawn by Windows into its box, at its proportions (physical pixels).</summary>
        private void ShowPictures()
        {
            var handle = new WindowInteropHelper(this).Handle;
            var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            for (var i = 0; i < _tiles.Count; i++)
            {
                var (tile, picture, _) = _tiles[i];
                var thumbnail = new WindowThumbnail(handle, _windows[i]);
                if (!thumbnail.IsValid)
                {
                    thumbnail.Dispose();
                    continue;
                }
                var (width, height) = thumbnail.SourceSize();
                if (width <= 0 || height <= 0) (width, height) = (16, 10);
                var fit = Math.Min(PictureWidth / width, PictureHeight / height);
                var w = width * fit;
                var h = height * fit;
                var origin = picture.TransformToAncestor(this).Transform(new Point((PictureWidth - w) / 2, (PictureHeight - h) / 2));
                thumbnail.Show(new RECT
                {
                    Left = (int)Math.Round(origin.X * scale), Top = (int)Math.Round(origin.Y * scale),
                    Right = (int)Math.Round((origin.X + w) * scale), Bottom = (int)Math.Round((origin.Y + h) * scale),
                });
                _tiles[i] = (tile, picture, thumbnail);
            }
        }

        /// <summary>The desktops, above the windows: each a button (the current one marked), and one for a new desktop.</summary>
        private UIElement DesktopStrip(Brush text, double width)
        {
            var strip = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), MaxWidth = Math.Max(width, 480) };
            List<VirtualDesktops.Desktop> desktops;
            try { desktops = VirtualDesktops.List(); }
            catch (Exception ex)
            {
                Log.Error("The overview can't list the desktops", ex);
                return strip;
            }
            _currentDesktop = VirtualDesktopControl.CurrentIndex(desktops);
            var accent = TryFindResource("Huma.Accent") as Brush ?? Brushes.DodgerBlue;
            for (var i = 0; i < desktops.Count; i++)
            {
                var index = i;
                var name = string.IsNullOrWhiteSpace(desktops[i].Name) ? Loc.Format("HumaVirtualDesktopNumber", i + 1) : desktops[i].Name;
                var button = StripButton(name, text, i == _currentDesktop ? accent : Brushes.Transparent);
                button.ToolTip = Loc.Get("HumaOverviewDesktopHint");
                button.MouseLeftButtonUp += (_, e) =>
                {
                    if (_dragging) return;
                    e.Handled = true;
                    if (index != _currentDesktop) TaskSwitcher.GoTo(index);
                };
                strip.Children.Add(button);
                _desktops.Add((button, index));
            }
            var add = StripButton("+  " + Loc.Get("HumaOverviewNewDesktop"), text, Brushes.Transparent);
            add.MouseLeftButtonUp += (_, e) =>
            {
                if (_dragging) return;
                e.Handled = true;
                TaskSwitcher.AddDesktop();
            };
            strip.Children.Add(add);
            return strip;
        }

        private Border StripButton(string label, Brush text, Brush border)
        {
            var button = new Border
            {
                Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8), BorderThickness = new Thickness(2), BorderBrush = border,
                CornerRadius = new CornerRadius(Theme.Corners.Small + 2), Background = Brushes.Transparent, MinWidth = 96,
                Child = new TextBlock { Text = label, Foreground = text, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 },
            };
            var hover = TryFindResource("Huma.MenuHighlight") as Brush ?? Brushes.DimGray;
            button.MouseEnter += (_, _) => button.Background = hover;
            button.MouseLeave += (_, _) => { if (!_dragging) button.Background = Brushes.Transparent; };
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            return button;
        }

        /// <summary>A window's picture being dragged: past a few pixels it's a drag, and the desktop under the pointer lights up.</summary>
        private void Drag(Point at, bool pressed)
        {
            if (_press is not { } press) return;
            if (!pressed)
            {
                EndDrag();
                return;
            }
            if (!_dragging && (Math.Abs(at.X - press.From.X) > 6 || Math.Abs(at.Y - press.From.Y) > 6) && _desktops.Count > 1)
            {
                _dragging = true;
                _tiles[press.Tile].Tile.Opacity = 0.5;
            }
            if (!_dragging) return;
            var hover = TryFindResource("Huma.MenuHighlight") as Brush ?? Brushes.DimGray;
            var target = DesktopAt(at);
            foreach (var (button, index) in _desktops) button.Background = index == target && index != _currentDesktop ? hover : Brushes.Transparent;
        }

        private new void Drop(Point at)
        {
            if (_press is not { } press) return;
            var dragging = _dragging;
            EndDrag();
            if (!dragging)
            {
                if (press.Tile < _windows.Count) TaskSwitcher.Choose(_windows[press.Tile]);
                return;
            }
            if (DesktopAt(at) is { } target && target != _currentDesktop && press.Tile < _windows.Count) TaskSwitcher.SendTo(_windows[press.Tile], target);
        }

        private void EndDrag()
        {
            if (_press is { } press && press.Tile < _tiles.Count) _tiles[press.Tile].Tile.Opacity = 1;
            _press = null;
            _dragging = false;
            foreach (var (button, _) in _desktops) button.Background = Brushes.Transparent;
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        /// <summary>The desktop whose button is at this point of the window, if any.</summary>
        private int? DesktopAt(Point at)
        {
            foreach (var (button, index) in _desktops)
                if (button.IsVisible && button.TransformToAncestor(this).TransformBounds(new Rect(button.RenderSize)).Contains(at)) return index;
            return null;
        }

        public void Move(int step) => Select(Wrap(_selected, step, _tiles.Count));

        public void Select(int index)
        {
            if (_tiles.Count == 0) return;
            _selected = Math.Clamp(index, 0, _tiles.Count - 1);
            var accent = TryFindResource("Huma.Accent") as Brush ?? Brushes.DodgerBlue;
            var hover = TryFindResource("Huma.MenuHighlight") as Brush ?? Brushes.DimGray;
            for (var i = 0; i < _tiles.Count; i++)
            {
                _tiles[i].Tile.BorderBrush = i == _selected ? accent : Brushes.Transparent;
                _tiles[i].Tile.Background = i == _selected ? hover : Brushes.Transparent;
            }
        }

        private static string TitleOf(IntPtr hwnd)
        {
            var length = GetWindowTextLength(hwnd);
            var text = new System.Text.StringBuilder(length + 1);
            GetWindowText(hwnd, text, text.Capacity);
            return text.ToString();
        }
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public KEYBDINPUT ki;
        [FieldOffset(8)] private MOUSEINPUT_SPACE _mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT_SPACE
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
