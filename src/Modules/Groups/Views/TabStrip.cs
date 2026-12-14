using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Groups.Models;
using Groups.Services;

namespace Groups.Views;

/// <summary>
/// A group's tabs: one for each window, with its icon and title, on the window in front (in a
/// strip just above it, or over its title bar). A click brings a tab's window to the front, the
/// middle button or its × closes it, dragging moves it along the strip or, pulled off the strip,
/// takes the window out (to be dropped on another window or group). Owned by the window in front,
/// so it stays above it and minimizes with it; it never takes the focus.
/// </summary>
internal sealed class TabStrip : Window
{
    private const double TabHeight = 30, Preferred = 210, Least = 56, CaptionButtons = 150, TearOff = 26;

    private readonly GroupManager _manager;
    private readonly WindowGroup _group;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly Dictionary<IntPtr, ImageSource?> _icons = new();
    private bool _closing;
    private double _tabWidth = Preferred;

    public TabStrip(GroupManager manager, WindowGroup group)
    {
        _manager = manager;
        _group = group;
        Title = "HUMA window group tabs";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontFamily = Theme.Font;
        FontSize = Theme.FontSize;
        Content = _row;
        AutomationProperties.SetName(this, Loc.Get("GroupsTabsName"));
        SourceInitialized += (_, _) => Win.MakeTool(Handle);
        Closed += (_, _) =>
        {
            // Windows destroys a window's owned windows with it: the window in front closed, the
            // group (if two are left) needs its strip made again.
            var lost = !_closing;
            _closing = true;
            if (lost) _manager.StripLost(_group);
        };
        Theme.Changed += OnTheme;
        Closed += (_, _) => Theme.Changed -= OnTheme;
        new WindowInteropHelper(this).EnsureHandle();
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void OnTheme()
    {
        FontFamily = Theme.Font;
        FontSize = Theme.FontSize;
        Refresh();
    }

    /// <summary>Owned by the group's window in front: above it, and gone with it when it minimizes.</summary>
    public void OwnedBy(IntPtr front)
    {
        if (_closing || front == IntPtr.Zero) return;
        Win.SetOwner(Handle, front);
    }

    /// <summary>The tabs again: the windows, their titles and icons, which is in front.</summary>
    public void Refresh()
    {
        if (_closing) return;
        foreach (var gone in _icons.Keys.Where(k => !_group.Members.Contains(k)).ToList()) _icons.Remove(gone);
        while (_row.Children.Count > _group.Members.Count) _row.Children.RemoveAt(_row.Children.Count - 1);
        while (_row.Children.Count < _group.Members.Count) _row.Children.Add(new Tab(this));
        var foreground = Win.GetForegroundWindow();
        for (var i = 0; i < _group.Members.Count; i++)
        {
            var hwnd = _group.Members[i];
            ((Tab)_row.Children[i]).Show(hwnd, Win.TitleOf(hwnd), IconOf(hwnd), hwnd == _group.Front, hwnd == _group.Front && foreground == hwnd, _tabWidth);
        }
        Place();
    }

    private ImageSource? IconOf(IntPtr hwnd)
    {
        if (_icons.TryGetValue(hwnd, out var known)) return known;
        ImageSource? icon = null;
        try
        {
            var pid = Win.ProcessOf(hwnd);
            icon = WindowApps.Icon(hwnd, WindowApps.AppId(hwnd, pid), Win.ProgramOf(hwnd), 16, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        catch (Exception ex)
        {
            Log.Error("A window's icon for its tab couldn't be read", ex);
        }
        return _icons[hwnd] = icon;
    }

    /// <summary>On the window in front: just above it if there's room on its screen (and that's the setting), else over its title bar.</summary>
    public void Place()
    {
        if (_closing) return;
        var front = _group.Front;
        if (!Win.IsWindow(front) || Win.IsIconic(front) || !Win.IsWindowVisible(front) || Win.Cloaked(front))
        {
            Hide();
            return;
        }
        var frame = Win.Frame(front);
        var screen = Win.Screen(front);
        if (frame.SameAs(screen))
        {
            Hide(); // full screen (a video, a game): no tabs over it
            return;
        }
        var scale = Win.Scale(front);
        var height = (int)Math.Round(Theme.Scaled(TabHeight) * scale);
        var above = _manager.Settings.Tabs == TabsPlace.Above && frame.Top - height >= Win.WorkArea(front).Top;
        // Over the title bar, the window's own buttons stay clear.
        var room = frame.Width / scale - (above ? 0 : CaptionButtons);
        var width = GroupLogic.TabWidth(_group.Members.Count, Math.Max(Least, room), Theme.Scaled(Preferred), Theme.Scaled(Least));
        if (Math.Abs(width - _tabWidth) > 0.5)
        {
            _tabWidth = width;
            foreach (Tab tab in _row.Children) tab.Width = width;
        }
        var w = (int)Math.Round(Math.Min(width * _group.Members.Count, Math.Max(Least, room)) * scale);
        var y = above ? frame.Top - height : frame.Top + (int)Math.Round(scale);
        if (!IsVisible) Show();
        Win.SetWindowPos(Handle, IntPtr.Zero, frame.Left, y, w, height, Win.SWP_NOZORDER | Win.SWP_NOACTIVATE | Win.SWP_SHOWWINDOW);
    }

    public void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); }
        catch (InvalidOperationException) { }
    }

