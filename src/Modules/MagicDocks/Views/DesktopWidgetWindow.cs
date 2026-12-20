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
/// A widget on its own on the desktop: a small rounded plate below every window, like a garden.
/// Dragged, it moves (and stays where it's left, on that screen); clicked, its flyout opens;
/// right-clicked, its options, its size, and more widgets next to it.
/// </summary>
internal sealed class DesktopWidgetWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_WINDOWPOSCHANGING = 0x46, WM_SETTINGCHANGE = 0x1A, SPI_SETWORKAREA = 0x2F;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    private static readonly IntPtr HWND_BOTTOM = new(1);

    private readonly DockManager _manager;
    private readonly DesktopWidget _model;
    private readonly Border _plate = new() { Padding = new Thickness(6) };
    private IntPtr _handle;
    private bool _shown = true, _moving;

    public DesktopWidgetWindow(DockManager manager, DesktopWidget model)
    {
        _manager = manager;
        _model = model;
        Title = "HUMA desktop widget";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = Top = -32000; // placed once its size is known
        Content = _plate;
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
            NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(_handle)!.AddHook(WindowHook);
            DesktopLayer.Add(_handle); // docks go above it, as above gardens
        };
        SizeChanged += (_, _) => Place();
        Build();
    }

    public DesktopWidget Model => _model;

    private Widget? _widget;

    /// <summary>Opens the widget's flyout, as a click on it does (from a search).</summary>
    public void OpenWidget() => _widget?.Open();

    private IntPtr WindowHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE: // clicked: the window the user works in keeps the focus
                handled = true;
                return MA_NOACTIVATE;
            case WM_SETTINGCHANGE when (int)wParam == SPI_SETWORKAREA: // what's kept free of the screen changed (heard here: WPF's own event doesn't come)
                Dispatcher.InvokeAsync(Place);
                break;
            case WM_WINDOWPOSCHANGING:
                // Below every window, whatever moves it in the stack (as a dock below windows).
                var flags = (uint)Marshal.ReadInt32(lParam, IntPtr.Size * 2 + 16);
                if ((flags & SWP_NOZORDER) == 0) Marshal.WriteIntPtr(lParam, IntPtr.Size, HWND_BOTTOM);
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>The widget again (its options or size changed, or the theme).</summary>
    public void Build()
    {
        // The theme's surface, a little see-through, as a garden is; its outline and text.
        var surface = Theme.Color(ThemeColor.Surface);
        _plate.CornerRadius = new CornerRadius(Theme.Corners.Surface);
        _plate.Background = Frozen(Color.FromArgb((byte)Math.Round(surface.A * 0.72), surface.R, surface.G, surface.B));
        _plate.BorderBrush = Theme.Outline(ThemeColor.SurfaceBorder);
        _plate.BorderThickness = new Thickness(1);
        var text = Frozen(DockLook.Text(null, surface, Theme.Color(ThemeColor.Text)));
        var hover = Frozen(DockLook.Luminance(surface) > 0.55 ? Color.FromArgb(0x26, 0, 0, 0) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        var widget = _widget = Widget.Create(_model.Widget, new WidgetLook(text, hover, _model.Size, true));
        widget.SettingsChanged += () => _manager.DesktopWidgetChanged(_model);
        widget.StateChanged += _manager.KeepWidgets;
        widget.MouseEnter += (_, _) => widget.Background = hover;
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
            Move();
        };
        widget.MouseLeftButtonUp += (_, e) =>
        {
            if (down is null) return;
            down = null;
            e.Handled = true;
            widget.Open();
        };
        widget.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            MenuFocus.Open(Menu(widget), _handle);
        };
        _plate.Child = widget;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private ContextMenu Menu(Widget widget)
    {
        var menu = new ContextMenu { PlacementTarget = this };
        menu.Items.Add(new MenuItem { Header = Widget.KindName(_model.Widget.Kind), IsEnabled = false });
        widget.AddOptions(menu);
        menu.Items.Add(new Separator());
        var sizes = new MenuItem { Header = Loc.Get("DockWidgetSize") };
        foreach (var (size, key) in DesktopWidget.Sizes.Zip(new[] { "DockWidgetSmall", "DockWidgetMedium", "DockWidgetLarge" }))
        {
            var entry = new MenuItem { Header = Loc.Get(key), IsCheckable = true, IsChecked = _model.Size == size };
            entry.Click += (_, _) => _manager.SetDesktopWidgetSize(_model, size);
            sizes.Items.Add(entry);
        }
        menu.Items.Add(sizes);
        var more = new MenuItem { Header = Loc.Get("DockAddWidget") };
        foreach (var kind in Widget.Kinds)
        {
            var entry = new MenuItem { Header = Widget.KindName(kind) };
            entry.Click += (_, _) => _manager.AddDesktopWidget(kind, _model);
            more.Items.Add(entry);
        }
        menu.Items.Add(more);
        var remove = new MenuItem { Header = Loc.Get("DockWidgetRemove") };
        remove.Click += (_, _) => _manager.RemoveDesktopWidget(_model);
        menu.Items.Add(remove);
        menu.Items.Add(new Separator());
        var settings = new MenuItem { Header = Loc.Get("DockMenuSettings") };
        settings.Click += (_, _) => HumaSettings.Open(DocksPanel.PageId);
        menu.Items.Add(settings);
        return menu;
    }

    /// <summary>Dragged with the mouse until the button goes up; then kept there, on the screen it's on.</summary>
    private void Move()
    {
        _moving = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            return; // the button was already up
        }
        finally
        {
            _moving = false;
        }
        NativeMethods.GetWindowRect(_handle, out var r);
        var monitor = DisplaySetup.Current().FromRect(r);
        var (x, y) = DesktopWidgetPlace.Share(r, monitor.Work);
        _manager.MoveDesktopWidget(_model, monitor.IsPrimary ? null : monitor.Device, x, y);
    }

    public void SetShown(bool show)
    {
        if (show == _shown && IsLoaded) return;
        _shown = show;
        if (show)
        {
            Show();
            Place();
        }
        else Hide();
    }

    /// <summary>At its share of its screen's work area (the main screen if its own isn't connected).</summary>
    public void Place()
    {
        if (_handle == IntPtr.Zero || _moving || !_shown) return;
        var setup = DisplaySetup.Current();
        var monitor = (_model.Monitor is { } device ? setup.ByDevice(device) : null) ?? setup.Primary;
        NativeMethods.GetWindowRect(_handle, out var r);
        var (x, y) = DesktopWidgetPlace.At(_model.X, _model.Y, r.Width, r.Height, monitor.Work);
        NativeMethods.SetWindowPos(_handle, HWND_BOTTOM, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }
}

/// <summary>Where a desktop widget goes, kept as shares of the work area so it stays put when the resolution changes.</summary>
internal static class DesktopWidgetPlace
{
    /// <summary>The window's place as shares: 0 at the left (top) edge, 1 at the right (bottom).</summary>
    public static (double X, double Y) Share(NativeMethods.RECT window, NativeMethods.RECT work)
    {
        double Along(int at, int start, int room) => room <= 0 ? 0 : Math.Clamp((double)(at - start) / room, 0, 1);
        return (Math.Round(Along(window.Left, work.Left, work.Width - window.Width), 4),
                Math.Round(Along(window.Top, work.Top, work.Height - window.Height), 4));
    }

    /// <summary>The window's top-left corner for those shares, kept inside the work area.</summary>
    public static (int X, int Y) At(double x, double y, int width, int height, NativeMethods.RECT work) =>
        (work.Left + (int)Math.Round(Math.Clamp(x, 0, 1) * Math.Max(0, work.Width - width)),
         work.Top + (int)Math.Round(Math.Clamp(y, 0, 1) * Math.Max(0, work.Height - height)));
}
