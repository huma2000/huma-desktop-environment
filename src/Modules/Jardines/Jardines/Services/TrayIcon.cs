using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Jardines.Models;
using Jardines.Native;
using Drawing = System.Drawing;

namespace Jardines.Services;

/// <summary>
/// The notification-area icon and its menu. Uses the Windows tray API directly and a themed WPF
/// menu (the same look as the garden menus), so WinForms never has to be loaded just for this.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 10; // WM_APP + 10
    private const int WM_CONTEXTMENU = 0x007B, WM_LBUTTONDBLCLK = 0x0203;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NOTIFYICON_VERSION_4 = 4, NIIF_INFO = 0x1;

    private readonly GardenManager _manager;
    private readonly HwndSource _window;
    private readonly IntPtr _icon;
    private readonly uint _taskbarCreated;
    private ContextMenu? _menu;

    public TrayIcon(GardenManager manager)
    {
        _manager = manager;
        _icon = CreateIcon();
        _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        // A hidden top-level window: message-only windows don't get the "TaskbarCreated" broadcast
        // Explorer sends when it restarts, which is when the icon must be added again.
        _window = new HwndSource(new HwndSourceParameters("Jardines tray")
        {
            WindowStyle = unchecked((int)NativeMethods.WS_POPUP),
            ExtendedWindowStyle = (int)NativeMethods.WS_EX_TOOLWINDOW,
            Width = 0,
            Height = 0,
        });
        _window.AddHook(WndProc);
        AddIcon();
    }

    // ------------------------------------------------------------ the icon

    private void AddIcon()
    {
        var data = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        if (!Shell_NotifyIcon(NIM_ADD, ref data)) Log.Error("Adding the tray icon failed (the taskbar may not be ready yet).");
        data.uVersion = NOTIFYICON_VERSION_4; // right-click arrives as WM_CONTEXTMENU, with the click position
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    private NOTIFYICONDATA NewData(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon,
        szTip = "Jardines",
        szInfo = "",
        szInfoTitle = "",
    };

    /// <summary>A short notification from the tray icon.</summary>
    public void ShowBalloon(string text)
    {
        var data = NewData(NIF_INFO);
        data.szInfo = text.Length > 255 ? text[..255] : text;
        data.szInfoTitle = "Jardines";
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
                    _manager.ToggleQuickHide();
                    break;
            }
            handled = true;
        }
        else if (msg == _taskbarCreated)
        {
            AddIcon(); // Explorer restarted: the notification area is new and empty
        }
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------ the menu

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

    private ContextMenu Build()
    {
        var menu = new ContextMenu();
        var s = _manager.Config.Shortcuts;

        Add(menu, Loc.Get("SettingsMenu"), () => Views.SettingsPanel.Open(_manager), shortcut: s.OpenSettings);
        Add(menu, Loc.Get("SearchMenu"), () => Views.SearchWindow.Open(_manager), shortcut: s.Search);
        Add(menu, Loc.Get(_manager.IsPeeking ? "EndPeekMenu" : "PeekMenu"), _manager.TogglePeek, shortcut: s.Peek);

        var pages = Sub(menu, Loc.Get("PagesMenu"));
        for (var i = 0; i < _manager.Config.Pages.Count; i++)
        {
            var index = i;
            Add(pages, _manager.PageName(i), () => _manager.SetPage(index), isChecked: i == _manager.Config.CurrentPage);
        }
        pages.Items.Add(new Separator());
        Add(pages, Loc.Get("NewPageMenu"), () =>
        {
            var name = InputDialog.Prompt(Loc.Get("NewPageTitle"), Loc.Get("PageNameLabel"), Loc.Format("PageNumber", _manager.Config.Pages.Count + 1));
            if (!string.IsNullOrWhiteSpace(name)) _manager.SetPage(_manager.AddPage(name.Trim()));
        });
        Add(pages, Loc.Get("RenamePageMenu"), () =>
        {
            var page = _manager.Config.CurrentPage;
            var name = InputDialog.Prompt(Loc.Get("RenamePageTitle"), Loc.Get("PageNameLabel"), _manager.PageName(page));
            if (!string.IsNullOrWhiteSpace(name)) _manager.RenamePage(page, name.Trim());
        });
        if (_manager.Config.Pages.Count > 1)
        {
            Add(pages, Loc.Get("DeletePageMenu"), () =>
            {
                var page = _manager.Config.CurrentPage;
                var into = _manager.PageName(page == 0 ? 1 : page - 1);
                if (Confirm(Loc.Format("ConfirmDeletePage", _manager.PageName(page), into))) _manager.DeletePage(page);
            });
        }
        menu.Items.Add(new Separator());

        Add(menu, Loc.Get("NewGarden"), () => _manager.CreateGarden(Loc.Get("NewGarden")), shortcut: s.NewGarden);
        Add(menu, Loc.Get("NewPortal"), NewPortal);
        Add(menu, Loc.Get("NewWidgetGarden"), () => _manager.CreateGarden(Loc.Get("NewWidgetGardenTitle"), GardenKind.Widgets));
        Add(menu, Loc.Get("SetupMenu"), () => Views.SetupWizard.Run(_manager));
        menu.Items.Add(new Separator());

        if (_manager.ArrangeBlocked)
        {
            Add(menu, Loc.Get("FixAutoArrange"), _manager.FixArrangeFlags);
            menu.Items.Add(new Separator());
        }

        Add(menu, Loc.Get(_manager.GardensHidden ? "ShowGardens" : "HideGardens"), _manager.ToggleQuickHide, shortcut: s.ToggleGardens);
        Add(menu, Loc.Format("DrawGardensMenu", Gestures.Describe(s.DrawGarden, drag: true)), () =>
        {
            s.DrawGarden.Enabled = !s.DrawGarden.Enabled;
            _manager.RequestSave();
        }, isChecked: s.DrawGarden.Enabled);
        Add(menu, Loc.Get("ShortcutsMenu"), () => Views.SettingsPanel.OpenShortcuts(_manager));
        Add(menu, Loc.Get("PushIconsAside"), () =>
        {
            _manager.Config.PushIconsAside = !_manager.Config.PushIconsAside;
            _manager.RequestSave();
        }, isChecked: _manager.Config.PushIconsAside);

        var snapping = Sub(menu, Loc.Get("SnappingMenu"));
        Toggle(snapping, Loc.Get("SnapToEdges"), () => _manager.Config.SnapToEdges, v => _manager.Config.SnapToEdges = v);
        Toggle(snapping, Loc.Get("SnapToGardens"), () => _manager.Config.SnapToGardens, v => _manager.Config.SnapToGardens = v);
        Toggle(snapping, Loc.Get("SnapToGrid"), () => _manager.Config.SnapToGrid, v => _manager.Config.SnapToGrid = v);
        snapping.Items.Add(new MenuItem { Header = Loc.Get("SnapHint"), IsEnabled = false });

        var iconSize = Sub(menu, Loc.Get("DesktopIconSize"));
        var currentSize = _manager.DesktopIconSize;
        foreach (var (key, px) in new[] { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 96) })
            Add(iconSize, Loc.Get(key), () => _manager.SetDesktopIconSize(px), isChecked: currentSize == px);

        var theme = Sub(menu, Loc.Get("ThemeMenu"));
        foreach (var (key, value) in new[] { ("ThemeAuto", AppTheme.Auto), ("ThemeLight", AppTheme.Light), ("ThemeDark", AppTheme.Dark) })
        {
            Add(theme, Loc.Get(key), () =>
            {
                _manager.Config.Theme = value;
                Theme.Apply(value);
                _manager.RequestSave();
            }, isChecked: _manager.Config.Theme == value);
        }

        Add(menu, Loc.Get("ApplyRules"), () => ShowBalloon(Loc.Format("RulesApplied", _manager.ApplyRulesNow())));

        var snapshots = Sub(menu, Loc.Get("Snapshots"));
        Add(snapshots, Loc.Get("SaveSnapshot"), () =>
        {
            _manager.SaveSnapshot();
            ShowBalloon(Loc.Get("SnapshotSaved"));
        });
        var saved = _manager.Store.ListSnapshots().Take(15).ToList();
        if (saved.Count > 0) snapshots.Items.Add(new Separator());
        foreach (var file in saved)
        {
            Add(snapshots, Loc.Format("RestoreSnapshot", Path.GetFileNameWithoutExtension(file)), () =>
            {
                if (Confirm(Loc.Get("ConfirmRestore"))) _manager.RestoreSnapshot(file);
            });
        }

        var displays = Sub(menu, Loc.Get("DisplayLayouts"));
        foreach (var line in _manager.Display.Describe().Split('\n'))
            displays.Items.Add(new MenuItem { Header = line, IsEnabled = false });
        displays.Items.Add(new MenuItem { Header = Loc.Format("LayoutsRemembered", _manager.SavedLayoutCount), IsEnabled = false });
        displays.Items.Add(new Separator());
        Add(displays, Loc.Get("ReapplyLayout"), _manager.ApplyDisplayLayout);
        Add(displays, Loc.Get("ForgetLayouts"), () =>
        {
            if (Confirm(Loc.Get("ConfirmForgetLayouts"))) _manager.ForgetOtherDisplayLayouts();
        });
        AddScreenMoves(displays, _manager);

        menu.Items.Add(new Separator());
        var language = Sub(menu, Loc.Get("Language"));
        foreach (var (code, name) in new[] { (Loc.Automatic, Loc.Get("LanguageAuto")) }.Concat(Loc.Languages))
        {
            Add(language, name, () => _manager.SetLanguage(code),
                isChecked: string.Equals(_manager.Config.Language, code, StringComparison.OrdinalIgnoreCase));
        }
        Add(menu, Loc.Get("StartWithWindows"), () => StartupRegistration.Set(!StartupRegistration.IsEnabled), isChecked: StartupRegistration.IsEnabled);
        Add(menu, Loc.Get("OpenSettingsFolder"), () => Launch.Explorer($"\"{_manager.Store.Folder}\""));
        Add(menu, Loc.Get("DebugPackageMenu"), () => CreateDebugPackage(_manager, null));
        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("Exit"), () => Application.Current.Shutdown());
        return menu;
    }

    /// <summary>Asks, makes the debug package on the desktop, and shows it in a folder window.</summary>
    internal static void CreateDebugPackage(GardenManager manager, Window? owner)
    {
        var ask = Loc.Get("DebugPackageConfirm");
        var answer = owner is null
            ? MessageBox.Show(ask, "Jardines", MessageBoxButton.OKCancel, MessageBoxImage.Information)
            : MessageBox.Show(owner, ask, "Jardines", MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (answer != MessageBoxResult.OK) return;

        var path = DebugPackage.Create(manager);
        if (path is null)
        {
            MessageBox.Show(Loc.Get("DebugPackageFailed"), "Jardines", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Launch.Explorer($"/select,\"{path}\"");
    }

    /// <summary>"Swap screens 1 and 2", "Move everything from screen 1 to screen 2"… (with more than one screen).</summary>
    internal static void AddScreenMoves(ItemsControl menu, GardenManager manager)
    {
        var count = manager.Display.Monitors.Count;
        if (count < 2) return;
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        for (var a = 0; a < count; a++)
            for (var b = a + 1; b < count; b++)
            {
                var (from, to) = (a, b);
                Add(menu, Loc.Format("SwapScreens", from + 1, to + 1), () => manager.MoveScreen(from, to, swap: true));
            }
        for (var a = 0; a < count; a++)
            for (var b = 0; b < count; b++)
            {
                if (a == b) continue;
                var (from, to) = (a, b);
                Add(menu, Loc.Format("MoveScreen", from + 1, to + 1), () => manager.MoveScreen(from, to, swap: false));
            }
    }

    private static MenuItem Sub(ItemsControl parent, string header)
    {
        var item = new MenuItem { Header = header };
        parent.Items.Add(item);
        return item;
    }

    private static void Add(ItemsControl parent, string header, Action action, bool isChecked = false, string? shortcut = null)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked, InputGestureText = shortcut ?? "" };
        item.Click += (_, _) => action();
        parent.Items.Add(item);
    }

    private void Toggle(ItemsControl parent, string header, Func<bool> get, Action<bool> set) =>
        Add(parent, header, () =>
        {
            set(!get());
            _manager.RequestSave();
        }, isChecked: get());

    private void NewPortal()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("ChoosePortalFolder") };
        if (dlg.ShowDialog() != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        _manager.CreateGarden(string.IsNullOrEmpty(name) ? dlg.FolderName : name, GardenKind.Portal, dlg.FolderName);
    }

    private static bool Confirm(string text) =>
        MessageBox.Show(text, "Jardines", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>
    /// The app icon, at the size the notification area uses. It's taken from the exe (where
    /// ApplicationIcon puts it as resource 32512); the same design is drawn as a fallback.
    /// </summary>
    private static IntPtr CreateIcon()
    {
        const uint IMAGE_ICON = 1;
        var size = NativeMethods.GetSystemMetrics(49); // SM_CXSMICON
        var fromExe = LoadImage(NativeMethods.GetModuleHandle(null), new IntPtr(32512), IMAGE_ICON, size, size, 0);
        if (fromExe != IntPtr.Zero) return fromExe;
        return DrawIcon();
    }

    /// <summary>Four squares, two colors.</summary>
    private static IntPtr DrawIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(Drawing.Color.Transparent);
            using var blue = new Drawing.SolidBrush(Drawing.Color.FromArgb(74, 144, 226));
            using var green = new Drawing.SolidBrush(Drawing.Color.FromArgb(96, 190, 120));
            g.FillRectangle(blue, 3, 3, 12, 12);
            g.FillRectangle(green, 17, 3, 12, 12);
            g.FillRectangle(green, 3, 17, 12, 12);
            g.FillRectangle(blue, 17, 17, 12, 12);
        }
        return bmp.GetHicon();
    }

    public void Dispose()
    {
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
