using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// The notification area on a dock: the icons programs put in the tray that are set to show, in
/// rows across the dock, and a chevron for the rest (the overflow). Clicks go to the programs the
/// way Explorer's taskbar sends them; Shift+right-click an icon to show, hide or move it.
/// </summary>
internal sealed class TrayArea : StackPanel
{
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private readonly DockManager _manager;
    private readonly DockSettings _dock;
    private readonly Func<ContextMenu, bool> _openMenu;

    /// <summary>Opens one of HUMA's menus from the dock (it takes the keyboard while open).</summary>
    public bool OpenMenu(ContextMenu menu) => _openMenu(menu);
    private readonly WrapPanel _icons = new();
    private readonly Border _chevron;
    private readonly List<TrayButton> _shown = new();

    public TrayArea(DockManager manager, DockSettings dock, Brush text, Brush hover, Func<ContextMenu, bool> openMenu)
    {
        _manager = manager;
        _dock = dock;
        _openMenu = openMenu;
        Text = text;
        Hover = hover;
        var horizontal = DockLayout.IsHorizontal(dock.Edge);
        Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        // Rows across the dock (columns on a dock at a side), as many as its thickness holds.
        _icons.Orientation = horizontal ? Orientation.Vertical : Orientation.Horizontal;
        var across = Math.Max(dock.IconSize + 2 * DockLook.ItemPadding(dock.IconSize), IconSize + 2 * TrayButton.Room);
        if (horizontal) _icons.MaxHeight = across;
        else _icons.MaxWidth = across;
        Children.Add(_icons);

        _chevron = new Border
        {
            CornerRadius = new CornerRadius(Theme.Corners.Small), Background = Brushes.Transparent, Margin = new Thickness(1),
            Width = horizontal ? Math.Min(18, across) : across, Height = horizontal ? across : Math.Min(18, across), ToolTip = Loc.Get("DockTrayMore"),
            Child = new TextBlock
            {
                Text = dock.Edge switch { DockEdge.Bottom => "\uE70E", DockEdge.Top => "\uE70D", DockEdge.Left => "\uE76C", _ => "\uE76B" },
                FontFamily = new FontFamily(IconFont), FontSize = Math.Min(10, across - 2), Foreground = text,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        _chevron.MouseEnter += (_, _) => _chevron.Background = Hover;
        _chevron.MouseLeave += (_, _) => _chevron.Background = Brushes.Transparent;
        _chevron.MouseLeftButtonDown += (_, e) => e.Handled = true; // not a drag of the dock's items
        _chevron.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (TrayOverflow.IsOpenFor(_chevron)) TrayOverflow.CloseNow();
            else TrayOverflow.Open(_chevron, _dock.Edge, this);
        };
        // An icon dragged onto the arrow opens the overflow, to drop it in (as on Windows' taskbar).
        _chevron.AllowDrop = true;
        _chevron.DragEnter += (_, e) =>
        {
            if (!e.Data.GetDataPresent(TrayButton.DragFormat)) return;
            if (!TrayOverflow.IsOpenFor(_chevron)) TrayOverflow.Open(_chevron, _dock.Edge, this);
        };
        Children.Add(_chevron);

        // Icons dragged onto the dock's icons: shown there, where dropped (from the overflow, or moved along).
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(TrayButton.DragFormat)) return;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(TrayButton.DragFormat) is not string identity || _manager.TrayIconOf(identity) is not { } icon) return;
            e.Handled = true;
            _manager.ShowTrayIconAt(icon, DropIndex(e.GetPosition(_icons), icon.Identity));
        };
        Refresh();
    }

    /// <summary>
    /// Where a dropped icon goes among the shown ones: before the first it comes before. Icons run
    /// down each column, then across (across each row, then down, on a dock at a side).
    /// </summary>
    private int DropIndex(Point at, string dragged)
    {
        var index = 0;
        var columns = _icons.Orientation == Orientation.Vertical;
        foreach (var button in _icons.Children.OfType<TrayButton>())
        {
            if (button.Icon.Identity == dragged) continue;
            var r = new Rect(button.TranslatePoint(new Point(0, 0), _icons), button.RenderSize);
            var before = columns
                ? r.Right <= at.X || (r.Left <= at.X && r.Top + r.Height / 2 < at.Y)
                : r.Bottom <= at.Y || (r.Top <= at.Y && r.Left + r.Width / 2 < at.X);
            if (before) index++;
        }
        return index;
    }

    public Brush Text { get; }
    public Brush Hover { get; }

    /// <summary>What the keyboard goes through (Win+B): the icons shown, then the arrow to the others.</summary>
    public IEnumerable<(Border View, Action Press, Action? Menu)> KeyTargets()
    {
        foreach (var button in _icons.Children.OfType<TrayButton>())
            yield return (button, () => button.Press(false), () => button.Press(true));
        if (_chevron.Visibility == Visibility.Visible)
            yield return (_chevron, () =>
            {
                if (TrayOverflow.IsOpenFor(_chevron)) TrayOverflow.CloseNow();
                else TrayOverflow.Open(_chevron, _dock.Edge, this);
            }, null);
    }
    public DockManager Manager => _manager;

    /// <summary>How big tray icons are on this dock: two rows fit across it (one on a thin dock).</summary>
    public double IconSize => _dock.IconSize >= 32 ? Math.Floor((_dock.IconSize + 8) / 2.0) - 4 : _dock.IconSize;

    /// <summary>
    /// The icons again, after programs or the settings changed them. Buttons are kept and updated:
    /// some programs change their tip every second, and the button under the pointer must stay.
    /// </summary>
    public void Refresh()
    {
        var icons = _manager.Tray is null ? new List<NotificationIcon>() : _manager.TrayIcons(TrayPlace.Shown).ToList();
        var before = (_icons.Children.Count, _chevron.Visibility, _icons.Children.OfType<TextBlock>().Any());
        foreach (var gone in _shown.Where(b => !icons.Any(i => i.Key == b.Icon.Key)).ToList()) _manager.TrayIconAt(gone.Icon.Key, null);
        Sync(_icons, icons, icon => new TrayButton(icon, IconSize, this));
        _shown.Clear();
        _shown.AddRange(_icons.Children.OfType<TrayButton>());
        Overflow = _manager.Tray is null ? [] : _manager.TrayIcons(TrayPlace.Overflow);
        // Always there while HUMA has the notification area: it opens the others, and takes icons dragged to it.
        _chevron.Visibility = _manager.Tray is null ? Visibility.Collapsed : Visibility.Visible;
        if (_manager.Tray is null && _icons.Children.Count == 0)
            _icons.Children.Add(new TextBlock { Text = Loc.Get("DockTrayUnavailable"), Foreground = Text, Opacity = 0.6, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        TrayOverflow.Refresh(this);
        Dispatcher.InvokeAsync(Publish, DispatcherPriority.Loaded);
        // The note that the area is unavailable goes too when HUMA gets it, even with no icon to show.
        LengthChanged = before != (_icons.Children.Count, _chevron.Visibility, _icons.Children.OfType<TextBlock>().Any());
    }

    /// <summary>Its parts whose size changes: the icons, and the button for the others.</summary>
    public IEnumerable<UIElement> Parts => [_icons, _chevron];

    /// <summary>
    /// Whether the last refresh showed more or fewer icons, the button for the others or the note
    /// that the area is unavailable: the dock's length changes.
    /// </summary>
    public bool LengthChanged { get; private set; }

    /// <summary>The panel shows these icons, in this order: buttons kept (updated) where they can be.</summary>
    public static void Sync(Panel panel, IReadOnlyList<NotificationIcon> icons, Func<NotificationIcon, TrayButton> make)
    {
        var existing = panel.Children.OfType<TrayButton>().ToDictionary(b => b.Icon.Key);
        var same = panel.Children.Count == existing.Count
            && panel.Children.OfType<TrayButton>().Select(b => b.Icon.Key).SequenceEqual(icons.Select(i => i.Key));
        if (same)
        {
            foreach (var icon in icons) existing[icon.Key].Update(icon);
            return;
        }
        panel.Children.Clear();
        foreach (var icon in icons)
        {
            if (existing.TryGetValue(icon.Key, out var button)) button.Update(icon);
            else button = make(icon);
            panel.Children.Add(button);
        }
    }

    /// <summary>Tells programs that ask where their icons are (after the dock moved or changed).</summary>
    public void Publish()
    {
        foreach (var view in _shown)
            _manager.TrayIconAt(view.Icon.Key, PresentationSource.FromVisual(view) is null || !view.IsVisible ? null : ScreenRect(view));
    }

    public void Forget()
    {
        foreach (var view in _shown) _manager.TrayIconAt(view.Icon.Key, null);
        _shown.Clear();
    }

    private static NativeMethods.RECT ScreenRect(FrameworkElement view)
    {
        var a = view.PointToScreen(new Point(0, 0));
        var b = view.PointToScreen(new Point(view.ActualWidth, view.ActualHeight));
        return new NativeMethods.RECT { Left = (int)Math.Round(a.X), Top = (int)Math.Round(a.Y), Right = (int)Math.Round(b.X), Bottom = (int)Math.Round(b.Y) };
    }

    /// <summary>Where an icon goes: on the dock, in the overflow, nowhere; earlier or later among the shown ones.</summary>
    internal ContextMenu PlaceMenu(NotificationIcon icon)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        menu.Opened += (_, _) => TrayOverflow.MenuOpen = true;
        menu.Closed += (_, _) => TrayOverflow.MenuOpen = false;
        menu.Items.Add(new MenuItem { Header = DockManager.TrayName(icon), IsEnabled = false });
        var place = _manager.PlaceOf(icon);
        void Add(string key, bool enabled, Action act, bool check = false)
        {
            var item = new MenuItem { Header = Loc.Get(key), IsEnabled = enabled, IsChecked = check };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Add("DockTrayShown", true, () => _manager.SetTrayPlace(icon, TrayPlace.Shown), place == TrayPlace.Shown);
        Add("DockTrayOverflow", true, () => _manager.SetTrayPlace(icon, TrayPlace.Overflow), place == TrayPlace.Overflow);
        Add("DockTrayHidden", true, () => _manager.SetTrayPlace(icon, TrayPlace.Hidden), place == TrayPlace.Hidden);
        if (place == TrayPlace.Shown)
        {
            menu.Items.Add(new Separator());
            var shown = _manager.TrayIcons(TrayPlace.Shown);
            var at = shown.ToList().FindIndex(i => i.Identity == icon.Identity);
            Add("DockTrayEarlier", at > 0, () => _manager.MoveTrayIcon(icon, -1));
            Add("DockTrayLater", at >= 0 && at < shown.Count - 1, () => _manager.MoveTrayIcon(icon, +1));
        }
        menu.Items.Add(new Separator());
        Add("DockMenuSettings", true, () => HumaSettings.Open(DocksPanel.PageId));
        return menu;
    }

    /// <summary>The icons in the overflow, for its popup (as of the last <see cref="Refresh"/>).</summary>
    public IReadOnlyList<NotificationIcon> Overflow { get; private set; } = [];
}

/// <summary>
/// The overflow: the icons not shown on the dock, in a small window next to its chevron. It goes
/// when the pointer has been away from it a moment, or the chevron is clicked again.
/// </summary>
internal sealed class TrayOverflow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;
    private const double Gap = 8;
    private const int Columns = 6;

    private static TrayOverflow? _open;
    private readonly FrameworkElement _anchor;
    private readonly DockEdge _edge;
    private readonly TrayArea _area;
    private readonly WrapPanel _icons = new();
    private readonly IntPtr _handle;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _away;

    /// <summary>Whether this dock's overflow is open (if it hides itself, it stays out meanwhile).</summary>
    public static bool IsOpenOn(Window dock) => _open is { } open && GetWindow(open._anchor) == dock;

    public static bool IsOpenFor(FrameworkElement anchor) => _open?._anchor == anchor;

    public static void Open(FrameworkElement anchor, DockEdge edge, TrayArea area)
    {
        _open?.Close();
        var overflow = new TrayOverflow(anchor, edge, area);
        _open = overflow;
        overflow.Fill();
        overflow.Show();
    }

    public static void CloseNow() => _open?.Close();

    /// <summary>The icons changed: an open overflow of this area shows them again.</summary>
    public static void Refresh(TrayArea area)
    {
        if (_open is not { } open || open._area != area) return;
        open.Fill();
    }

    private TrayOverflow(FrameworkElement anchor, DockEdge edge, TrayArea area)
    {
        _anchor = anchor;
        _edge = edge;
        _area = area;
        Title = "HUMA tray overflow";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -32000; // placed once its size is known
        Background = TryFindResource("Huma.MenuBackground") as Brush ?? Brushes.Black;
        BorderBrush = TryFindResource("Huma.MenuBorder") as Brush ?? Brushes.Gray;
        BorderThickness = new Thickness(1);
        _icons.Margin = new Thickness(6);
        _icons.Orientation = Orientation.Horizontal;
        Content = _icons;
        // Icons dragged here leave the dock for the overflow.
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(TrayButton.DragFormat) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(TrayButton.DragFormat) is string identity && _area.Manager.TrayIconOf(identity) is { } icon
                && _area.Manager.PlaceOf(icon) != TrayPlace.Overflow)
                _area.Manager.SetTrayPlace(icon, TrayPlace.Overflow);
        };

        _handle = new WindowInteropHelper(this).EnsureHandle();
        var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        var round = DWMWCP_ROUND;
        DwmSetWindowAttribute(_handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        HwndSource.FromHwnd(_handle)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled = true; // clicked: the window the user works in keeps the focus
            return MA_NOACTIVATE;
        });
        _watch.Tick += (_, _) =>
        {
            // Away for a moment (not over it, its chevron, or a menu HUMA opened from it): it goes.
            _away = Over(_handle) || OverAnchor() || MenuOpen || Dragging ? 0 : _away + 1;
            if (_away >= 3) Close();
        };
        ContentRendered += (_, _) =>
        {
            Place();
            _watch.Start();
        };
        SizeChanged += (_, _) => Dispatcher.InvokeAsync(Place, DispatcherPriority.Loaded);
        Closed += (_, _) =>
        {
            _watch.Stop();
            if (_open == this) _open = null;
        };
    }

    /// <summary>A menu opened from the overflow (Shift+right-click) keeps it open.</summary>
    public static bool MenuOpen { get; set; }

    /// <summary>An icon being dragged keeps it open (it may be on its way in, or out).</summary>
    public static bool Dragging { get; set; }

    private void Fill()
    {
        var size = Math.Max(20, _area.IconSize);
        _icons.MaxWidth = Columns * (size + 6) + 1;
        TrayArea.Sync(_icons, _area.Overflow, icon => new TrayButton(icon, size, _area) { Margin = new Thickness(1) });
        if (_area.Overflow.Count == 0)
            _icons.Children.Add(new TextBlock
            {
                Text = Loc.Get("DockTrayDropHere"), Foreground = _area.Text, Opacity = 0.7, Margin = new Thickness(6, 4, 6, 4),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 220,
            });
    }

    private static bool Over(IntPtr window)
    {
        NativeMethods.GetCursorPos(out var p);
        NativeMethods.GetWindowRect(window, out var r);
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    private bool OverAnchor()
    {
        if (PresentationSource.FromVisual(_anchor) is null) return false;
        NativeMethods.GetCursorPos(out var p);
        var a = _anchor.PointToScreen(new Point(0, 0));
        var b = _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight));
        return p.X >= a.X && p.X < b.X && p.Y >= a.Y && p.Y < b.Y;
    }

    /// <summary>Next to the chevron, on the side away from the screen's edge, kept on the screen.</summary>
    private void Place()
    {
        if (!IsLoaded || PresentationSource.FromVisual(_anchor) is null)
        {
            Close();
            return;
        }
        var topLeft = _anchor.PointToScreen(new Point(0, 0));
        var bottomRight = _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight));
        NativeMethods.GetWindowRect(_handle, out var own);
        int width = own.Width, height = own.Height;
        var screen = DisplaySetup.Current().FromRect(new NativeMethods.RECT { Left = (int)topLeft.X, Top = (int)topLeft.Y, Right = (int)bottomRight.X, Bottom = (int)bottomRight.Y });
        var gap = (int)Math.Round(Gap * screen.Scale);
        var middleX = (int)((topLeft.X + bottomRight.X) / 2);
        var middleY = (int)((topLeft.Y + bottomRight.Y) / 2);
        var (x, y) = _edge switch
        {
            DockEdge.Bottom => (middleX - width / 2, (int)topLeft.Y - gap - height),
            DockEdge.Top => (middleX - width / 2, (int)bottomRight.Y + gap),
            DockEdge.Left => ((int)bottomRight.X + gap, middleY - height / 2),
            _ => ((int)topLeft.X - gap - width, middleY - height / 2),
        };
        var b = screen.Bounds;
        x = Math.Clamp(x, b.Left, Math.Max(b.Left, b.Right - width));
        y = Math.Clamp(y, b.Top, Math.Max(b.Top, b.Bottom - height));
        NativeMethods.SetWindowPos(_handle, new IntPtr(-1), x, y, 0, 0, 0x1 /* SWP_NOSIZE */ | 0x10 /* SWP_NOACTIVATE */);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>