    // ------------------------------------------------------------ what the tabs do

    private void Choose(IntPtr hwnd)
    {
        if (_group.Members.Contains(hwnd)) _manager.SwitchTo(_group, hwnd, activate: true);
    }

    private ContextMenu Menu(IntPtr hwnd, FrameworkElement on)
    {
        var menu = new ContextMenu { PlacementTarget = on };
        void Add(string text, Action run, bool enabled = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = enabled };
            item.Click += (_, _) =>
            {
                try { run(); }
                catch (Exception ex) { Log.Error("A window group's menu entry failed", ex); }
            };
            menu.Items.Add(item);
        }
        Add(Loc.Get("GroupsCloseTab"), () => _manager.Close(hwnd));
        Add(Loc.Get("GroupsUngroupTab"), () => _manager.Remove(hwnd, aside: true));
        Add(Loc.Get("GroupsCloseOthers"), () => _manager.CloseOthers(_group, hwnd), _group.Members.Count > 1);
        Add(Loc.Get("GroupsUngroupAll"), () => _manager.Dissolve(_group));
        menu.Items.Add(new Separator());
        Add(Loc.Get("GroupsRename"), () =>
        {
            if (InputDialog.Prompt(Loc.Get("GroupsRenameTitle"), Loc.Get("GroupsRenameMessage"), _group.Name ?? "") is { } name) _manager.Rename(_group, name);
        });
        Add(Loc.Get("GroupsSave"), () =>
        {
            var suggested = _group.Name ?? GroupLogic.FreeName(Loc.Get("GroupsDefaultName"), _manager.Settings.Saved.Select(s => s.Name));
            if (InputDialog.Prompt(Loc.Get("GroupsSaveTitle"), Loc.Get("GroupsSaveMessage"), suggested) is { Length: > 0 } name) _manager.Save(_group, name);
        });
        menu.Items.Add(new Separator());
        var exe = Win.ExeOf(hwnd);
        Add(exe is null ? Loc.Get("GroupsNeverThis") : Loc.Format("GroupsNever", exe), () => _manager.Never(hwnd), exe is not null);
        return menu;
    }

    // ------------------------------------------------------------ a tab

    private sealed class Tab : Border
    {
        private readonly TabStrip _strip;
        private readonly Image _icon = new() { Width = 16, Height = 16, Margin = new Thickness(8, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _close;
        private IntPtr _hwnd;
        private bool _front;
        private Point? _down;
        private bool _dragging;
        /// <summary>The window whose tab is being dragged: as tabs move, this element may show another one.</summary>
        private IntPtr _dragged;

        public Tab(TabStrip strip)
        {
            _strip = strip;
            CornerRadius = new CornerRadius(6, 6, 0, 0);
            Margin = new Thickness(0, 0, 1, 0);
            Cursor = Cursors.Arrow;
            _close = new Button
            {
                Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9,
                Width = 22, Height = 22, Margin = new Thickness(2, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Padding = new Thickness(0),
            };
            _close.Click += (_, _) => _strip._manager.Close(_hwnd);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_title, 1);
            Grid.SetColumn(_close, 2);
            grid.Children.Add(_icon);
            grid.Children.Add(_title);
            grid.Children.Add(_close);
            Child = grid;
            MouseEnter += (_, _) => ShowClose();
            MouseLeave += (_, _) => ShowClose();
        }

        public void Show(IntPtr hwnd, string title, ImageSource? icon, bool front, bool active, double width)
        {
            _hwnd = hwnd;
            _front = front;
            Width = width;
            _title.Text = title;
            _icon.Source = icon;
            _icon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
            var back = active ? Theme.Color(ThemeColor.Accent) : front ? Theme.Color(ThemeColor.Menu) : Theme.Color(ThemeColor.Surface);
            Background = new SolidColorBrush(front ? back : Color.FromArgb(0xE6, back.R, back.G, back.B));
            var text = active ? Theme.Brush(ThemeColor.AccentText) : front ? Theme.Brush(ThemeColor.Text) : Theme.Brush(ThemeColor.Hint);
            _title.Foreground = text;
            _close.Foreground = text;
            _title.FontWeight = front ? FontWeights.SemiBold : FontWeights.Normal;
            ToolTip = title;
            AutomationProperties.SetName(this, title);
            AutomationProperties.SetName(_close, Loc.Format("GroupsCloseNamed", title));
            ShowClose();
        }

        private void ShowClose() => _close.Visibility = _front || IsMouseOver ? Visibility.Visible : Visibility.Hidden;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (e.Handled) return;
            _down = e.GetPosition(_strip);
            _dragging = false;
            _dragged = _hwnd;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_down is not { } down || e.LeftButton != MouseButtonState.Pressed) return;
            var at = e.GetPosition(_strip);
            if (!_dragging && (Math.Abs(at.X - down.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(at.Y - down.Y) > SystemParameters.MinimumVerticalDragDistance))
                _dragging = true;
            if (!_dragging) return;
            if (at.Y < -TearOff || at.Y > _strip.ActualHeight + TearOff)
            {
                // Pulled off the strip: the window leaves the group and moves with the mouse, to be
                // dropped where it should go (on another window or group, or anywhere).
                _down = null;
                _dragging = false;
                ReleaseMouseCapture();
                var hwnd = _dragged;
                _strip._manager.Remove(hwnd, aside: false);
                Win.StartMove(hwnd);
                return;
            }
            var members = _strip._group.Members;
            var from = members.IndexOf(_dragged);
            var to = GroupLogic.TabAt(at.X, _strip._tabWidth, members.Count);
            if (from >= 0 && to >= 0 && from != to) _strip._manager.MoveTab(_strip._group, from, to);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            var clicked = _down is not null && !_dragging;
            _down = null;
            _dragging = false;
            ReleaseMouseCapture();
            if (clicked) _strip.Choose(_hwnd);
            e.Handled = true;
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.ChangedButton == MouseButton.Middle)
            {
                _strip._manager.Close(_hwnd);
                e.Handled = true;
            }
            else if (e.ChangedButton == MouseButton.Right)
            {
                _strip.Menu(_hwnd, this).IsOpen = true;
                e.Handled = true;
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new TabPeer(this);

        /// <summary>For screen readers (and tests): a tab is a button named for its window; invoking it brings the window to the front.</summary>
        private sealed class TabPeer(Tab tab) : FrameworkElementAutomationPeer(tab), IInvokeProvider
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
            protected override string GetClassNameCore() => "HumaGroupTab";
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
            public void Invoke() => tab._strip.Choose(tab._hwnd);
        }
    }
}
