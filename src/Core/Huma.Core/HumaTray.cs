using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Huma.Core.Native;
using Drawing = System.Drawing;

namespace Huma.Core;

/// <summary>
/// HUMA's icon in the notification area, whatever modules are on: its menu has each module's
/// section (Gardens' gardens, pages, snapshots…), then HUMA's own (settings, start with Windows,
/// exit). The Windows tray API is used directly, with a themed WPF menu, so WinForms isn't loaded
/// for it. Made by the host before the modules start, so they can add to it and show notifications.
/// </summary>
public static class HumaTray
{
    private sealed record Section(string Id, int Order, Action<ItemsControl> Fill);

    private static readonly List<Section> Sections = new();
    private static Icon? _icon;

    /// <summary>
    /// Adds a module's part of the menu, filled each time the menu opens (so it shows the current
    /// state); sections go in <paramref name="order"/>, separated. Adding an id again replaces it.
    /// </summary>
    public static void AddSection(string id, int order, Action<ItemsControl> fill)
    {
        RemoveSection(id);
        Sections.Add(new Section(id, order, fill));
    }

    public static void RemoveSection(string id) => Sections.RemoveAll(s => s.Id == id);

    /// <summary>The host's: shows the icon.</summary>
    public static void Start()
    {
        try { _icon ??= new Icon(); }
        catch (Exception ex) { Log.Error("The tray icon couldn't be made", ex); }
    }

    /// <summary>The host's: takes the icon away.</summary>
    public static void Stop()
    {
        _icon?.Dispose();
        _icon = null;
        Sections.Clear();
    }

    /// <summary>A short notification from the icon; <paramref name="onClick"/>: what clicking it does.</summary>
    public static void ShowBalloon(string text, Action? onClick = null)
    {
        _balloonClick = onClick;
        _icon?.ShowBalloon(text);
    }

    private static Action? _balloonClick;

