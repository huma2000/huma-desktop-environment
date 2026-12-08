using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Docks.Models;
using Docks.Services;

namespace Docks.Views;

/// <summary>
/// One dock on the screen: its items in a row (or a column, on a side edge). It never takes the
/// focus, so keys an item sends go to the window the user was working in. Drop files on it to add
/// them; right-click it for more.
/// </summary>
internal sealed class DockWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_WINDOWPOSCHANGING = 0x46;
    private const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    private static readonly IntPtr HWND_TOPMOST = new(-1), HWND_BOTTOM = new(1);
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private readonly DockManager _manager;
    private readonly DockSettings _dock;
    private readonly StackPanel _items = new();
    private readonly Border _frame;
    private IntPtr _handle;
    private AppBar? _appBar;
    private bool _placing, _hidden = true, _fullScreenApp, _menuOpen;
    /// <summary>How much of a hidden dock shows at the edge, in device-independent pixels.</summary>
    private const int PeekPixels = 3;
    private readonly System.Windows.Threading.DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };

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

        _frame = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(5), BorderThickness = new Thickness(1),
            Child = _items, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
        };
        _frame.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        _frame.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        _frame.MouseRightButtonUp += (_, e) => { OpenMenu(DockMenu()); e.Handled = true; };
        Content = _frame;

        SourceInitialized += OnSourceInitialized;
        DragOver += OnDragOver;
        DragEnter += OnDragEnter;
        MouseEnter += OnMouseEnter;
        MouseLeave += OnMouseLeave;
        _hideTimer.Tick += (_, _) => HideNow();
        Closed += (_, _) =>
        {
            _hideTimer.Stop();
            _appBar?.Dispose(); // the space goes back to windows
        };
        Drop += OnDrop;
        Build();
    }

    /// <summary>The settings changed: the items, the look and the place again.</summary>
    public void Refresh()
    {
        _hidden = _dock.Mode == DockMode.AutoHide && !IsMouseOver;
        Build();
        Place();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        HwndSource.FromHwnd(_handle)!.AddHook(WindowHook);
        Place();
    }

    private IntPtr WindowHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE: // clicked: don't take the focus from the window the user works in
                handled = true;
                return MA_NOACTIVATE;
            case var _ when msg == AppBar.CallbackMessage:
                if ((int)wParam == AppBar.ABN_POSCHANGED) Dispatcher.InvokeAsync(Place);
                else if ((int)wParam == AppBar.ABN_FULLSCREENAPP)
                {
                    // A program went full screen (a game, a video): the dock steps behind it.
                    _fullScreenApp = lParam != IntPtr.Zero;
                    Dispatcher.InvokeAsync(Place);
                }
                break;
            case WM_WINDOWPOSCHANGING when _dock.Mode == DockMode.Below:
                // Below windows: whatever moves it in the stack, it goes back to the bottom.
                var flags = (uint)Marshal.ReadInt32(lParam, IntPtr.Size * 2 + 16);
                if ((flags & SWP_NOZORDER) == 0) Marshal.WriteIntPtr(lParam, IntPtr.Size, HWND_BOTTOM);
                break;
        }
        return IntPtr.Zero;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Refresh(); // icons drawn for the new scale
    }

    // ------------------------------------------------------------ place

    /// <summary>Puts the dock on its screen and edge, as long as its items need (or its share of the edge).</summary>
    public void Place()
    {
        if (_handle == IntPtr.Zero || _placing) return;
        _placing = true; // reserving space changes the work area, which asks every dock to place itself again
        try
        {
            var setup = DisplaySetup.Current();
            var monitor = (_dock.Monitor is { } device ? setup.ByDevice(device) : null) ?? setup.Primary;
            _frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var need = _frame.DesiredSize;
            var horizontal = DockLayout.IsHorizontal(_dock.Edge);
            var along = (int)Math.Ceiling((horizontal ? need.Width : need.Height) * monitor.Scale);
            var across = (int)Math.Ceiling((horizontal ? need.Height : need.Width) * monitor.Scale);

            NativeMethods.RECT r;
            if (_dock.Mode == DockMode.Reserve && (_appBar ??= new AppBar(_handle)).Reserve(monitor.Bounds, _dock.Edge, across) is { } band)
                r = DockLayout.Place(band, _dock, along, across);
            else
            {
                _appBar?.Release();
                r = DockLayout.Place(monitor, _dock, along, across);
                if (_dock.Mode == DockMode.AutoHide && _hidden)
                    r = DockLayout.Hidden(r, _dock.Edge, Math.Max(2, (int)Math.Round(PeekPixels * monitor.Scale)));
            }

            var onTop = _dock.Mode != DockMode.Below && !_fullScreenApp;
            Topmost = onTop;
            NativeMethods.SetWindowPos(_handle, onTop ? HWND_TOPMOST : HWND_BOTTOM, r.Left, r.Top, r.Width, r.Height, SWP_NOACTIVATE);
            _appBar?.Moved();
        }
        finally
        {
            _placing = false;
        }
    }

    // ------------------------------------------------------------ autohide

    private void OnMouseEnter(object sender, MouseEventArgs e) => Reveal();

    private void OnDragEnter(object sender, DragEventArgs e) => Reveal();

    private void Reveal()
    {
        _hideTimer.Stop();
        if (_dock.Mode != DockMode.AutoHide || !_hidden) return;
        _hidden = false;
        Place();
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_dock.Mode == DockMode.AutoHide) _hideTimer.Start();
    }

    /// <summary>The pointer left a while ago: hidden again, unless it came back or a menu of the dock is open.</summary>
    private void HideNow()
    {
        _hideTimer.Stop();
        if (_dock.Mode != DockMode.AutoHide || _hidden || IsMouseOver || _menuOpen) return;
        _hidden = true;
        Place();
    }

    // ------------------------------------------------------------ items

    private void Build()
    {
        var horizontal = DockLayout.IsHorizontal(_dock.Edge);
        _items.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        _items.HorizontalAlignment = HorizontalAlignment.Center;
        _items.VerticalAlignment = VerticalAlignment.Center;
        _items.Children.Clear();
        if (_dock.Items.Count == 0)
        {
            _items.Children.Add(EmptyHint());
            return;
        }
        foreach (var item in _dock.Items)
            _items.Children.Add(item.Kind == DockItemKind.Separator ? Separator(horizontal) : ItemView(item));
    }

    private FrameworkElement ItemView(DockItem item)
    {
        var action = item.Action ?? new HumaAction();
        var view = new Border
        {
            Padding = new Thickness(4), Margin = new Thickness(1), CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent, Child = ItemIcon(action), ToolTip = HumaActions.Describe(action), Tag = item,
        };
        view.MouseEnter += (_, _) => view.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        view.MouseLeave += (_, _) => view.Background = Brushes.Transparent;
        view.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            HumaActions.Run(action);
        };
        view.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(ItemMenu(item));
        };
        return view;
    }

    private FrameworkElement ItemIcon(HumaAction action)
    {
        var size = _dock.IconSize;
        if (action.Kind is HumaActionKind.Open or HumaActionKind.Run && ShellIcon(action.Target, size) is { } image)
            return new Image { Source = image, Width = size, Height = size };
        var glyph = action.Kind switch
        {
            HumaActionKind.Keys => "",    // keyboard
            HumaActionKind.Command => "", // lightning
            _ => "",                      // document
        };
        return Glyph(glyph, size);
    }

    private ImageSource? ShellIcon(string target, int size)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        try
        {
            return ShellInfo.Icon(ShellInfo.Describe(target).IconIndex, size, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        catch (Exception)
        {
            return null; // gone, or not a file (a web address): the generic glyph instead
        }
    }

    private static FrameworkElement Glyph(string glyph, int size)
    {
        var text = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = size * 0.6,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        return new Grid { Width = size, Height = size, Children = { text } };
    }

    private FrameworkElement Separator(bool horizontal)
    {
        var line = new Border
        {
            Width = horizontal ? 1 : _dock.IconSize * 0.7, Height = horizontal ? _dock.IconSize * 0.7 : 1,
            Margin = horizontal ? new Thickness(6, 0, 6, 0) : new Thickness(0, 6, 0, 6),
        };
        line.SetResourceReference(Border.BackgroundProperty, "Huma.MenuSeparator");
        return line;
    }

    /// <summary>An empty dock: a "+" to add something, and a hint that files can be dropped.</summary>
    private FrameworkElement EmptyHint()
    {
        var view = new Border
        {
            Padding = new Thickness(4), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
            Child = Glyph("", _dock.IconSize), ToolTip = Loc.Get("DockEmptyHint"),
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
        _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (!IsMouseOver && _dock.Mode == DockMode.AutoHide) _hideTimer.Start();
        };
        menu.IsOpen = true;
    }

    private ContextMenu DockMenu()
    {
        var menu = new ContextMenu { PlacementTarget = this };
        Add(menu, "DockMenuAdd", PickItems);
        Add(menu, "DockAddSeparator", () => _manager.AddSeparator(_dock));
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(menu, "DockMenuSettings", () => HumaSettings.Open(DocksPanel.PageId));
        return menu;
    }

    private ContextMenu ItemMenu(DockItem item)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        if (item.Action is { Kind: HumaActionKind.Open or HumaActionKind.Run } action
            && (File.Exists(action.Target) || Directory.Exists(action.Target)))
            Add(menu, "DockMenuOpenLocation", () => DockManager.OpenLocation(item));
        Add(menu, "DockMenuRemoveItem", () => _manager.RemoveItem(_dock, item));
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(menu, "DockMenuAdd", PickItems);
        Add(menu, "DockMenuSettings", () => HumaSettings.Open(DocksPanel.PageId));
        return menu;
    }

    private static void Add(ContextMenu menu, string key, Action click)
    {
        var entry = new MenuItem { Header = Loc.Get(key) };
        entry.Click += (_, _) => click();
        menu.Items.Add(entry);
    }

    private void PickItems()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, DereferenceLinks = false, Title = Loc.Get("DockMenuAdd") };
        if (dialog.ShowDialog() == true) _manager.AddItems(_dock, dialog.FileNames);
    }

    // ------------------------------------------------------------ dropping files

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        _manager.AddItems(_dock, paths, InsertIndex(e.GetPosition(_items)));
        e.Handled = true;
    }

    /// <summary>Where a drop at <paramref name="p"/> goes: before the first item whose middle is past it.</summary>
    private int InsertIndex(Point p)
    {
        if (_dock.Items.Count == 0) return 0;
        var horizontal = _items.Orientation == Orientation.Horizontal;
        for (var i = 0; i < _items.Children.Count; i++)
        {
            var child = (FrameworkElement)_items.Children[i];
            var middle = child.TranslatePoint(new Point(child.ActualWidth / 2, child.ActualHeight / 2), _items);
            if (horizontal ? p.X < middle.X : p.Y < middle.Y) return i;
        }
        return _dock.Items.Count;
    }
}
