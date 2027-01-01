using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MagicDocks.Models;
using MagicDocks.Services;
using Huma.Core.Widgets;

namespace MagicDocks.Views;

/// <summary>
/// One dock on the screen: its items in a row (or a column, on a side edge). It never takes the
/// focus, so keys an item sends go to the window the user was working in. Drop files on it to add
/// them; right-click it for more.
/// </summary>
internal sealed partial class DockWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_WINDOWPOSCHANGING = 0x46, WM_SETTINGCHANGE = 0x1A, SPI_SETWORKAREA = 0x2F;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    private static readonly IntPtr HWND_TOPMOST = new(-1), HWND_BOTTOM = new(1);
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private readonly DockManager _manager;
    private readonly DockSettings _dock;
    private readonly StackPanel _items = new();
    /// <summary>The grip (on a dock that can be dragged) and the items after it.</summary>
    private readonly DockPanel _content = new() { LastChildFill = true };
    private readonly Border _frame;
    /// <summary>The tabs, like folder tabs on the dock's long edge away from the screen's edge.</summary>
    private readonly StackPanel _tabs = new();
    /// <summary>The frame and its tabs: the dock itself (the rest of the window is room for zoom).</summary>
    private readonly DockPanel _body = new() { LastChildFill = true };
    /// <summary>Text and the hover highlight, readable on the dock's color now.</summary>
    private Brush _text = Brushes.White, _hover = Brushes.Transparent;
    /// <summary>The BeOS decor: the raised edge inside the dock's outline, and its buttons' faces and edges (up, and pressed for the app in front).</summary>
    private readonly Border _bevel;
    private Brush _face = Brushes.Transparent, _facePressed = Brushes.Transparent, _raised = Brushes.Transparent, _sunken = Brushes.Transparent;
    private IntPtr _handle;
    private AppBar? _appBar;
    private NativeMethods.RECT? _placedAt;
    private bool _placing, _hidden = true, _fullScreenApp, _menuOpen, _shown;
    /// <summary>How much of a hidden dock shows at the edge, in device-independent pixels.</summary>
    private const int PeekPixels = 3;
    private readonly System.Windows.Threading.DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    /// <summary>The icons that grow under the pointer (when the dock zooms).</summary>
    private readonly List<FrameworkElement> _icons = new();
    /// <summary>How far icons grow past their buttons under the pointer (0: they don't).</summary>
    private double Growth => DockLook.Growth(_dock.IconSize, _dock.ZoomPercent);
    /// <summary>Where the open windows start among the items' views (-1: none shown), and what they showed.</summary>
    private int _runningStart = -1;
    /// <summary>How many views the open windows take there, with the lines that set them apart.</summary>
    private int _runningCount;
    private string? _runningKey;
    private FrameworkElement? _emptyHint;
    /// <summary>The items' views and their marks for open windows; the pinned items whose app is open, and with which windows.</summary>
    private readonly Dictionary<DockItem, (Border View, StackPanel Marks)> _itemViews = new();
    private readonly Dictionary<DockItem, RunningGroup> _pinnedRunning = new();
    /// <summary>Views of the app in front: highlighted.</summary>
    private readonly HashSet<Border> _activeViews = new();
    /// <summary>Views of apps with a window asking for attention (it flashed): in amber until it's brought forward.</summary>
    private readonly HashSet<Border> _attentionViews = new();
    /// <summary>A window asking for attention: the theme's attention colour (made again with the look).</summary>
    private SolidColorBrush AttentionBrush = MakeAttentionBrush();
    /// <summary>An open app being dragged onto a dock to pin it (drags stay in HUMA).</summary>
    private static RunningGroup? _draggedApp;
    private const string RunningFormat = "HUMA.DockRunning";

    public DockWindow(DockManager manager, DockSettings dock)
    {
        _manager = manager;
        _dock = dock;
        Title = "HUMA dock";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowDrop = true;
        SizeToContent = SizeToContent.Manual;
        Width = Height = 1; // the real size comes from Place

        _content.Children.Add(_grip);
        _layer.Items = _items;
        _content.Children.Add(new Grid { Children = { _items, _layer } });
        _bevel = new Border { Child = _content };
        _frame = new Border { BorderThickness = new Thickness(1), Child = _bevel };
        FollowDrag();
        FollowArranging();
        _frame.MouseRightButtonUp += (_, e) => { OpenMenu(DockMenu()); e.Handled = true; };
        // The frame (with its tabs) sits on the dock's edge; the rest of the window is room for
        // zoomed icons, and clear (clicks go through it to whatever is underneath).
        Panel.SetZIndex(_tabs, 1); // over the frame's outline: the tab shown joins the frame
        _body.Children.Add(_tabs);
        _body.Children.Add(_frame);
        Content = new Grid { Children = { _body } };
        _items.MouseMove += (_, e) => Zoom(e.GetPosition(_items));
        _items.MouseLeave += (_, _) => Zoom(null);

        SourceInitialized += OnSourceInitialized;
        DragOver += OnDragOver;
        DragEnter += OnDragEnter;
        DragLeave += (_, _) => ShowInsert(null);
        MouseEnter += OnMouseEnter;
        MouseLeave += OnMouseLeave;
        _hideTimer.Tick += (_, _) => HideNow();
        PreviewKeyDown += OnKeyboardKey;
        Deactivated += (_, _) => KeyboardOff(giveBack: false); // clicked elsewhere: the keyboard went there
        _manager.TrayChanged += OnTrayChanged;
        DesktopLayer.Changed += Settle;
        Closed += (_, _) =>
        {
            _hideTimer.Stop();
            DesktopLayer.Changed -= Settle;
            DesktopLayer.RemoveDock(_handle);
            _shown = false;
            Rearrange(false);
            EndDrag(keep: false);
            _manager.TrayChanged -= OnTrayChanged;
            _trayArea?.Forget();
            TrayOverflow.CloseNow();
            _appBar?.Dispose(); // the space goes back to windows
        };
        Drop += OnDrop;
        Build();
    }

    /// <summary>The settings changed: the items, the look and the place again.</summary>
    public void Refresh()
    {
        if (_dragging) return; // done when it's let go
        LetGo(keep: false);
        _hidden = _dock.Stays == DockMode.AutoHide && !IsMouseOver && !_arranging && !_broughtForward;
        Build();
        Place();
    }

    /// <summary>
    /// Shows the dock, or hides it (another desktop page or virtual desktop): a hidden dock gives
    /// back the space it reserved.
    /// </summary>
    public void SetShown(bool show)
    {
        if (show == _shown) return;
        _shown = show;
        if (show)
        {
            Show();
            Place();
        }
        else
        {
            Rearrange(false);
            _hideTimer.Stop();
            EndDrag(keep: false);
            WindowPreview.CloseNow();
            _appBar?.Release();
            Hide();
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        HwndSource.FromHwnd(_handle)!.AddHook(WindowHook);
        DesktopLayer.AddDock(_handle);
        Place();
    }

    private IntPtr WindowHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE: // clicked: don't take the focus from the window the user works in
                handled = true;
                return MA_NOACTIVATE;
            case WM_SETTINGCHANGE when (int)wParam == SPI_SETWORKAREA: // what's kept free of the screen changed (heard here: WPF's own event doesn't come)
                Dispatcher.InvokeAsync(Place);
                break;
            case var _ when msg == AppBar.TaskbarCreated:
                _appBar?.Forget(); // a new Explorer: the band is asked for again
                Dispatcher.InvokeAsync(Place);
                break;
            case var _ when msg == AppBar.CallbackMessage:
                if ((int)wParam == AppBar.ABN_POSCHANGED)
                {
                    _appBar?.Invalidate();
                    Dispatcher.InvokeAsync(Place);
                }
                else if ((int)wParam == AppBar.ABN_FULLSCREENAPP)
                {
                    // A program went full screen somewhere, or no longer is: which screens, and what each dock does, is seen to there.
                    Dispatcher.InvokeAsync(_manager.CheckFullScreen);
                }
                break;
            case WM_WINDOWPOSCHANGING when !OnTop:
                // Below windows: whatever moves it in the stack, it goes back down, just above the gardens.
                var flags = (uint)Marshal.ReadInt32(lParam, IntPtr.Size * 2 + 16);
                if ((flags & SWP_NOZORDER) == 0) Marshal.WriteIntPtr(lParam, IntPtr.Size, DesktopLayer.AboveGardens(hwnd));
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Above windows now: unless it stays below them or a program is full screen. Always while
    /// gardens are (peeking), as no garden covers a dock, while its keys are held, and while it or its items are dragged.
    /// </summary>
    private bool OnTop => (_dock.Stays != DockMode.Below && !_fullScreenApp) || DesktopLayer.Raised || _broughtForward || _dragging || _arranging;

    /// <summary>A program fills the dock's screen now (or no longer): it steps behind, unless it stays in front of those.</summary>
    public void SetFullScreen(bool filled)
    {
        var behind = filled && !_dock.StaysOverFullScreen;
        if (_fullScreenApp == behind) return;
        _fullScreenApp = behind;
        Settle();
    }

    /// <summary>Back to its place in the stack, if it isn't there: above windows or just over the gardens, never under one.</summary>
    private void Settle()
    {
        if (_handle == IntPtr.Zero || _placing || !_shown) return;
        var onTop = OnTop;
        if (DesktopLayer.IsTopmost(_handle) == onTop && (onTop ? !DesktopLayer.IsCovered(_handle) : DesktopLayer.IsInPlace(_handle))) return;
        Topmost = onTop;
        NativeMethods.SetWindowPos(_handle, onTop ? HWND_TOPMOST : HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); // not on top: see WindowHook
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Refresh(); // icons drawn for the new scale
    }

    // ------------------------------------------------------------ place

    private bool _placeSoon;

    /// <summary><see cref="Place"/> once the layout settles (however many items changed meanwhile).</summary>
    private void PlaceSoon()
    {
        if (_placeSoon) return;
        _placeSoon = true;
        Dispatcher.InvokeAsync(() =>
        {
            _placeSoon = false;
            Place();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Puts the dock on its screen and edge, as long as its items need (or its share of the edge).</summary>
    public void Place()
    {
        if (_handle == IntPtr.Zero || _placing || _dragging || _moving is not null || !_shown) return;
        _placing = true; // reserving space changes the work area, which asks every dock to place itself again
        try
        {
            var setup = DisplaySetup.Current();
            var monitor = (_dock.Monitor is { } device ? setup.ByDevice(device) : null) ?? setup.Primary;
            _body.Margin = new Thickness(0);
            var horizontal = DockLayout.IsHorizontal(_dock.Edge);
            PushToEnd(0, horizontal);
            var need = Measure(Transform.Identity);
            // More than the edge holds: the items squeezed to fit, as the taskbar's buttons are.
            var edge = (horizontal ? monitor.Work.Width : monitor.Work.Height) / monitor.Scale - EdgeRoom;
            var itemsLength = horizontal ? _items.DesiredSize.Width : _items.DesiredSize.Height;
            if (DockLayout.Squeeze(horizontal ? need.Width : need.Height, itemsLength, edge) is var squeeze and < 1)
                need = Measure(new ScaleTransform(squeeze, squeeze));
            else PushToEnd((horizontal ? monitor.Work.Width : monitor.Work.Height) / monitor.Scale - (horizontal ? need.Width : need.Height) - 1, horizontal);
            var along = (int)Math.Ceiling((horizontal ? need.Width : need.Height) * monitor.Scale);
            var across = (int)Math.Ceiling((horizontal ? need.Height : need.Width) * monitor.Scale);

            _needAlong = along / monitor.Scale;

            NativeMethods.RECT r;
            _band = null;
            if (_dock.Stays == DockMode.Reserve && (_appBar ??= new AppBar(_handle)).Reserve(monitor.Bounds, _dock.Edge, across) is { } band)
            {
                _band = band;
                // Windows keeps the hidden taskbar's band out of app bars: the dock goes over it, to the edge
                // (the band stays registered where Windows put it; the work area counts it right).
                r = DockLayout.Place(Shift(band, _dock.Edge, _manager.TaskbarOffset(monitor.Device, _dock.Edge)), _dock, along, across);
            }
            else
            {
                _appBar?.Release();
                r = DockLayout.Place(monitor, _dock, along, across);
                if (_dock.Stays == DockMode.AutoHide && _hidden)
                    r = DockLayout.Hidden(r, _dock.Edge, Math.Max(2, (int)Math.Round(PeekPixels * monitor.Scale)));
            }

            var frameRect = r;
            _frameAt = r;
            if (!(_dock.Stays == DockMode.AutoHide && _hidden) && ZoomRoom(monitor.Scale) is var room and > 0)
            {
                // Grown icons stick out inwards, and by half their growth at the ends (kept on the screen).
                var ends = room / 2 + 2;
                var b = monitor.Bounds;
                r = _dock.Edge switch
                {
                    DockEdge.Bottom => new NativeMethods.RECT { Left = Math.Max(b.Left, r.Left - ends), Right = Math.Min(b.Right, r.Right + ends), Top = r.Top - room, Bottom = r.Bottom },
                    DockEdge.Top => new NativeMethods.RECT { Left = Math.Max(b.Left, r.Left - ends), Right = Math.Min(b.Right, r.Right + ends), Top = r.Top, Bottom = r.Bottom + room },
                    DockEdge.Left => new NativeMethods.RECT { Left = r.Left, Right = r.Right + room, Top = Math.Max(b.Top, r.Top - ends), Bottom = Math.Min(b.Bottom, r.Bottom + ends) },
                    _ => new NativeMethods.RECT { Left = r.Left - room, Right = r.Right, Top = Math.Max(b.Top, r.Top - ends), Bottom = Math.Min(b.Bottom, r.Bottom + ends) },
                };
            }
            // The dock keeps its place in the (maybe larger) window.
            _body.Margin = horizontal
                ? new Thickness((frameRect.Left - r.Left) / monitor.Scale, 0, (r.Right - frameRect.Right) / monitor.Scale, 0)
                : new Thickness(0, (frameRect.Top - r.Top) / monitor.Scale, 0, (r.Bottom - frameRect.Bottom) / monitor.Scale);

            var onTop = OnTop;
            Topmost = onTop; // if it isn't: just above the gardens (see WindowHook)
            NativeMethods.SetWindowPos(_handle, onTop ? HWND_TOPMOST : HWND_BOTTOM, r.Left, r.Top, r.Width, r.Height, SWP_NOACTIVATE);
            // Windows' app bar bookkeeping only needs to hear of a real move.
            if (_placedAt is not { } was || was.Left != r.Left || was.Top != r.Top || was.Right != r.Right || was.Bottom != r.Bottom) _appBar?.Moved();
            _placedAt = r;
            if (_trayArea is { } tray) Dispatcher.InvokeAsync(tray.Publish, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        finally
        {
            _placing = false;
        }
    }

    /// <summary><paramref name="band"/> moved <paramref name="by"/> pixels towards <paramref name="edge"/>.</summary>
    internal static NativeMethods.RECT Shift(NativeMethods.RECT band, DockEdge edge, int by)
    {
        if (by == 0) return band;
        var (dx, dy) = edge switch { DockEdge.Bottom => (0, by), DockEdge.Top => (0, -by), DockEdge.Left => (-by, 0), _ => (by, 0) };
        return new NativeMethods.RECT { Left = band.Left + dx, Right = band.Right + dx, Top = band.Top + dy, Bottom = band.Bottom + dy };
    }

    /// <summary>Kept free at the ends of an edge the dock fills, in device-independent pixels.</summary>
    private const double EdgeRoom = 8;

    /// <summary>Marks <paramref name="from"/> and everything it's in, up to <paramref name="top"/>, to be measured again.</summary>
    internal static void MarkUp(UIElement from, UIElement top)
    {
        for (DependencyObject? at = from; at is UIElement element; at = VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at))
        {
            element.InvalidateMeasure();
            if (ReferenceEquals(element, top)) return;
        }
    }

    /// <summary>The dock's size with its items drawn through <paramref name="squeeze"/>.</summary>
    private Size Measure(Transform squeeze)
    {
        _items.LayoutTransform = squeeze;
        // Items just changed are only marked on themselves: everything around them is marked too, or the
        // dock keeps its old size (one button too short, cut at both ends) until something else changes.
        MarkUp(_items, _body);
        _tabs.InvalidateMeasure();
        _body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return _body.DesiredSize;
    }

    // ------------------------------------------------------------ the keyboard (Win+number, Win+T, Win+B)

    /// <summary>What a button does when chosen with the keyboard: Enter, Shift+Enter (another one), the menu key.</summary>
    private sealed record KeyActions(Action Press, Action? ShiftPress, Action? Menu);

    private readonly Dictionary<Border, KeyActions> _keyActions = new();
    /// <summary>The button the keyboard is on (-1: the keyboard isn't on the dock), among <see cref="KeyTargets"/>.</summary>
    private int _keyIndex = -1;
    private Border? _keyView;
    private IntPtr _keyReturn;

    /// <summary>The buttons in order: the items and open windows (apps only, for Win+number), then the notification area's.</summary>
    private List<(Border View, KeyActions Actions)> KeyTargets(bool appsOnly)
    {
        var list = new List<(Border, KeyActions)>();
        foreach (var child in _items.Children)
        {
            if (child is Border view && _keyActions.TryGetValue(view, out var actions))
            {
                if (!appsOnly || view.Tag is RunningTag || view.Tag is DockItem { Kind: not DockItemKind.Widget }) list.Add((view, actions));
            }
            else if (!appsOnly && child is Border { Child: TrayArea tray })
            {
                foreach (var (button, press, menu) in tray.KeyTargets()) list.Add((button, new KeyActions(press, null, menu)));
            }
        }
        return list;
    }

    /// <summary>Win+number: the dock's nth app (1 to 10), as a click (with Shift: another one). False: there's none.</summary>
    public bool PressApp(int number, bool shift)
    {
        var apps = KeyTargets(appsOnly: true);
        if (number < 1 || number > apps.Count) return false;
        var actions = apps[number - 1].Actions;
        WindowPreview.CloseNow();
        (shift && actions.ShiftPress is { } another ? another : actions.Press)();
        return true;
    }

    /// <summary>Whether the dock has a notification area (Win+B goes to it).</summary>
    public bool HasTray => _trayArea is not null;

    /// <summary>The keyboard is on the dock (until Esc, a choice, or a click elsewhere).</summary>
    public bool KeyboardActive => _keyIndex >= 0;

    /// <summary>
    /// Win+T: the keyboard on the dock's first button (again: the next one); Win+B: on its notification
    /// area. The window the user was in gets the keyboard back with Esc.
    /// </summary>
    public void KeyboardOn(bool tray)
    {
        if (!_shown) return;
        var targets = KeyTargets(appsOnly: false);
        if (targets.Count == 0) return;
        var index = tray && _trayArea is { } area ? targets.FindIndex(t => t.View.IsDescendantOf(area))
            : _keyIndex >= 0 ? (_keyIndex + 1) % targets.Count : 0;
        if (index < 0) index = 0;
        if (_keyIndex < 0)
        {
            _keyReturn = NativeMethods.GetForegroundWindow();
            var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
            NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex & ~WS_EX_NOACTIVATE));
            Reveal();
            NativeMethods.SetForegroundWindow(_handle);
            Activate();
            Keyboard.Focus(this);
        }
        KeyTo(targets, index);
    }

    private void KeyTo(List<(Border View, KeyActions Actions)> targets, int index)
    {
        if (_keyView is { } old) old.Background = _keyActions.ContainsKey(old) ? Resting(old) : Brushes.Transparent;
        _keyIndex = index;
        _keyView = targets[index].View;
        _keyView.Background = _hover;
        _keyView.BringIntoView();
    }

    /// <summary>The keyboard leaves the dock; <paramref name="giveBack"/>: to the window the user was in.</summary>
    private void KeyboardOff(bool giveBack)
    {
        if (_keyIndex < 0) return;
        _keyIndex = -1;
        if (_keyView is { } view) view.Background = _keyActions.ContainsKey(view) ? Resting(view) : Brushes.Transparent;
        _keyView = null;
        if (_handle != IntPtr.Zero)
        {
            var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
            NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_NOACTIVATE));
        }
        if (giveBack && _keyReturn != IntPtr.Zero && NativeMethods.IsWindow(_keyReturn)) NativeMethods.SetForegroundWindow(_keyReturn);
        _keyReturn = IntPtr.Zero;
        if (_dock.Stays == DockMode.AutoHide && !IsMouseOver) _hideTimer.Start();
    }

    private void OnKeyboardKey(object sender, KeyEventArgs e)
    {
        if (_keyIndex < 0) return;
        var targets = KeyTargets(appsOnly: false);
        if (targets.Count == 0 || _keyView is null)
        {
            KeyboardOff(giveBack: true);
            return;
        }
        var at = Math.Max(0, targets.FindIndex(t => t.View == _keyView));
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        switch (key)
        {
            case Key.Left or Key.Up:
            case Key.Tab when shift:
                KeyTo(targets, (at + targets.Count - 1) % targets.Count);
                break;
            case Key.Right or Key.Down or Key.Tab:
                KeyTo(targets, (at + 1) % targets.Count);
                break;
            case Key.Home:
                KeyTo(targets, 0);
                break;
            case Key.End:
                KeyTo(targets, targets.Count - 1);
                break;
            case Key.Enter or Key.Space:
                var actions = targets[at].Actions;
                KeyboardOff(giveBack: false); // what's chosen takes the keyboard (an app's window, a flyout)
                (shift && actions.ShiftPress is { } another ? another : actions.Press)();
                break;
            case Key.Apps:
            case Key.F10 when shift:
                targets[at].Actions.Menu?.Invoke();
                break;
            case Key.Escape:
                KeyboardOff(giveBack: true);
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    // ------------------------------------------------------------ autohide

    private void OnMouseEnter(object sender, MouseEventArgs e) => Reveal();

    private void OnDragEnter(object sender, DragEventArgs e) => Reveal();

    private void Reveal()
    {
        _hideTimer.Stop();
        if (_dock.Stays != DockMode.AutoHide || !_hidden) return;
        _hidden = false;
        Place();
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_dock.Stays == DockMode.AutoHide) _hideTimer.Start();
    }

    /// <summary>The pointer left a while ago: hidden again, unless it came back or something of the dock is open.</summary>
    private void HideNow()
    {
        _hideTimer.Stop();
        if (_dock.Stays != DockMode.AutoHide || _hidden || _dragging || _arranging || _broughtForward || IsMouseOver) return;
        // Something of this dock is open (another dock's doesn't matter), or an app on it asks for attention: looked at again in a moment.
        if (_menuOpen || _keyIndex >= 0 || WindowPreview.IsOpenOn(this) || TrayOverflow.IsOpenOn(this) || WidgetFlyout.IsOpenOn(this) || _attentionViews.Count > 0)
        {
            _hideTimer.Start();
            return;
        }
        _hidden = true;
        Place();
    }

    // ------------------------------------------------------------ items

    private void Build()
    {
        var horizontal = DockLayout.IsHorizontal(_dock.Edge);
        _items.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        // Filling its edge as a taskbar: from the start; otherwise in the middle of what room there is.
        _items.HorizontalAlignment = LabelsBeside ? HorizontalAlignment.Stretch : _dock.Fills && horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _items.VerticalAlignment = _dock.Fills && !horizontal ? VerticalAlignment.Top : VerticalAlignment.Center;
        _items.Children.Clear();
        _icons.Clear();
        _itemViews.Clear();
        _keyActions.Clear();
        KeyboardOff(giveBack: false);
        _pinnedRunning.Clear();
        _activeViews.Clear();
        _attentionViews.Clear();
        _reportLayers.Clear();
        _trayArea?.Forget();
        _trayArea = null;
        WindowPreview.CloseNow();
        ApplyLook(horizontal);
        ShowGrip(horizontal);
        _emptyHint = null;
        if (_dock.Items.Count == 0) _items.Children.Add(_emptyHint = EmptyHint());
        foreach (var item in _dock.Items)
        {
            var view = item.Kind switch
            {
                DockItemKind.Separator => Separator(horizontal),
                DockItemKind.NotificationArea => TrayView(item),
                DockItemKind.Widget => WidgetView(item),
                _ => ItemView(item),
            };
            view.Tag = item; // where dropped files go is counted in items
            _items.Children.Add(view);
        }
        _runningStart = -1;
        _runningKey = null;
        BuildRunning();
        _tabs.Children.Clear();
        if (ShowsTabs)
            for (var i = 0; i < _dock.Tabs.Count; i++) _tabs.Children.Add(TabView(i, horizontal));
        if (_arranging) Dispatcher.InvokeAsync(ArrangedAgain, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Tabs show once there are two, or the only one has a name.</summary>
    private bool ShowsTabs => _dock.Tabs.Count > 1 || !string.IsNullOrWhiteSpace(_dock.Tabs[0].Name);

    // ------------------------------------------------------------ tabs

    /// <summary>What a dragged tab carries: "dock id|tab index".</summary>
    private const string TabFormat = "HUMA.DockTab";

    private sealed record TabTag(int Index);

    /// <summary>
    /// A tab like a folder's: in its own color, rounded on the side away from the dock and open
    /// towards it. The one shown is taller and joins the dock, which takes its color.
    /// </summary>
    private FrameworkElement TabView(int index, bool horizontal)
    {
        var active = index == _dock.ActiveTab;
        // In the BeOS decor the tab shown is a window's yellow one (unless it has a colour of its own).
        var yellow = Raised && active && DockLook.Color(_dock.Tabs[index].Color) is null;
        var color = yellow ? Theme.Color(ThemeColor.TitleTab) : DockLook.TabColor(_dock, index, ThemeBackground);
        var text = new TextBlock
        {
            Text = DockManager.TabName(_dock, index), FontSize = Theme.Scaled(12), FontWeight = FontWeights.SemiBold,
            Foreground = yellow ? Paint(Theme.Color(ThemeColor.TitleTabText)) : Paint(DockLook.Text(_dock.TextColor, color, Theme.Color(ThemeColor.Text))),
        };
        if (!horizontal)
        {
            // Turned to run along a side edge, its top towards the outside. Its size is fixed first:
            // otherwise WPF fits the name into the dock's narrow width before turning it, and cuts it.
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            text.Width = text.DesiredSize.Width;
            text.Height = text.DesiredSize.Height;
            text.LayoutTransform = new RotateTransform(_dock.Edge == DockEdge.Left ? 90 : -90);
        }
        var r = Math.Min(8, Corners);
        var height = active ? 5 : 2; // across the dock: the one shown stands out
        var inward = active ? 0 : 1; // the one shown has no line where it meets the dock
        var view = new Border
        {
            Child = text, Tag = new TabTag(index), Background = yellow ? Theme.Gradient(Theme.Tint(color, 0.1925), color) : Paint(color, DockOpacity),
            BorderBrush = OutlineBrush(),
            Padding = horizontal ? new Thickness(14, height, 14, height) : new Thickness(height, 14, height, 14),
            Margin = horizontal ? new Thickness(0, 0, 2, 0) : new Thickness(0, 0, 0, 2),
            CornerRadius = _dock.Edge switch
            {
                DockEdge.Bottom => new CornerRadius(r, r, 0, 0), DockEdge.Top => new CornerRadius(0, 0, r, r),
                DockEdge.Left => new CornerRadius(0, r, r, 0), _ => new CornerRadius(r, 0, 0, r),
            },
            BorderThickness = _dock.Edge switch
            {
                DockEdge.Bottom => new Thickness(1, 1, 1, inward), DockEdge.Top => new Thickness(1, inward, 1, 1),
                DockEdge.Left => new Thickness(inward, 1, 1, 1), _ => new Thickness(1, 1, inward, 1),
            },
            // Shorter tabs sit on the dock.
            VerticalAlignment = _dock.Edge switch { DockEdge.Bottom => VerticalAlignment.Bottom, DockEdge.Top => VerticalAlignment.Top, _ => VerticalAlignment.Stretch },
            HorizontalAlignment = _dock.Edge switch { DockEdge.Left => HorizontalAlignment.Left, DockEdge.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Stretch },
            ToolTip = DockManager.TabName(_dock, index),
        };
        if (active) Panel.SetZIndex(view, 1);

        Point? down = null;
        view.MouseLeftButtonDown += (_, e) =>
        {
            down = e.GetPosition(this);
            e.Handled = true;
        };
        view.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            // Dragged: onto another dock (it moves there) or along this one (reordered).
            DragDrop.DoDragDrop(view, new DataObject(TabFormat, $"{_dock.Id}|{index}"), DragDropEffects.Move);
        };
        view.MouseLeftButtonUp += (_, e) =>
        {
            if (down is null) return;
            down = null;
            e.Handled = true;
            _manager.SwitchTab(_dock, index);
        };
        view.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(TabMenu(index));
        };
        return view;
    }

    private ContextMenu TabMenu(int index)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        Add(menu, "DockRenameTab", () =>
        {
            if (Modal(() => InputDialog.Prompt(Loc.Get("DockRenameTab"), Loc.Get("DockRenameTabPrompt"), DockManager.TabName(_dock, index))) is { } name
                && !string.IsNullOrWhiteSpace(name))
                _manager.RenameTab(_dock, index, name);
        });
        menu.Items.Add(ColorMenu(_dock.Tabs[index].Color, ("DockTabColorSame", null), color => _manager.SetTabColor(_dock, index, color)));
        if (_dock.Tabs.Count > 1)
        {
            Add(menu, "DockDeleteTab", () =>
            {
                // Empty: nothing to ask. Otherwise: its items go with it, move to a tab chosen, or it stays.
                if (_dock.Tabs[index].Items.Count == 0) _manager.DeleteTab(_dock, index, moveTo: null);
                else if (Modal(() => DeleteTabDialog.Ask(_dock, index)) is { Delete: true } answer) _manager.DeleteTab(_dock, index, answer.MoveTo);
            });
        }
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(WidgetsEntry());
        Add(menu, "DockNewTab", () => _manager.AddTab(_dock));
        return menu;
    }

    /// <summary>"Add a widget": each kind, put on the tab shown.</summary>
    private MenuItem WidgetsEntry()
    {
        var widgets = new MenuItem { Header = Loc.Get("DockAddWidget") };
        foreach (var kind in Widget.Kinds)
        {
            var entry = new MenuItem { Header = Widget.KindName(kind) };
            entry.Click += (_, _) => _manager.AddWidget(_dock, kind);
            widgets.Items.Add(entry);
        }
        return widgets;
    }

    /// <summary>"Open windows": which ones the dock shows, the choice in use ticked.</summary>
    private MenuItem RunningEntry()
    {
        var entry = new MenuItem { Header = Loc.Get("DockRunning") };
        foreach (var (key, which) in DockManager.RunningChoices)
        {
            var choice = new MenuItem { Header = Loc.Get(key), IsCheckable = true, IsChecked = _dock.RunningWindows == which };
            choice.Click += (_, _) => _manager.SetRunningWindows(_dock, which);
            entry.Items.Add(choice);
        }
        return entry;
    }

    /// <summary>The clock, ticked while the dock has one: a click puts it on or takes it off.</summary>
    private MenuItem ClockEntry()
    {
        var shown = DockManager.HasClock(_dock);
        var clock = new MenuItem { Header = Loc.Get("DockClock"), IsCheckable = true, IsChecked = shown };
        clock.Click += (_, _) => _manager.SetClock(_dock, !shown);
        return clock;
    }

    /// <summary>Another dock (asking where), and this one removed (asking first).</summary>
    private void AddDockEntries(ItemsControl menu)
    {
        var another = new MenuItem { Header = Loc.Get("DockAdd") };
        DockPlaces.Fill(another, _manager);
        menu.Items.Add(another);
        Add(menu, "DockRemoveAsk", () =>
        {
            if (Modal(() => MessageBox.Show(this, Loc.Format("DockConfirmRemove", _dock.Name), Loc.Get("DocksHeading"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel)) == MessageBoxResult.OK)
                _manager.RemoveDock(_dock);
        });
    }

    /// <summary>"This dock", in its items' menus: a full dock has little room of its own to right-click.</summary>
    private MenuItem ThisDock()
    {
        var entry = new MenuItem { Header = Loc.Get("DockThis") };
        entry.Items.Add(RunningEntry());
        entry.Items.Add(ClockEntry());
        entry.Items.Add(WidgetsEntry());
        entry.Items.Add(ArrangeEntry());
        entry.Items.Add(new System.Windows.Controls.Separator());
        AddDockEntries(entry);
        return entry;
    }

    /// <summary>Where a tab dropped at <paramref name="p"/> goes among this dock's tabs (-1: the end).</summary>
    private int TabInsertIndex(Point p)
    {
        var horizontal = _tabs.Orientation == Orientation.Horizontal;
        foreach (FrameworkElement child in _tabs.Children)
        {
            if (child.Tag is not TabTag tab) continue;
            var middle = child.TranslatePoint(new Point(child.ActualWidth / 2, child.ActualHeight / 2), _tabs);
            if (horizontal ? p.X < middle.X : p.Y < middle.Y) return tab.Index;
        }
        return -1;
    }

    private FrameworkElement ItemView(DockItem item)
    {
        var action = DockManager.BuiltInAction(item.Kind) ?? item.Action ?? new HumaAction();
        var icon = item.Kind == DockItemKind.Start ? StartIcon(_dock.IconSize)
            : DockManager.TaskbarButtons.FirstOrDefault(b => b.Kind == item.Kind) is { Glyph: { } glyph } ? Glyph(glyph, _dock.IconSize)
            : ItemIcon(action);
        icon = Centred(Face(icon, () => _pinnedRunning.GetValueOrDefault(item), running: false));
        icon.RenderTransformOrigin = _dock.Edge switch
        {
            DockEdge.Bottom => new Point(0.5, 1), DockEdge.Top => new Point(0.5, 0), DockEdge.Left => new Point(0, 0.5), _ => new Point(1, 0.5),
        };
        icon.RenderTransform = new ScaleTransform(1, 1);
        _icons.Add(icon);
        var marks = Marks(DockLayout.IsHorizontal(_dock.Edge));
        FrameworkElement content = WithMarks(icon, marks);
        if (Labels) content = Labelled(content, HumaActions.Describe(action));
        var view = new Border
        {
            Padding = new Thickness(DockLook.ItemPadding(_dock.IconSize)), Margin = new Thickness(1), CornerRadius = ButtonCorners,
            Background = Brushes.Transparent, Child = content, ToolTip = HumaActions.Describe(action), Tag = item,
        };
        AsRow(view);
        AsButton(view);
        _itemViews[item] = (view, marks);
        view.ToolTipOpening += (_, e) => e.Handled = _pinnedRunning.ContainsKey(item); // the preview shows instead
        view.MouseEnter += (_, _) =>
        {
            view.Background = _hover;
            if (_pinnedRunning.ContainsKey(item)) WindowPreview.Hover(view, () => _pinnedRunning.GetValueOrDefault(item), _dock.Edge, PreviewClosed, Growth);
        };
        view.MouseLeave += (_, _) =>
        {
            view.Background = Resting(view);
            WindowPreview.Leave();
        };
        view.MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle || item.Kind != DockItemKind.Action) return;
            e.Handled = true;
            WindowPreview.CloseNow();
            HumaActions.Run(action); // another one, as a middle-click on the taskbar
        };
        Point? down = null;
        view.MouseLeftButtonDown += (_, e) =>
        {
            down = e.GetPosition(this);
            e.Handled = true;
        };
        view.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            Zoom(null);
            // Dragged: along the dock (reordered) or onto another dock (moved there).
            DragItem(view, item);
        };
        view.MouseLeftButtonUp += (_, e) =>
        {
            if (down is null) return;
            down = null;
            e.Handled = true;
            WindowPreview.CloseNow();
            switch (Modifiers())
            {
                case ClickWith.ShiftCtrl: HumaActions.Run(action, elevated: true); return; // as administrator, as on the taskbar
                case ClickWith.Shift: HumaActions.Run(action); return; // another one, even if open
            }
            open();
        };
        _keyActions[view] = new KeyActions(() => open(), () => HumaActions.Run(action), () => OpenMenu(ItemMenu(item)));
        void open()
        {
            if (_pinnedRunning.TryGetValue(item, out var running))
            {
                _manager.Activate(running); // open already: its windows, as on the taskbar
                return;
            }
            if (item.FolderView != DockFolderView.Window && action.Kind == HumaActionKind.Open && Directory.Exists(action.Target))
            {
                if (FolderPopup.Open(view, action.Target, item.FolderView, _dock.Edge, VisualTreeHelper.GetDpi(this).DpiScaleX, Growth) is { } popup)
                {
                    // Open: an autohide dock stays out meanwhile, as for its menus.
                    _menuOpen = true;
                    popup.Closed += (_, _) =>
                    {
                        _menuOpen = false;
                        if (!IsMouseOver && _dock.Stays == DockMode.AutoHide) _hideTimer.Start();
                    };
                }
            }
            else if (item.Kind == DockItemKind.Start && ScreenRect(view) is { } at) HumaActions.Run(DockManager.StartAction(), new ActionOrigin(at, Side)); // HUMA's Start opens next to it
            else if (ScreenRect(view) is { } from) HumaActions.Run(action, new ActionOrigin(from, Side)); // what it opens (quick settings…) can appear next to it
            else HumaActions.Run(action);
        }
        view.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            // The start button: HUMA's Win+X menu, as a right-click on Windows' Start opens Windows' (Shift: the item's own menu).
            if (item.Kind == DockItemKind.Start && Modifiers() != ClickWith.Shift && HumaActions.Offers(DockManager.QuickLinksCommand) && ScreenRect(view) is { } start)
            {
                HumaActions.Run(new HumaAction { Kind = HumaActionKind.Command, Target = DockManager.QuickLinksCommand }, new ActionOrigin(start, Side));
                return;
            }
            OpenMenu(Modifiers() == ClickWith.Shift && _pinnedRunning.TryGetValue(item, out var running)
                ? WindowsMenu(running) : ItemMenu(item));
        };
        return view;
    }

    // ------------------------------------------------------------ open windows

    /// <summary>Open windows changed: the dock's buttons for them again, if what they show changed.</summary>
    public void RefreshRunning()
    {
        if (_moving is not null || !BuildRunning()) return; // once it's let go
        Place();
        if (_arranging) Dispatcher.InvokeAsync(ArrangedAgain, System.Windows.Threading.DispatcherPriority.Loaded);
        // A window asking for attention brings a hidden dock out until it's seen.
        if (_attentionViews.Count > 0) Reveal();
        else if (_dock.Stays == DockMode.AutoHide && !_hidden && !IsMouseOver) _hideTimer.Start();
    }

    /// <summary>A button's look while the pointer isn't on it: amber if its app asks for attention, highlighted if it's in front.</summary>
    private Brush Resting(Border view) =>
        _attentionViews.Contains(view) ? AttentionBrush : _activeViews.Contains(view) ? Buttons ? _facePressed : _hover : Buttons ? _face : Brushes.Transparent;

    private void Mark(Border view, bool active, bool attention)
    {
        if (active) _activeViews.Add(view);
        else _activeViews.Remove(view);
        if (attention) _attentionViews.Add(view);
        else _attentionViews.Remove(view);
        if (Buttons) view.BorderBrush = active ? _sunken : _raised;
        if (!view.IsMouseOver) view.Background = Resting(view);
    }

    private static SolidColorBrush MakeAttentionBrush()
    {
        var c = Theme.Color(ThemeColor.Attention);
        var brush = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>A preview closed: a dock that hides itself goes once the pointer is off it.</summary>
    private void PreviewClosed()
    {
        if (!IsMouseOver && _dock.Stays == DockMode.AutoHide) _hideTimer.Start();
    }

    /// <summary>The open windows' buttons, after the items (see <see cref="DockLayout.RunningIndex"/>); true if they changed.</summary>
    private bool BuildRunning()
    {
        IReadOnlyList<RunningGroup> groups = Array.Empty<RunningGroup>();
        if (_dock.RunningWindows != DockWindows.None)
        {
            var setup = DisplaySetup.Current();
            var screen = ((_dock.Monitor is { } device ? setup.ByDevice(device) : null) ?? setup.Primary).Device;
            groups = _manager.Running(_dock, screen);
        }
        var foreground = _manager.Foreground;
        // Pinned apps that are open take their windows; the rest are shown after the items.
        var items = _dock.Items.Where(i => _itemViews.ContainsKey(i)).ToList();
        var (pinned, rest) = RunningApps.Split(groups, items.Select(_manager.AppKeyOf).ToList());
        groups = _dock.CombineWindows ? rest : RunningApps.Separate(rest);
        // What the buttons show: titles only matter when they're under the icons (tooltips are read when shown).
        string Describe(RunningGroup? g) => g is null ? "-" : g.Group + ":" + string.Join(",", g.Windows.Select(w =>
            $"{w.Handle}{(w.Minimized ? "m" : "")}{(w.Handle == foreground ? "f" : "")}{(w.Attention ? "a" : "")}{(Labels ? w.Title : "")}"));
        var key = string.Join("|", pinned.Select(Describe)) + "||" + string.Join("|", groups.Select(Describe));
        if (key == _runningKey) return false;
        _runningKey = key;

        var horizontal = DockLayout.IsHorizontal(_dock.Edge);
        for (var i = 0; i < items.Count; i++)
        {
            var (itemView, itemMarks) = _itemViews[items[i]];
            var active = pinned[i]?.Windows.Any(w => w.Handle == foreground) == true;
            if (pinned[i] is { } open) _pinnedRunning[items[i]] = open;
            else _pinnedRunning.Remove(items[i]);
            FillMarks(itemMarks, pinned[i], active, horizontal);
            Mark(itemView, active, pinned[i]?.Windows.Any(w => w.Attention) == true);
        }

        if (_runningStart >= 0)
        {
            foreach (var old in _items.Children.Cast<FrameworkElement>().Skip(_runningStart).Take(_runningCount).ToList())
            {
                _items.Children.Remove(old);
                if (old.Tag is RunningTag { Icon: var icon }) _icons.Remove(icon);
                if (old is Border button)
                {
                    _activeViews.Remove(button);
                    _attentionViews.Remove(button);
                    _keyActions.Remove(button);
                }
            }
            _runningStart = -1;
        }
        if (_emptyHint is not null) _emptyHint.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _reportLayers.RemoveAll(l => l.Running);
        if (groups.Count > 0)
        {
            // Set apart from the items on each side with a line, unless the user put one there.
            var at = DockLayout.RunningIndex(_dock.Items);
            var views = groups.Select(g => RunningView(g, g.Windows.Any(w => w.Handle == foreground), horizontal)).ToList();
            if (at > 0 && _dock.Items[at - 1].Kind != DockItemKind.Separator) views.Insert(0, Separator(horizontal));
            if (at < _dock.Items.Count) views.Add(Separator(horizontal));
            _runningStart = _dock.Items.Count == 0 ? _items.Children.Count : at; // an empty dock has its hint
            _runningCount = views.Count;
            for (var i = 0; i < views.Count; i++) _items.Children.Insert(_runningStart + i, views[i]);
        }
        RefreshReports();
        return true;
    }

    /// <summary>What an open app's button carries (its icon, which zooms).</summary>
    private sealed record RunningTag(RunningGroup Group, FrameworkElement Icon);

    /// <summary>
    /// An app with open windows: the first window's icon, a mark per window (up to three) on the
    /// screen's side, brighter for the app in front.
    /// </summary>
    private FrameworkElement RunningView(RunningGroup group, bool active, bool horizontal)
    {
        var size = _dock.IconSize;
        var first = group.First;
        FrameworkElement icon = WindowApps.Icon(first.Handle, first.AppId, first.ProgramPath, size, VisualTreeHelper.GetDpi(this).DpiScaleX) is { } image
            ? new Image { Source = image, Width = size, Height = size }
            : Glyph("\uE737", size); // a window
        icon = Centred(Face(icon, () => group, running: true));
        icon.RenderTransformOrigin = _dock.Edge switch
        {
            DockEdge.Bottom => new Point(0.5, 1), DockEdge.Top => new Point(0.5, 0), DockEdge.Left => new Point(0, 0.5), _ => new Point(1, 0.5),
        };
        icon.RenderTransform = new ScaleTransform(1, 1);
        _icons.Add(icon);

        var marks = Marks(horizontal);
        FillMarks(marks, group, active, horizontal);
        var stack = WithMarks(icon, marks);
        FrameworkElement content = stack;
        if (Labels) content = Labelled(stack, group.WindowGroup is { } windowGroup ? windowGroup.Name ?? first.Title
            : group.Windows.Count == 1 ? first.Title : WindowApps.Name(first.AppId, first.ProgramPath));
        var view = new Border
        {
            Padding = new Thickness(DockLook.ItemPadding(_dock.IconSize)), Margin = new Thickness(1), CornerRadius = ButtonCorners,
            Background = Brushes.Transparent, Child = content, Tag = new RunningTag(group, icon),
        };
        AsRow(view);
        AsButton(view);
        // No tooltip: the preview shows its windows' titles.
        Mark(view, active, group.Windows.Any(w => w.Attention));
        view.MouseEnter += (_, _) =>
        {
            view.Background = _hover;
            WindowPreview.Hover(view, () => group, _dock.Edge, PreviewClosed, Growth);
        };
        view.MouseLeave += (_, _) =>
        {
            view.Background = Resting(view);
            WindowPreview.Leave();
        };
        view.MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            WindowPreview.CloseNow();
            DockManager.NewWindow(group);
        };
        NativeMethods.POINT? down = null;
        view.MouseLeftButtonDown += (_, e) =>
        {
            // On the screen, not in the dock: the dock may move or grow while the button is held.
            NativeMethods.GetCursorPos(out var at);
            down = at;
            e.Handled = true;
        };
        view.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            NativeMethods.GetCursorPos(out var now);
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance * scale
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance * scale) return;
            down = null;
            Zoom(null);
            WindowPreview.CloseNow();
            // Dragged among the dock's items (or onto another dock): pinned there.
            _draggedApp = group;
            try { DragDrop.DoDragDrop(view, new DataObject(RunningFormat, group.Group), DragDropEffects.Link); }
            finally { _draggedApp = null; }
        };
        view.MouseLeftButtonUp += (_, e) =>
        {
            if (down is null) return;
            down = null;
            e.Handled = true;
            WindowPreview.CloseNow();
            switch (Modifiers())
            {
                case ClickWith.ShiftCtrl: DockManager.NewWindow(group, elevated: true); break;
                case ClickWith.Shift: DockManager.NewWindow(group); break;
                default: _manager.Activate(group); break;
            }
        };
        view.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(Modifiers() == ClickWith.Shift ? WindowsMenu(group) : RunningMenu(group));
        };
        _keyActions[view] = new KeyActions(() => _manager.Activate(group), () => DockManager.NewWindow(group), () => OpenMenu(RunningMenu(group)));
        return view;
    }

    /// <summary>An app's windows (click one to bring it forward), and closing them.</summary>
    private ContextMenu RunningMenu(RunningGroup group)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        if (group.WindowGroup is null) AddRecent(menu, WindowApps.TaskbarAppId(group.First.Handle) ?? group.First.AppId, group.First.ProgramPath);
        menu.Items.Add(new MenuItem
        {
            Header = group.WindowGroup is { } windowGroup ? windowGroup.Name ?? Loc.Get("DockWindowGroup") : WindowApps.Name(group.First.AppId, group.First.ProgramPath),
            IsEnabled = false,
        });
        AddWindows(menu, group);
        if (group.WindowGroup is null) Add(menu, "DockPin", () => _manager.Pin(_dock, group)); // a window group isn't one app
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(menu, "DockMenuSettings", () => HumaSettings.Open(DocksPanel.PageId));
        return menu;
    }

    /// <summary>How many of an app's recent files its menu lists.</summary>
    private const int RecentCount = 8;

    /// <summary>
    /// The app's recent files first, as its jump list on the taskbar has them; opened with the app.
    /// Nothing if it keeps none (many apps keep theirs in lists of their own, which can't be read).
    /// </summary>
    private static void AddRecent(ContextMenu menu, string? appId, string? program)
    {
        // What the user pinned to the app's jump list comes first, as on the taskbar.
        var pinned = JumpLists.Pinned(appId, program);
        if (pinned.Count > 0)
        {
            menu.Items.Add(new MenuItem { Header = Loc.Get("DockPinned"), IsEnabled = false });
            foreach (var task in pinned)
            {
                var run = new MenuItem { Header = task.Title.Replace("_", "__"), ToolTip = task.Path is null ? null : $"{task.Path} {task.Arguments}".Trim() };
                run.Click += (_, _) => JumpLists.Run(task);
                menu.Items.Add(run);
            }
            menu.Items.Add(new System.Windows.Controls.Separator());
        }
        var recent = JumpLists.Recent(appId, program, RecentCount);
        if (recent.Count > 0)
        {
            menu.Items.Add(new MenuItem { Header = Loc.Get("DockRecent"), IsEnabled = false });
            foreach (var entry in recent)
            {
                var open = new MenuItem { Header = entry.Name.Replace("_", "__"), ToolTip = entry.Path };
                open.Click += (_, _) => DockManager.OpenRecent(entry.Path, appId, program);
                menu.Items.Add(open);
            }
            menu.Items.Add(new System.Windows.Controls.Separator());
        }
        AddJumpList(menu, appId, program);
    }

    /// <summary>
    /// The app's own jump-list categories ("Pinned", "Most visited") and its tasks ("New window"),
    /// as the taskbar shows them; nothing if it has none.
    /// </summary>
    private static void AddJumpList(ContextMenu menu, string? appId, string? program)
    {
        foreach (var category in JumpLists.Custom(appId, program))
        {
            menu.Items.Add(new MenuItem { Header = (category.Name ?? Loc.Get("DockTasks")).Replace("_", "__"), IsEnabled = false });
            var shown = 0;
            foreach (var task in category.Items)
            {
                if (task.Separator)
                {
                    if (category.Name is null && shown > 0) menu.Items.Add(new System.Windows.Controls.Separator());
                    continue;
                }
                if (category.Name is not null && shown == RecentCount) break;
                var run = new MenuItem { Header = task.Title.Replace("_", "__"), ToolTip = task.Path is null ? null : $"{task.Path} {task.Arguments}".Trim() };
                run.Click += (_, _) => JumpLists.Run(task);
                menu.Items.Add(run);
                shown++;
            }
            if (menu.Items[^1] is not System.Windows.Controls.Separator) menu.Items.Add(new System.Windows.Controls.Separator());
        }
    }

    /// <summary>
    /// Shift+right-click, as on the taskbar: the window's own menu, or for several, restoring,
    /// minimizing or closing them all.
    /// </summary>
    private ContextMenu WindowsMenu(RunningGroup group)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        if (group.Windows.Count == 1)
        {
            foreach (var entry in WindowMenus.For(group.First)) menu.Items.Add(entry);
            return menu;
        }
        Add(menu, "DockRestoreAll", () =>
        {
            foreach (var window in group.Windows.Where(w => w.Minimized)) WindowApps.Restore(window.Handle);
        });
        Add(menu, "DockMinimizeAll", () =>
        {
            foreach (var window in group.Windows.Where(w => !w.Minimized)) WindowApps.Minimize(window.Handle);
        });
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(menu, "DockCloseAll", () =>
        {
            foreach (var window in group.Windows) WindowApps.Close(window.Handle);
        });
        return menu;
    }

    private enum ClickWith { None, Shift, ShiftCtrl }

    /// <summary>
    /// The keys held with a click. Asked of Windows, not WPF: the dock never has the keyboard, so
    /// WPF's idea of them can be out of date.
    /// </summary>
    private static ClickWith Modifiers()
    {
        const int VK_SHIFT = 0x10, VK_CONTROL = 0x11;
        if (!NativeMethods.IsKeyDown(VK_SHIFT)) return ClickWith.None;
        return NativeMethods.IsKeyDown(VK_CONTROL) ? ClickWith.ShiftCtrl : ClickWith.Shift;
    }

    /// <summary>An app's windows (click one to bring it forward), and closing them.</summary>
    private void AddWindows(ContextMenu menu, RunningGroup group)
    {
        var foreground = _manager.Foreground;
        if (group.Windows.Count == 1)
        {
            // One window: its own menu.
            foreach (var entry in WindowMenus.For(group.First)) menu.Items.Add(entry);
        }
        else
        {
            // Several: each by its title (click to bring it forward), with its own menu inside.
            foreach (var window in group.Windows)
            {
                var entry = new MenuItem
                {
                    Header = string.IsNullOrWhiteSpace(window.Title) ? "\u2014" : window.Title,
                    IsChecked = window.Handle == foreground,
                };
                var bring = new MenuItem { Header = Loc.Get("DockWindowBring"), FontWeight = FontWeights.SemiBold };
                bring.Click += (_, _) => WindowApps.Activate(window.Handle);
                entry.Items.Add(bring);
                foreach (var item in WindowMenus.For(window)) entry.Items.Add(item);
                menu.Items.Add(entry);
            }
            Add(menu, "DockCloseAll", () =>
            {
                foreach (var window in group.Windows) WindowApps.Close(window.Handle);
            });
        }
        Add(menu, "DockNewWindow", () => DockManager.NewWindow(group));
    }

    // ------------------------------------------------------------ the notification area

    private TrayArea? _trayArea;

    /// <summary>The notification area: programs' icons; right-click around them for the item's menu.</summary>
    private FrameworkElement TrayView(DockItem item)
    {
        _trayArea = new TrayArea(_manager, _dock, _text, _hover, menu =>
        {
            OpenMenu(menu);
            return true;
        });
        var view = new Border { Padding = new Thickness(2, 0, 2, 0), Background = Brushes.Transparent, Child = _trayArea, Tag = item };
        view.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(ItemMenu(item));
        };
        return view;
    }

    /// <summary>
    /// A widget (the clock, the volume…): it updates itself while shown; clicked, its flyout opens
    /// (a dock that hides itself stays out meanwhile); dragged, it moves as the other items do.
    /// </summary>
    private FrameworkElement WidgetView(DockItem item)
    {
        var settings = item.Widget ??= new WidgetSettings();
        var widget = Widget.Create(settings, new WidgetLook(_text, _hover, _dock.IconSize, DockLayout.IsHorizontal(_dock.Edge)));
        widget.Margin = new Thickness(1);
        widget.SettingsChanged += () => _manager.Changed(_dock);
        widget.StateChanged += _manager.KeepWidgets;
        widget.MouseEnter += (_, _) => widget.Background = _hover;
        widget.MouseLeave += (_, _) => widget.Background = Brushes.Transparent;
        Point? down = null;
        widget.MouseLeftButtonDown += (_, e) =>
        {
            down = e.GetPosition(this);
            e.Handled = true;
        };
        widget.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            WidgetFlyout.CloseNow();
            DragItem(widget, item);
        };
        widget.MouseLeftButtonUp += (_, e) =>
        {
            if (down is null) return;
            down = null;
            e.Handled = true;
            WindowPreview.CloseNow();
            widget.Open();
            if (WidgetFlyout.IsOpen) WatchFlyout();
        };
        widget.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            openMenu();
        };
        widget.SizeChanged += (_, e) =>
        {
            // A face that grows or shrinks once shown (a timer started, the weather arrived): the dock's length follows.
            if (e.PreviousSize.Width > 0 && (DockLayout.IsHorizontal(_dock.Edge) ? e.WidthChanged : e.HeightChanged)) PlaceSoon();
        };
        _keyActions[widget] = new KeyActions(() =>
        {
            widget.Open();
            if (WidgetFlyout.IsOpen) WatchFlyout();
        }, null, openMenu);
        return widget;

        void openMenu()
        {
            var menu = new ContextMenu { PlacementTarget = this };
            menu.Items.Add(new MenuItem { Header = Widget.KindName(settings.Kind), IsEnabled = false });
            widget.AddOptions(menu);
            menu.Items.Add(new System.Windows.Controls.Separator());
            Add(menu, "DockMenuRemoveItem", () => _manager.RemoveItem(_dock, item));
            menu.Items.Add(ArrangeEntry());
            menu.Items.Add(ThisDock());
            Add(menu, "DockMenuSettings", () => HumaSettings.Open(DocksPanel.PageId));
            OpenMenu(menu);
        }
    }

    /// <summary>Opens the flyout of the widget <paramref name="item"/> (on the tab shown), as a click does: from a search.</summary>
    public void OpenWidget(DockItem item)
    {
        if (_keyActions.Keys.OfType<Widget>().FirstOrDefault(w => w.Settings == item.Widget) is not { } widget) return;
        Reveal();
        WindowPreview.CloseNow();
        widget.Open();
        if (WidgetFlyout.IsOpen) WatchFlyout();
    }

    /// <summary>A widget's flyout is open: an autohide dock stays out until it closes and the pointer is off the dock.</summary>
    private void WatchFlyout()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (WidgetFlyout.IsOpen) return;
            timer.Stop();
            if (!IsMouseOver && _dock.Stays == DockMode.AutoHide) _hideTimer.Start();
        };
        timer.Start();
    }

    private void OnTrayChanged()
    {
        if (_trayArea is not { } tray) return;
        tray.Refresh();
        if (tray.CountChanged) Place(); // more or fewer icons: the dock's length changes
    }

    // ------------------------------------------------------------ progress and badges

    /// <summary>Over each icon that may have windows: a layer for their progress and badge, and whose windows they are.</summary>
    private readonly List<(Grid Layer, Func<RunningGroup?> Group, bool Running)> _reportLayers = new();

    /// <summary>What each layer shows now: a layer is drawn again only when that changes (programs report often).</summary>
    private readonly ConditionalWeakTable<Grid, object> _reportShown = new();

    // Programs' progress on their icons, in the theme's colors.
    private static SolidColorBrush ProgressNormal => Theme.Brush(ThemeColor.Progress);
    private static SolidColorBrush ProgressPaused => Theme.Brush(ThemeColor.ProgressPaused);
    private static SolidColorBrush ProgressError => Theme.Brush(ThemeColor.ProgressError);
    private static SolidColorBrush ProgressTrack => Theme.Brush(ThemeColor.ProgressTrack);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>An icon in the middle of its button, its own size even on a dock its other items make thicker: it grows from its own foot.</summary>
    private static FrameworkElement Centred(FrameworkElement icon)
    {
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }

    /// <summary>The icon with a layer over it for its windows' progress and badge (filled by <see cref="RefreshReports"/>).</summary>
    private FrameworkElement Face(FrameworkElement icon, Func<RunningGroup?> group, bool running)
    {
        if (_dock.RunningWindows == DockWindows.None) return icon;
        var layer = new Grid { IsHitTestVisible = false };
        _reportLayers.Add((layer, group, running));
        return new Grid { Children = { icon, layer } };
    }

    /// <summary>Programs' progress and badges drawn over their icons (nothing when not wanted).</summary>
    public void RefreshReports()
    {
        var reports = _manager.Reports;
        var size = _dock.IconSize;
        foreach (var (layer, groupOf, _) in _reportLayers)
        {
            TaskbarProgress? progress = null;
            ImageSource? badge = null;
            if (reports is not null && groupOf() is { } group)
            {
                // As on the taskbar: the first window with progress, the first with a badge.
                progress = group.Windows.Select(w => reports.Progress(w.Handle)).FirstOrDefault(p => p is not null);
                badge = group.Windows.Select(w => reports.Badge(w.Handle)).FirstOrDefault(b => b is not null);
            }
            var shows = (progress, badge, size);
            if (_reportShown.TryGetValue(layer, out var was) && Equals(was, shows)) continue;
            _reportShown.AddOrUpdate(layer, shows);
            layer.Children.Clear();
            if (progress is not null) layer.Children.Add(ProgressBar(progress, size));
            if (badge is not null)
                layer.Children.Add(new Image
                {
                    Source = badge, Width = Math.Round(size * 0.45), Height = Math.Round(size * 0.45),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, progress is null ? 0 : ProgressHeight(size) + 1), // above the bar
                });
        }
    }

    private static double ProgressHeight(int size) => Math.Max(size < 24 ? 2 : 4, Math.Round(size / 9.0));

    /// <summary>A bar along the icon's foot: how far, in the state's colour; one that pulses when the program can't tell.</summary>
    private static FrameworkElement ProgressBar(TaskbarProgress progress, int size)
    {
        var height = ProgressHeight(size);
        var full = size * 0.84;
        var fill = new Border
        {
            CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left,
            Background = progress.State switch
            {
                TaskbarProgressState.Error => ProgressError, TaskbarProgressState.Paused => ProgressPaused, _ => ProgressNormal,
            },
            Width = progress.State == TaskbarProgressState.Indeterminate ? full : Math.Max(height, full * progress.Value),
        };
        if (progress.State == TaskbarProgressState.Indeterminate)
            fill.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.3, 1, TimeSpan.FromSeconds(0.8))
            {
                AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
            });
        return new Border
        {
            Height = height, Width = full, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(height / 2), Background = ProgressTrack, Child = fill,
        };
    }

    /// <summary>How far the marks sit out from the icon, into the item's padding (on the screen's side).</summary>
    private double MarksOut => DockLook.ItemPadding(_dock.IconSize);

    private double MarkThickness => DockLook.MarkThickness(_dock.IconSize);

    /// <summary>
    /// Where marks for open windows go: on the screen's side of the icon, in the item's padding, a
    /// pixel apart from it so they never cover it. They take no room of their own, so every icon
    /// (and its hover square) stays centred across the dock, with or without marks.
    /// </summary>
    private StackPanel Marks(bool horizontal) => new()
    {
        Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
        HorizontalAlignment = _dock.Edge switch { DockEdge.Left => HorizontalAlignment.Left, DockEdge.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center },
        VerticalAlignment = _dock.Edge switch { DockEdge.Top => VerticalAlignment.Top, DockEdge.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Center },
        Height = horizontal ? MarkThickness : double.NaN, Width = horizontal ? double.NaN : MarkThickness,
        Margin = _dock.Edge switch
        {
            DockEdge.Bottom => new Thickness(0, 0, 0, -MarksOut), DockEdge.Top => new Thickness(0, -MarksOut, 0, 0),
            DockEdge.Left => new Thickness(-MarksOut, 0, 0, 0), _ => new Thickness(0, 0, -MarksOut, 0),
        },
        Visibility = _dock.RunningWindows == DockWindows.None ? Visibility.Collapsed : Visibility.Visible,
        IsHitTestVisible = false,
    };

    /// <summary>An icon with its marks beside it, on the screen's side.</summary>
    /// <summary>Each item a row with its name beside its icon: asked for, and the dock upright.</summary>
    private bool LabelsBeside => _dock.LabelsBeside && !DockLayout.IsHorizontal(_dock.Edge);

    private bool Labels => _dock.ShowLabels || LabelsBeside;

    /// <summary>An item's face with its name: under it, or (rows) beside it.</summary>
    private FrameworkElement Labelled(FrameworkElement face, string text)
    {
        var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = _text };
        if (LabelsBeside)
        {
            label.FontSize = Theme.FontSize;
            label.MaxWidth = Math.Max(120, _dock.IconSize * 4);
            label.Margin = new Thickness(7, 0, 6, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            var row = new System.Windows.Controls.DockPanel { LastChildFill = true };
            row.Children.Add(face);
            row.Children.Add(label);
            return row;
        }
        label.FontSize = Theme.Scaled(11);
        label.MaxWidth = _dock.IconSize + 28;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        // Under the icon; on a bottom dock the open-window marks are there too, so a little further down.
        label.Margin = new Thickness(0, _dock.Edge == DockEdge.Bottom && _dock.RunningWindows != DockWindows.None ? MarksOut + 1 : 2, 0, 0);
        return new StackPanel { Children = { face, label } };
    }

    /// <summary>
    /// Rows run the dock's whole width, names to the left; in the Haiku decor they're square, each
    /// with a line under it, as the Deskbar's are.
    /// </summary>
    private void AsRow(Border view)
    {
        if (!LabelsBeside) return;
        view.HorizontalAlignment = HorizontalAlignment.Stretch;
        view.Padding = new Thickness(4, 2, 4, 2);
        if (!Raised) return;
        view.Margin = new Thickness(0);
        view.CornerRadius = new CornerRadius(0);
        view.BorderThickness = new Thickness(0, 0, 0, 1);
        view.BorderBrush = new SolidColorBrush(Theme.Tint(Theme.Color(ThemeColor.Menu), Theme.Darken1));
    }

    /// <summary>Docks of raised buttons: the BeOS decor's, and the Classic one's (with bevels: the first Macs had none).</summary>
    private static bool Raised => Theme.Decor == ThemeDecor.Haiku || (Theme.Decor == ThemeDecor.Classic && Theme.Bevelled);

    private static bool Glossy => Theme.Decor == ThemeDecor.Glossy;

    /// <summary>In the BeOS decor a dock's items are its raised grey buttons, the app in front's pressed (rows have their own look: <see cref="AsRow"/>).</summary>
    private bool Buttons => Raised && !LabelsBeside;

    private void AsButton(Border view)
    {
        if (!Buttons) return;
        view.BorderThickness = new Thickness(1);
        view.BorderBrush = _raised;
        view.CornerRadius = new CornerRadius(0);
        view.Padding = new Thickness(Math.Max(0, view.Padding.Left - 1)); // the edge takes the padding's place: the dock keeps its size
        view.Background = Resting(view);
    }

    private FrameworkElement WithMarks(FrameworkElement icon, StackPanel marks) => new Grid { Children = { icon, marks } };

    /// <summary>A mark per open window (up to three); one long one for an app in front with one window.</summary>
    private void FillMarks(StackPanel marks, RunningGroup? group, bool active, bool horizontal)
    {
        marks.Children.Clear();
        marks.Opacity = active ? 1 : 0.55;
        if (group is null) return;
        for (var i = 0; i < Math.Min(3, group.Windows.Count); i++)
        {
            // Three of them (and the long one) no wider than a small icon.
            var along = active && group.Windows.Count == 1 ? Math.Min(12, _dock.IconSize * 0.6) : Math.Min(4, _dock.IconSize / 6.0);
            marks.Children.Add(new Border
            {
                Width = horizontal ? along : MarkThickness, Height = horizontal ? MarkThickness : along, CornerRadius = new CornerRadius(Raised ? 0 : MarkThickness / 2),
                Margin = horizontal ? new Thickness(along / 4, 0, along / 4, 0) : new Thickness(0, along / 4, 0, along / 4), Background = _text,
            });
        }
    }

    private FrameworkElement ItemIcon(HumaAction action)
    {
        var size = _dock.IconSize;
        if (action.Kind is HumaActionKind.Open or HumaActionKind.Run && ShellIcon(action.Target, size) is { } image)
            return new Image { Source = image, Width = size, Height = size };
        var glyph = action.Kind switch
        {
            HumaActionKind.Keys => "\uE765",    // keyboard
            HumaActionKind.Command when action.Target == ShellPanels.QuickSettingsCommand => "\uE9E9", // sliders
            HumaActionKind.Command => "\uE945", // lightning
            _ => "\uE8A5",                      // document
        };
        return Glyph(glyph, size);
    }

    /// <summary>Where an element of the dock is on the screen, in pixels; null if it isn't shown.</summary>
    private static Rect? ScreenRect(FrameworkElement element)
    {
        if (!element.IsVisible || PresentationSource.FromVisual(element) is null) return null;
        return new Rect(element.PointToScreen(new Point(0, 0)), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
    }

    /// <summary>The screen edge the dock is on, as actions are told it.</summary>
    private Dock Side => _dock.Edge switch { DockEdge.Top => Dock.Top, DockEdge.Left => Dock.Left, DockEdge.Right => Dock.Right, _ => Dock.Bottom };

    /// <summary>The dock's start button on the screen; null if it has none (or the dock is out of sight).</summary>
    internal ActionOrigin? StartButton() => Button(item => item.Kind == DockItemKind.Start);

    /// <summary>The dock's button that runs <paramref name="command"/> on the screen; null if it has none (or the dock is out of sight).</summary>
    internal ActionOrigin? CommandButton(string command) => Button(item => item.Kind == DockItemKind.Action
        && item.Action is { Kind: HumaActionKind.Command } action && string.Equals(action.Target, command, StringComparison.OrdinalIgnoreCase));

    private ActionOrigin? Button(Func<DockItem, bool> which)
    {
        if (!IsVisible) return null;
        foreach (var (item, (view, _)) in _itemViews)
            if (which(item) && ScreenRect(view) is { } rect) return new ActionOrigin(rect, Side);
        return null;
    }

    /// <summary>The start button's icon: four squares.</summary>
    private FrameworkElement StartIcon(int size)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Width = size * 0.55, Height = size * 0.55 };
        for (var i = 0; i < 4; i++)
        {
            var square = new Border { Margin = new Thickness(size * 0.025), CornerRadius = new CornerRadius(size * 0.02) };
            square.Background = _text;
            grid.Children.Add(square);
        }
        return new Grid { Width = size, Height = size, Children = { grid } };
    }

    private ImageSource? ShellIcon(string target, int size) => ShellPicture(target, size, VisualTreeHelper.GetDpi(this).DpiScaleX);

    /// <summary>A file's, folder's or program's icon; null if it has none.</summary>
    internal static ImageSource? ShellPicture(string target, int size, double scale)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        try
        {
            return ShellInfo.Icon(ShellInfo.Describe(target).IconIndex, size, scale);
        }
        catch (Exception)
        {
            return null; // gone, or not a file (a web address): the generic glyph instead
        }
    }

    private FrameworkElement Glyph(string glyph, int size)
    {
        var text = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = size * 0.6,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        text.Foreground = _text;
        return new Grid { Width = size, Height = size, Children = { text } };
    }

    private FrameworkElement Separator(bool horizontal)
    {
        var room = Math.Clamp(_dock.IconSize / 5.0, 2, 6);
        var line = new Border
        {
            Width = horizontal ? 1 : _dock.IconSize * 0.7, Height = horizontal ? _dock.IconSize * 0.7 : 1,
            Margin = horizontal ? new Thickness(room, 0, room, 0) : new Thickness(0, room, 0, room),
        };
        if (Raised)
        {
            // Etched: a dark line and a light one.
            var body = DockLook.Body(_dock, _dock.ActiveTab, ThemeBackground);
            line.BorderThickness = horizontal ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
            line.BorderBrush = Paint(Theme.Tint(body, Theme.Darken2));
            line.Background = Paint(Theme.Tint(body, Theme.Lighten2));
            if (horizontal) line.Width = 2;
            else line.Height = 2;
            return line;
        }
        line.Background = _text;
        line.Opacity = 0.35;
        return line;
    }

    /// <summary>An empty dock: a "+" to add something, and a hint that files can be dropped.</summary>
    private FrameworkElement EmptyHint()
    {
        var view = new Border
        {
            Padding = new Thickness(DockLook.ItemPadding(_dock.IconSize)), CornerRadius = ButtonCorners, Background = Brushes.Transparent,
            Child = Glyph("\uE710", _dock.IconSize), ToolTip = Loc.Get("DockEmptyHint"),
        };
        view.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            PickItems();
        };
        return view;
    }

    // ------------------------------------------------------------ menus

    /// <summary>Opens a menu of the dock; an autohide dock stays out while it's open.</summary>
    private void OpenMenu(ContextMenu menu)
    {
        if (MenuFocus.Open(menu, _handle, () =>
            {
                _menuOpen = false;
                if (!IsMouseOver && _dock.Stays == DockMode.AutoHide) _hideTimer.Start();
            }))
            _menuOpen = true;
    }

    private ContextMenu DockMenu()
    {
        var menu = new ContextMenu { PlacementTarget = this };
        Add(menu, "DockMenuAdd", PickItems);
        Add(menu, "DockMenuAddAction", AddAction);
        Add(menu, "DockAddSeparator", () => _manager.AddSeparator(_dock));
        if (!_dock.Items.Any(i => i.Kind == DockItemKind.Start)) Add(menu, "DockAddStart", () => _manager.AddStart(_dock));
        var missing = DockManager.TaskbarButtons.Select(b => (Kind: b.Kind, Name: b.Name))
            .Append((Kind: DockItemKind.NotificationArea, Name: "DockNotificationArea"))
            .Where(b => !_dock.Items.Any(i => i.Kind == b.Kind)).ToList();
        if (missing.Count > 0)
        {
            var buttons = new MenuItem { Header = Loc.Get("DockAddTaskbarButton") };
            foreach (var button in missing)
            {
                var entry = new MenuItem { Header = Loc.Get(button.Name) };
                entry.Click += (_, _) => _manager.AddTaskbarButton(_dock, button.Kind);
                buttons.Items.Add(entry);
            }
            menu.Items.Add(buttons);
        }
        menu.Items.Add(RunningEntry());
        menu.Items.Add(ClockEntry());
        menu.Items.Add(WidgetsEntry());
        Add(menu, "DockNewTab", () => _manager.AddTab(_dock));
        menu.Items.Add(ColorMenu(_dock.Background, ("DockColorAuto", "auto"), color =>
        {
            _dock.Background = color ?? "auto";
            _manager.Changed(_dock);
        }));
        menu.Items.Add(new System.Windows.Controls.Separator());
        var fills = new MenuItem { Header = Loc.Get("DockMenuFullEdge"), IsCheckable = true, IsChecked = _dock.Fills };
        fills.Click += (_, _) => _manager.SetFullEdge(_dock, !_dock.Fills);
        menu.Items.Add(fills);
        menu.Items.Add(ArrangeEntry());
        menu.Items.Add(MovableEntry());
        AddDockEntries(menu);
        Add(menu, "DockMenuSettings", () => HumaSettings.Open(DocksPanel.PageId));
        return menu;
    }

    private ContextMenu ItemMenu(DockItem item)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        if (_pinnedRunning.TryGetValue(item, out var running))
            AddRecent(menu, WindowApps.TaskbarAppId(running.First.Handle) ?? running.First.AppId, running.First.ProgramPath);
        else if (_manager.AppKeyOf(item) is { } app)
            AddRecent(menu, app.AppId, app.Program);
        if (running is not null)
        {
            AddWindows(menu, running);
            menu.Items.Add(new System.Windows.Controls.Separator());
        }
        if (item.Action is { Kind: HumaActionKind.Open or HumaActionKind.Run } action
            && (File.Exists(action.Target) || Directory.Exists(action.Target)))
            Add(menu, "DockMenuOpenLocation", () => DockManager.OpenLocation(item));
        if (item.Kind == DockItemKind.Action)
            Add(menu, "DockMenuEdit", () =>
            {
                if (Modal(() => ActionEditor.Edit(item.Action)) is { } edited) _manager.UpdateAction(_dock, item, edited);
            });
        if (item.Action is { Kind: HumaActionKind.Open } folder && Directory.Exists(folder.Target))
        {
            var showAs = new MenuItem { Header = Loc.Get("DockShowAs") };
            foreach (var (view, key) in new[] { (DockFolderView.Window, "DockShowWindow"), (DockFolderView.Stack, "DockShowStack"), (DockFolderView.Grid, "DockShowGrid") })
            {
                var choice = new MenuItem { Header = Loc.Get(key), IsCheckable = true, IsChecked = item.FolderView == view };
                choice.Click += (_, _) => _manager.SetFolderView(_dock, item, view);
                showAs.Items.Add(choice);
            }
            menu.Items.Add(showAs);
        }
        Add(menu, "DockMenuRemoveItem", () => _manager.RemoveItem(_dock, item));
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(menu, "DockMenuAdd", PickItems);
        menu.Items.Add(ArrangeEntry());
        menu.Items.Add(MovableEntry());
        menu.Items.Add(ThisDock());
        Add(menu, "DockMenuSettings", () => HumaSettings.Open(DocksPanel.PageId));
        return menu;
    }

    private static void Add(ItemsControl menu, string key, Action click)
    {
        var entry = new MenuItem { Header = Loc.Get(key) };
        entry.Click += (_, _) => click();
        menu.Items.Add(entry);
    }

    private void AddAction()
    {
        if (Modal(() => ActionEditor.Edit()) is { } action) _manager.AddAction(_dock, action);
    }

    private void PickItems()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, DereferenceLinks = false, Title = Loc.Get("DockMenuAdd") };
        if (Modal(() => dialog.ShowDialog()) == true) _manager.AddItems(_dock, dialog.FileNames);
    }

    // ------------------------------------------------------------ dropping files

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var at = e.GetPosition(_items);
        var outside = !e.Data.GetDataPresent(RunningFormat) && !e.Data.GetDataPresent(TabFormat) && !e.Data.GetDataPresent(ItemFormat);
        if (outside && RunningAt(at) is { } open)
        {
            // Held over an open app's button: its window comes forward, to drop into it (as on the taskbar).
            WaitToBringForward(open.Group, open.Button);
            if (open.Button) // its own button takes nothing: the window does
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }
        }
        else WaitToBringForward(null, false);
        var onto = outside ? ItemAt(at) : null; // files may open with the item they're on
        e.Effects = e.Data.GetDataPresent(RunningFormat) ? (InRunning(e.GetPosition(_items)) ? DragDropEffects.None : DragDropEffects.Link)
            : e.Data.GetDataPresent(TabFormat) || e.Data.GetDataPresent(ItemFormat) ? DragDropEffects.Move
            : !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None
            : FileEffect(e.AllowedEffects, onto is not null && DockManager.OpensFiles(onto));
        ShowInsert(e.Effects == DragDropEffects.None || e.Data.GetDataPresent(TabFormat) || onto is not null && DockManager.OpensFiles(onto) ? null : InsertIndex(at));
        e.Handled = true;
    }

    /// <summary>
    /// What dropping files does, among what their source allows: a link when added to the dock, a
    /// copy when a program opens them; the other one if the source doesn't allow it. Never a move:
    /// the source would delete the files afterwards.
    /// </summary>
    internal static DragDropEffects FileEffect(DragDropEffects allowed, bool openWith)
    {
        var first = openWith ? DragDropEffects.Copy : DragDropEffects.Link;
        var second = openWith ? DragDropEffects.Link : DragDropEffects.Copy;
        return (allowed & first) != 0 ? first : (allowed & second) != 0 ? second : DragDropEffects.None;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        ShowInsert(null);
        if (e.Data.GetDataPresent(RunningFormat))
        {
            // Among the items (or on another dock): pinned there. Back among the open apps: nothing.
            if (_draggedApp is { } app && !InRunning(e.GetPosition(_items))) _manager.Pin(_dock, app, InsertIndex(e.GetPosition(_items)));
            e.Handled = true;
            return;
        }
        if (e.Data.GetData(TabFormat) is string tab && tab.Split('|') is [var dockId, var number]
            && _manager.Find(dockId) is { } from && int.TryParse(number, out var index))
        {
            _manager.MoveTab(from, index, _dock, TabInsertIndex(e.GetPosition(_tabs)));
            e.Handled = true;
            return;
        }
        if (e.Data.GetData(ItemFormat) is string dragged && dragged.Split('|') is [var fromId, var position]
            && _manager.Find(fromId) is { } source && int.TryParse(position, out var itemIndex))
        {
            _manager.MoveItem(source, itemIndex, _dock, InsertIndex(e.GetPosition(_items)));
            e.Handled = true;
            return;
        }
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        if (ItemAt(e.GetPosition(_items)) is { } program && DockManager.OpensFiles(program))
        {
            HumaActions.Run(DockManager.OpenWith(program, paths));
            e.Handled = true;
            return;
        }
        _manager.AddItems(_dock, paths, InsertIndex(e.GetPosition(_items)));
        e.Handled = true;
    }

    /// <summary>How long something dragged from elsewhere rests on an open app's button before its window comes forward.</summary>
    private static readonly TimeSpan BringForwardAfter = TimeSpan.FromMilliseconds(600);
    private object? _dragTarget;
    private DateTime _dragSince, _dragLast;
    private bool _dragDone;

    /// <summary>
    /// Called on every DragOver (Windows repeats it while the pointer rests): once the pointer has
    /// stayed <see cref="BringForwardAfter"/> on the same open app, its window comes forward.
    /// </summary>
    private void WaitToBringForward(RunningGroup? group, bool button)
    {
        var now = DateTime.UtcNow;
        object? target = group is null ? null : button ? group.Group : (object)("item:" + group.Group);
        if (!Equals(target, _dragTarget) || now - _dragLast > TimeSpan.FromMilliseconds(400))
        {
            _dragTarget = target;
            _dragSince = now;
            _dragDone = false;
        }
        _dragLast = now;
        if (group is null || _dragDone || now - _dragSince < BringForwardAfter) return;
        _dragDone = true;
        WindowPreview.CloseNow();
        _manager.BringForward(group);
    }

    /// <summary>The open app under <paramref name="p"/>: an open app's own button, or a pinned item with windows open.</summary>
    private (RunningGroup Group, bool Button)? RunningAt(Point p)
    {
        foreach (FrameworkElement child in _items.Children)
        {
            var corner = child.TranslatePoint(new Point(0, 0), _items);
            if (!new Rect(corner, new Size(child.ActualWidth, child.ActualHeight)).Contains(p)) continue;
            return child.Tag switch
            {
                RunningTag tag => (tag.Group, true),
                DockItem item when _pinnedRunning.TryGetValue(item, out var group) => (group, false),
                _ => null,
            };
        }
        return null;
    }

    /// <summary>What a dragged item carries: "dock id|item index" (in the tab shown).</summary>
    private const string ItemFormat = "HUMA.DockItem";

    /// <summary>The item under <paramref name="p"/>, if any.</summary>
    private DockItem? ItemAt(Point p)
    {
        foreach (FrameworkElement child in _items.Children)
        {
            if (child.Tag is not DockItem item) continue;
            var corner = child.TranslatePoint(new Point(0, 0), _items);
            if (new Rect(corner, new Size(child.ActualWidth, child.ActualHeight)).Contains(p)) return item;
        }
        return null;
    }

    // ------------------------------------------------------------ look and zoom

    private void ApplyLook(bool horizontal)
    {
        var body = DockLook.Body(_dock, _dock.ActiveTab, ThemeBackground);
        // Filling its edge as a taskbar: square, with a line only on its inner side.
        _frame.CornerRadius = new CornerRadius(Corners);
        _frame.BorderThickness = !_dock.Fills ? new Thickness(1) : _dock.Edge switch
        {
            DockEdge.Bottom => new Thickness(0, 1, 0, 0), DockEdge.Top => new Thickness(0, 0, 0, 1),
            DockEdge.Left => new Thickness(0, 0, 1, 0), _ => new Thickness(1, 0, 0, 0),
        };
        // The BeOS decor: a dark outline with a raised edge inside it, as its windows and menus have (in the padding's place).
        _bevel.BorderThickness = new Thickness(Raised ? 1 : 0);
        _frame.Padding = new Thickness(0);
        _bevel.Padding = new Thickness(Math.Max(0, DockLook.FramePadding(_dock.IconSize) - _bevel.BorderThickness.Left));
        _frame.Background = Glossy ? Theme.Gel(body, upright: !horizontal, DockOpacity) : Paint(body, DockOpacity);
        _frame.BorderBrush = OutlineBrush();
        if (Raised)
        {
            _face = Theme.Gradient(Theme.Tint(body, Theme.Lighten1), Theme.Tint(body, 1.02));
            _facePressed = Theme.Gradient(Theme.Tint(body, Theme.Darken2), Theme.Tint(body, Theme.Darken1));
            _raised = Theme.Split(Theme.Tint(body, Theme.Lighten2), Theme.Tint(body, Theme.Darken3));
            _sunken = Theme.Split(Theme.Tint(body, Theme.Darken4), Theme.Tint(body, Theme.Lighten1));
            _bevel.BorderBrush = Theme.Split(Theme.Tint(body, Theme.Lighten2), Theme.Tint(body, Theme.Darken2));
            if (Theme.Decor == ThemeDecor.Classic) // flat faces, a harder edge; the app in front's lighter, as Windows 95's
            {
                (_face, _facePressed) = (Paint(body), Paint(Theme.Mix(body, Colors.White, 0.45)));
                _raised = Theme.Split(Colors.White, Theme.Tint(body, 1.75));
                _sunken = Theme.Split(Theme.Tint(body, 1.75), Colors.White);
                _bevel.BorderBrush = Theme.Split(Colors.White, Theme.Tint(body, 1.333));
            }
            if (DockLook.Color(_dock.BorderColor) is null && DockLook.Border(_dock.BorderColor, ThemeBorder) is not null) _frame.BorderBrush = Paint(Theme.Tint(body, Theme.Darken4));
        }
        _text = Paint(DockLook.Text(_dock.TextColor, body, Theme.Color(ThemeColor.Text)));
        AttentionBrush = MakeAttentionBrush();
        _hover = Glossy ? Theme.Gel(Colors.White, opacity: 0.45) : Paint(DockLook.Luminance(body) > 0.55 ? Color.FromArgb(0x26, 0, 0, 0) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

        // The dock on the screen's edge, its tabs along the side away from it (a little in from the
        // start, clear of the corner), over the outline so the tab shown joins the dock.
        _body.HorizontalAlignment = horizontal ? HorizontalAlignment.Stretch : _dock.Edge == DockEdge.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _body.VerticalAlignment = !horizontal ? VerticalAlignment.Stretch : _dock.Edge == DockEdge.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        System.Windows.Controls.DockPanel.SetDock(_tabs, _dock.Edge switch
        {
            DockEdge.Bottom => System.Windows.Controls.Dock.Top, DockEdge.Top => System.Windows.Controls.Dock.Bottom,
            DockEdge.Left => System.Windows.Controls.Dock.Right, _ => System.Windows.Controls.Dock.Left,
        });
        _tabs.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        var inset = Math.Clamp(Corners, 0, 20) + 4;
        _tabs.HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        _tabs.VerticalAlignment = horizontal ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        _tabs.Margin = _dock.Edge switch
        {
            DockEdge.Bottom => new Thickness(inset, 0, inset, -1), DockEdge.Top => new Thickness(inset, -1, inset, 0),
            DockEdge.Left => new Thickness(-1, inset, 0, inset), _ => new Thickness(0, inset, -1, inset),
        };
    }

    /// <summary>
    /// Runs a dialog asked for from the dock. The dock never takes the focus, so when the dialog
    /// closes Windows would bring forward whatever is next: the window the user was in comes back.
    /// </summary>
    private T Modal<T>(Func<T> dialog)
    {
        var before = MenuFocus.Restorable(NativeMethods.GetForegroundWindow());
        try
        {
            return dialog();
        }
        finally
        {
            if (before != IntPtr.Zero && before != _handle) NativeMethods.SetForegroundWindow(before);
        }
    }

    /// <summary>The rounding of a dock's buttons where the pointer is: a little more than the theme's small corners.</summary>
    private static CornerRadius ButtonCorners => new(Theme.Corners.Small + 2);

    /// <summary>Its rounding: none when it fills its edge, nor in the BeOS decor, whose panels are all square.</summary>
    private double Corners => _dock.Fills || Raised ? 0 : Math.Max(0, _dock.Corners);

    private double DockOpacity => Math.Clamp(_dock.OpacityPercent, 0, 100) / 100.0;

    /// <summary>"Automatic": the theme's colours for docks, gardens and desktop widgets.</summary>
    private static Color ThemeBackground => Theme.Color(Raised ? ThemeColor.Menu : ThemeColor.Surface); // BeOS's panels, windows and menus are the same grey

    private static Color ThemeBorder => Theme.Color(ThemeColor.SurfaceBorder);

    /// <summary>The dock's outline: its own colour, none, or (automatic) the theme's, bevelled if the theme is.</summary>
    private Brush OutlineBrush()
    {
        if (DockLook.Border(_dock.BorderColor, ThemeBorder) is not { } line) return Brushes.Transparent;
        return Theme.Bevelled && DockLook.Color(_dock.BorderColor) is null ? Theme.Edge() : Paint(line);
    }

    private static SolidColorBrush Paint(Color color, double opacity = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// A "Color" menu: <paramref name="first"/> (automatic, or the dock's), the palette with
    /// swatches, then picking from the screen or typing a color.
    /// </summary>
    private MenuItem ColorMenu(string? current, (string Key, string? Value) first, Action<string?> set)
    {
        var menu = new MenuItem { Header = Loc.Get("DockMenuColor") };
        void Choice(string text, string? value, Color? swatch)
        {
            var entry = new MenuItem
            {
                Header = text, IsCheckable = true,
                IsChecked = string.Equals(current ?? first.Value, value ?? first.Value, StringComparison.OrdinalIgnoreCase),
            };
            if (swatch is { } c) entry.Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Paint(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
            entry.Click += (_, _) => set(value);
            menu.Items.Add(entry);
        }
        Choice(Loc.Get(first.Key), first.Value, null);
        foreach (var (key, value) in DockLook.Palette) Choice(Loc.Get(key), value, DockLook.Color(value));
        if (DockLook.Color(current) is { } own && !DockLook.Palette.Any(p => string.Equals(p.Value, current, StringComparison.OrdinalIgnoreCase)))
            Choice(current!, current, own); // picked or typed before
        menu.Items.Add(new System.Windows.Controls.Separator());
        // Any colour: the picker (which also takes one from the screen or as typed).
        var more = new MenuItem { Header = Loc.Get("ColorPickerMore") };
        more.Click += (_, _) =>
        {
            if (Modal(() => ColorPicker.Ask(DockLook.Color(current) is { } now ? ThemeSpec.Format(now) : null)) is { } chosen) set(chosen);
        };
        menu.Items.Add(more);
        return menu;
    }

    /// <summary>The room zoomed icons need beyond the dock, in physical pixels.</summary>
    private int ZoomRoom(double scale) => (int)Math.Ceiling(Growth * scale);

    /// <summary>Icons near the pointer grow, the nearest the most; null: all back to their size.</summary>
    private void Zoom(Point? pointer)
    {
        if (_dock.ZoomPercent <= 100 && pointer is not null) return;
        var horizontal = _items.Orientation == Orientation.Horizontal;
        // Grown icons go over everything else of the dock: the tabs (which otherwise join the frame)...
        Panel.SetZIndex(_tabs, pointer is null ? 1 : -1);
        foreach (var icon in _icons)
        {
            var scale = 1.0;
            if (pointer is { } p && icon.IsVisible)
            {
                var middle = icon.TranslatePoint(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2), _items);
                var distance = Math.Abs(horizontal ? p.X - middle.X : p.Y - middle.Y);
                scale = DockLook.ZoomAt(distance, _dock.IconSize, _dock.ZoomPercent);
            }
            var transform = (ScaleTransform)icon.RenderTransform;
            transform.ScaleX = transform.ScaleY = scale;
            // ...and the items beside them, the biggest on top, so none is cut off by its neighbour.
            DependencyObject? view = icon;
            while (view is not null && VisualTreeHelper.GetParent(view) != _items) view = VisualTreeHelper.GetParent(view);
            if (view is UIElement button) Panel.SetZIndex(button, (int)Math.Round((scale - 1) * 1000));
        }
    }

    /// <summary>Whether <paramref name="p"/> is on the open apps' part of the dock (past its items, or between them and the notification area).</summary>
    private bool InRunning(Point p)
    {
        if (_runningStart < 0 || _runningStart >= _items.Children.Count) return false;
        var first = (FrameworkElement)_items.Children[_runningStart];
        var last = (FrameworkElement)_items.Children[Math.Min(_runningStart + _runningCount, _items.Children.Count) - 1];
        var start = first.TranslatePoint(new Point(0, 0), _items);
        var end = last.TranslatePoint(new Point(last.ActualWidth, last.ActualHeight), _items);
        var toTheEnd = _runningStart + _runningCount >= _items.Children.Count; // nothing after them: all the rest of the dock
        return _items.Orientation == Orientation.Horizontal
            ? p.X >= start.X && (toTheEnd || p.X < end.X)
            : p.Y >= start.Y && (toTheEnd || p.Y < end.Y);
    }

    /// <summary>Where a drop at <paramref name="p"/> goes: before the first item whose middle is past it.</summary>
    private int InsertIndex(Point p)
    {
        var horizontal = _items.Orientation == Orientation.Horizontal;
        var index = 0;
        foreach (FrameworkElement child in _items.Children)
        {
            if (child.Tag is not DockItem) continue;
            var middle = child.TranslatePoint(new Point(child.ActualWidth / 2, child.ActualHeight / 2), _items);
            if (horizontal ? p.X < middle.X : p.Y < middle.Y) return index;
            index++;
        }
        return _dock.Items.Count;
    }
}