/// An icon in the notification area: its picture, its tip (unless the program shows a popup of
/// its own), and clicks sent to its program; Shift+right-click for where it goes. Kept while its
/// icon changes (<see cref="Update"/>).
/// </summary>
internal sealed class TrayButton : Border
{
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";
    private readonly double _size;
    private readonly TrayArea _area;
    private readonly DispatcherTimer _popupTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _popupOpen, _doubled, _dragged;
    private Point? _pressedAt;

    /// <summary>What an icon dragged to another place carries: its identity.</summary>
    public const string DragFormat = "HumaTrayIcon";

    /// <summary>The room around the picture, on each side.</summary>
    public const double Room = 2;

    public NotificationIcon Icon { get; private set; }

    public TrayButton(NotificationIcon icon, double size, TrayArea area)
    {
        Icon = icon;
        _size = size;
        _area = area;
        Padding = new Thickness(Room);
        CornerRadius = new CornerRadius(Theme.Corners.Small);
        Background = Brushes.Transparent;
        Show();

        _popupTimer.Tick += (_, _) =>
        {
            _popupTimer.Stop();
            if (!IsMouseOver || !OwnPopup) return;
            _popupOpen = true;
            Send(TrayService.Click.PopupOpen);
        };
        MouseEnter += (_, _) =>
        {
            Background = _area.Hover;
            Send(TrayService.Click.Hover);
            _popupTimer.Start();
        };
        MouseMove += (_, _) => Send(TrayService.Click.Hover);
        MouseLeave += (_, _) =>
        {
            Background = Brushes.Transparent;
            _popupTimer.Stop();
            if (!_popupOpen) return;
            _popupOpen = false;
            Send(TrayService.Click.PopupClose);
        };
        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // not a drag of the dock's items
            _dragged = false;
            _pressedAt = e.GetPosition(this);
            _doubled = e.ClickCount == 2;
            if (_doubled) Send(TrayService.Click.Double);
        };
        // Dragged (as on Windows' taskbar): onto the dock among the shown icons, or into the overflow.
        MouseMove += (_, e) =>
        {
            if (_pressedAt is not { } from || e.LeftButton != MouseButtonState.Pressed || _dragged) return;
            var moved = e.GetPosition(this) - from;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragged = true;
            _pressedAt = null;
            _popupTimer.Stop();
            Background = Brushes.Transparent;
            TrayOverflow.Dragging = true;
            try { DragDrop.DoDragDrop(this, new DataObject(DragFormat, Icon.Identity), DragDropEffects.Move); }
            finally { TrayOverflow.Dragging = false; }
        };
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _popupTimer.Stop();
            _pressedAt = null;
            if (_dragged || _doubled)
            {
                _dragged = _doubled = false;
                return;
            }
            Send(TrayService.Click.Left);
        };
        MouseRightButtonDown += (_, e) => e.Handled = true;
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _popupTimer.Stop();
            if (NativeMethods.IsKeyDown(0x10)) _area.OpenMenu(_area.PlaceMenu(Icon)); // Shift: HUMA's menu
            else Send(TrayService.Click.Right);
        };
        MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            Send(TrayService.Click.Middle);
        };
    }

    /// <summary>Version 4 programs without NIF_SHOWTIP show a popup of their own instead of the tip.</summary>
    private bool OwnPopup => Icon.Version >= 4 && !Icon.ShowTip;

    /// <summary>The icon changed (picture, tip, version): shown again, the button kept.</summary>
    public void Update(NotificationIcon icon)
    {
        var picture = !ReferenceEquals(icon.Image, Icon.Image);
        Icon = icon;
        if (picture) Show();
        else ShowTip();
    }

    private void Show()
    {
        FrameworkElement picture = Icon.Image is { } image
            ? new Image { Source = image, Width = _size, Height = _size, Stretch = Stretch.Uniform }
            : new TextBlock { Text = "\uE7C3", FontFamily = new FontFamily(IconFont), FontSize = _size * 0.7, Foreground = _area.Text, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        Child = picture;
        ShowTip();
    }

    private void ShowTip() => ToolTip = !OwnPopup && !string.IsNullOrWhiteSpace(Icon.Tip) ? Icon.Tip : null;

    /// <summary>Chosen with the keyboard: as a click (Enter), or its menu (the menu key).</summary>
    public void Press(bool menu) => Send(menu ? TrayService.Click.Right : TrayService.Click.Left);

    private void Send(TrayService.Click click)
    {
        if (PresentationSource.FromVisual(this) is null) return;
        var p = PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2));
        TrayService.Send(Icon, click, (int)p.X, (int)p.Y);
    }
}