    /// <summary>A menu entry (the menus' usual look), with its shortcut shown on the right.</summary>
    public static MenuItem Add(ItemsControl parent, string header, Action action, bool isChecked = false, string? shortcut = null)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked, InputGestureText = shortcut ?? "" };
        item.Click += (_, _) => action();
        parent.Items.Add(item);
        return item;
    }

    /// <summary>A submenu.</summary>
    public static MenuItem Sub(ItemsControl parent, string header)
    {
        var item = new MenuItem { Header = header };
        parent.Items.Add(item);
        return item;
    }

    private static ContextMenu Build()
    {
        var menu = new ContextMenu();
        foreach (var section in Sections.OrderBy(s => s.Order).ToList())
        {
            var before = menu.Items.Count;
            try { section.Fill(menu); }
            catch (Exception ex) { Log.Error($"The tray menu's {section.Id} part failed", ex); }
            if (menu.Items.Count > before) menu.Items.Add(new Separator());
        }
        Add(menu, Loc.Get("HumaTraySettings"), () => HumaSettings.Open());
        Add(menu, Loc.Get("HumaTrayStartWithWindows"), () => StartupRegistration.Set(!StartupRegistration.IsEnabled), isChecked: StartupRegistration.IsEnabled);
        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("HumaTrayExit"), () => Application.Current.Shutdown());
        return menu;
    }

    /// <summary>The icon itself: a hidden window for its messages, added again when Explorer restarts.</summary>
    private sealed class Icon : IDisposable
    {
        private const int WM_APP_TRAY = 0x8000 + 10; // WM_APP + 10
        private const int WM_CONTEXTMENU = 0x007B, WM_LBUTTONDBLCLK = 0x0203, NIN_BALLOONTIMEOUT = 0x0404, NIN_BALLOONUSERCLICK = 0x0405;
        private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
        private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
        private const uint NOTIFYICON_VERSION_4 = 4, NIIF_INFO = 0x1;

        private readonly HwndSource _window;
        private readonly IntPtr _icon;
        private readonly uint _taskbarCreated;
        private ContextMenu? _menu;

        public Icon()
        {
            _icon = CreateIcon();
            _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
            // A hidden top-level window: message-only windows don't get the "TaskbarCreated" broadcast
            // Explorer sends when it restarts, which is when the icon must be added again.
            _window = new HwndSource(new HwndSourceParameters("HUMA tray")
            {
                WindowStyle = unchecked((int)NativeMethods.WS_POPUP),
                ExtendedWindowStyle = (int)NativeMethods.WS_EX_TOOLWINDOW,
                Width = 0,
                Height = 0,
            });
            _window.AddHook(WndProc);
            _hwnd = _window.Handle; // for the thread that adds the icon
            // Not on the way of HDE's start: Windows waits on Explorer's taskbar to add an icon, which at
            // sign-in may be busy (in the Sandbox, 425 ms and then a failure).
            _adding = Task.Run(AddIcon);
        }

        private readonly object _gate = new();
        private readonly IntPtr _hwnd;
        private Task? _adding;
        private bool _disposed;

        /// <summary>
        /// The icon in the notification area, tried a few times while the taskbar doesn't answer (its own
        /// "TaskbarCreated" adds it again whenever Explorer starts). Any thread.
        /// </summary>
        private void AddIcon()
        {
            for (var tries = 1; ; tries++)
            {
                lock (_gate)
                {
                    if (_disposed) return;
                    var data = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
                    // A try that timed out may still have added it: then it's there to be changed.
                    if (Shell_NotifyIcon(NIM_ADD, ref data) || Shell_NotifyIcon(NIM_MODIFY, ref data))
                    {
                        data.uVersion = NOTIFYICON_VERSION_4; // right-click arrives as WM_CONTEXTMENU, with the click position
                        Shell_NotifyIcon(NIM_SETVERSION, ref data);
                        return;
                    }
                }
                if (tries == 5)
                {
                    Log.Error("Adding the tray icon failed (the taskbar didn't answer).");
                    return;
                }
                Thread.Sleep(2000);
            }
        }

        private NOTIFYICONDATA NewData(uint flags) => new()
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = flags,
            uCallbackMessage = WM_APP_TRAY,
            hIcon = _icon,
            szTip = "HUMA Desktop Environment",
            szInfo = "",
            szInfoTitle = "",
        };

        public void ShowBalloon(string text)
        {
            _adding?.Wait(TimeSpan.FromSeconds(1)); // after the icon, if it's being added
            var data = NewData(NIF_INFO);
            data.szInfo = text.Length > 255 ? text[..255] : text;
            data.szInfoTitle = "HUMA Desktop Environment";
            data.dwInfoFlags = NIIF_INFO;
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_APP_TRAY)
            {
                switch (lParam.ToInt32() & 0xFFFF)
                {
                    case WM_CONTEXTMENU:
                        ShowMenu();
                        break;
                    case WM_LBUTTONDBLCLK:
                        HumaSettings.Open();
                        break;
                    case NIN_BALLOONUSERCLICK:
                        var click = _balloonClick;
                        _balloonClick = null;
                        click?.Invoke();
                        break;
                    case NIN_BALLOONTIMEOUT:
                        _balloonClick = null;
                        break;
                }
                handled = true;
            }
            else if (msg == _taskbarCreated)
            {
                _adding = Task.Run(AddIcon); // Explorer restarted: the notification area is new and empty
            }
            return IntPtr.Zero;
        }

        private void ShowMenu()
        {
            if (_menu is { IsOpen: true }) return;
            _menu = Build();
            // The menu only closes on an outside click if its window is in the foreground.
            NativeMethods.SetForegroundWindow(_window.Handle);
            _menu.Placement = PlacementMode.MousePoint;
            _menu.Closed += (_, _) => _menu = null; // built again (current state) next time
            _menu.IsOpen = true;
        }

        /// <summary>The program's icon (resource 32512, where ApplicationIcon puts it), or one drawn like it.</summary>
        private static IntPtr CreateIcon()
        {
            const uint IMAGE_ICON = 1;
            var size = NativeMethods.GetSystemMetrics(49); // SM_CXSMICON
            var fromExe = LoadImage(NativeMethods.GetModuleHandle(null), new IntPtr(32512), IMAGE_ICON, size, size, 0);
            if (fromExe != IntPtr.Zero) return fromExe;
            using var bmp = new Drawing.Bitmap(32, 32);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(Drawing.Color.Transparent);
                // The H and its spark (Themes/Logo.xaml), plainer.
                using var tile = new Drawing.SolidBrush(Drawing.Color.FromArgb(58, 123, 224));
                using var spark = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 215, 102));
                g.FillRectangle(tile, 1, 1, 30, 30);
                g.FillRectangle(Drawing.Brushes.White, 6, 6, 5, 20);
                g.FillRectangle(Drawing.Brushes.White, 21, 14, 5, 12);
                g.FillRectangle(Drawing.Brushes.White, 11, 14, 10, 5);
                g.FillRectangle(spark, 21, 5, 5, 5);
            }
            return bmp.GetHicon();
        }

        public void Dispose()
        {
            lock (_gate) _disposed = true; // a try going on ends first; none after
            var data = NewData(0);
            Shell_NotifyIcon(NIM_DELETE, ref data);
            if (_menu is not null) _menu.IsOpen = false;
            _window.Dispose();
            NativeMethods.DestroyIcon(_icon);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion; // also uTimeout
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImage(IntPtr instance, IntPtr name, uint type, int cx, int cy, uint flags);
    }
}
