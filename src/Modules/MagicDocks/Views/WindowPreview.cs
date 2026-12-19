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
/// Live pictures of an app's open windows next to its button on a dock, shown while the pointer
/// rests on the button. Windows draws them (DWM thumbnails): HUMA keeps no copies. Click one to
/// bring its window forward; close it with its ✕ or a middle-click; right-click for its window menu.
/// One preview at a time; moving from one app's button to another's switches it at once.
/// </summary>
internal sealed class WindowPreview : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;
    private const double MaxWidth_ = 200, MaxHeight_ = 120, Gap = 8;
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private static WindowPreview? _open;
    private static readonly DispatcherTimer OpenTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private static readonly DispatcherTimer CloseTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private static Request? _pending;

    /// <summary>What to show: an app's button, its windows (read when shown), its dock, what to do once closed.</summary>
    private sealed record Request(FrameworkElement Anchor, Func<RunningGroup?> Group, DockEdge Edge, Action Closed, double Growth);

    private readonly Request _request;
    private readonly StackPanel _tiles = new();
    private readonly List<(TrackedWindow Window, Border Box, WindowThumbnail Thumbnail)> _thumbnails = new();
    private IntPtr _handle;
    private bool _menuOpen;
    /// <summary>
    /// Looks where the pointer is while the preview shows: WPF's leave events can be missed (just
    /// after a menu, or when the pointer moves fast), and a preview left behind would cover windows.
    /// </summary>
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _away;

    static WindowPreview()
    {
        OpenTimer.Tick += (_, _) =>
        {
            OpenTimer.Stop();
            if (_pending is { } request) Open(request);
        };
        CloseTimer.Tick += (_, _) =>
        {
            CloseTimer.Stop();
            if (_open is { _menuOpen: false } open && !open.PointerOver()) open.Close();
        };
    }

    /// <summary>Whether a preview of this dock's is showing (if it hides itself, it stays out meanwhile).</summary>
    public static bool IsOpenOn(Window dock) => _open is { } open && GetWindow(open._request.Anchor) == dock;

    /// <summary>The pointer came onto an app's button: its preview shows after a moment (at once if another is showing).</summary>
    /// <param name="growth">How far the button's icon grows past it under the pointer: the preview stays clear of it.</param>
    public static void Hover(FrameworkElement anchor, Func<RunningGroup?> group, DockEdge edge, Action closed, double growth)
    {
        CloseTimer.Stop();
        if (_open?._request.Anchor == anchor) return;
        _pending = new Request(anchor, group, edge, closed, growth);
        if (_open is not null) Open(_pending);
        else
        {
            OpenTimer.Stop();
            OpenTimer.Start();
        }
    }

    /// <summary>The pointer left an app's button: the preview goes, unless the pointer moves onto it.</summary>
    public static void Leave()
    {
        OpenTimer.Stop();
        _pending = null;
        if (_open is not null)
        {
            CloseTimer.Stop();
            CloseTimer.Start();
        }
    }

    /// <summary>No preview now (the button was clicked, dragged, or the dock went).</summary>
    public static void CloseNow()
    {
        OpenTimer.Stop();
        CloseTimer.Stop();
        _pending = null;
        _open?.Close();
    }

    private static void Open(Request request)
    {
        _pending = null;
        _open?.Close();
        if (request.Group() is not { Windows.Count: > 0 } group || PresentationSource.FromVisual(request.Anchor) is null) return;
        var preview = new WindowPreview(request);
        preview.Fill(group);
        if (preview._thumbnails.Count == 0)
        {
            preview.Close();
            return;
        }
        _open = preview;
        preview.Show();
    }

    private WindowPreview(Request request)
    {
        _request = request;
        Title = "HUMA window preview";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -32000; // placed once its size is known
        Background = Brush("Huma.MenuBackground", Brushes.Black);
        BorderBrush = Brush("Huma.MenuBorder", Brushes.Gray);
        BorderThickness = new Thickness(1);
        Content = _tiles;
        _tiles.Margin = new Thickness(4);
        _tiles.Orientation = DockLayout.IsHorizontal(request.Edge) ? Orientation.Horizontal : Orientation.Vertical;

        // Its handle now: thumbnails are registered into it before it's shown, to size the tiles.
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

        MouseEnter += (_, _) => CloseTimer.Stop();
        MouseLeave += (_, _) =>
        {
            CloseTimer.Stop();
            CloseTimer.Start();
        };
        _watch.Tick += (_, _) =>
        {
            _away = _menuOpen || PointerOver() || PointerOnAnchor() ? 0 : _away + 1;
            if (_away >= 2) Close();
        };
        ContentRendered += (_, _) =>
        {
            PlaceAll();
            _watch.Start();
        };
        SizeChanged += (_, _) => Dispatcher.InvokeAsync(PlaceAll, DispatcherPriority.Loaded);
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(PlaceAll, DispatcherPriority.Loaded);
        Closed += (_, _) =>
        {
            _watch.Stop();
            foreach (var (_, _, thumbnail) in _thumbnails) thumbnail.Dispose();
            _thumbnails.Clear();
            if (_open == this) _open = null;
            _request.Closed();
        };
    }

    /// <summary>
    /// Whether the pointer is on the preview, asked of Windows: WPF's own idea is stale just after
    /// a menu of the preview closes (the menu had the mouse).
    /// </summary>
    private bool PointerOver()
    {
        NativeMethods.GetCursorPos(out var p);
        NativeMethods.GetWindowRect(_handle, out var r);
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    private bool PointerOnAnchor()
    {
        var anchor = _request.Anchor;
        if (PresentationSource.FromVisual(anchor) is null) return false;
        NativeMethods.GetCursorPos(out var p);
        var a = anchor.PointToScreen(new Point(0, 0));
        var b = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        return p.X >= a.X && p.X < b.X && p.Y >= a.Y && p.Y < b.Y;
    }

    private Brush Brush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    /// <summary>A tile per window: its title, a ✕, and its picture at the window's proportions.</summary>
    private void Fill(RunningGroup group)
    {
        var text = Brush("Huma.MenuForeground", Brushes.White);
        var hover = Brush("Huma.MenuHighlight", Brushes.DimGray);
        foreach (var window in group.Windows)
        {
            var thumbnail = new WindowThumbnail(_handle, window.Handle);
            if (!thumbnail.IsValid) continue;
            var (width, height) = Proportions(window, thumbnail);
            var scale = Math.Min(MaxWidth_ / width, MaxHeight_ / height);
            var box = new Border { Width = Math.Round(width * scale), Height = Math.Round(height * scale), HorizontalAlignment = HorizontalAlignment.Center };

            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(window.Title) ? WindowApps.Name(window.AppId, window.ProgramPath) : window.Title,
                Foreground = text, FontSize = Theme.Scaled(12), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            var close = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(Theme.Corners.Small), Background = Brushes.Transparent, Margin = new Thickness(6, 0, 0, 0),
                Child = new TextBlock { Text = "", FontFamily = new FontFamily(IconFont), FontSize = 10, Foreground = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                ToolTip = Loc.Get("DockCloseWindow"),
            };
            close.MouseEnter += (_, _) => close.Background = Brushes.IndianRed;
            close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(title);

            var body = new DockPanel { Width = Math.Max(box.Width, 150) };
            DockPanel.SetDock(header, Dock.Top);
            body.Children.Add(header);
            if (ButtonsFor(window.Handle, text, hover) is { } buttons)
            {
                DockPanel.SetDock(buttons, Dock.Bottom);
                body.Children.Add(buttons);
            }
            body.Children.Add(box);
            var tile = new Border { Padding = new Thickness(8), Margin = new Thickness(2), CornerRadius = new CornerRadius(Theme.Corners.Small + 2), Background = Brushes.Transparent, Child = body };
            System.Windows.Automation.AutomationProperties.SetName(tile, title.Text);
            tile.MouseEnter += (_, _) => tile.Background = hover;
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;

            var entry = (window, box, thumbnail);
            void Remove()
            {
                thumbnail.Dispose();
                _thumbnails.Remove(entry);
                _tiles.Children.Remove(tile);
                if (_thumbnails.Count == 0) Close();
            }
            close.MouseLeftButtonDown += (_, e) => e.Handled = true;
            close.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                WindowApps.Close(window.Handle);
                Remove();
            };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                WindowApps.Activate(window.Handle);
                Close();
            };
            tile.MouseUp += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle) return;
                e.Handled = true;
                WindowApps.Close(window.Handle); // as on the taskbar's previews
                Remove();
            };
            tile.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                var menu = new ContextMenu { PlacementTarget = tile };
                foreach (var item in WindowMenus.For(window, () => Close())) menu.Items.Add(item);
                if (MenuFocus.Open(menu, _handle, () => _menuOpen = false)) _menuOpen = true;
            };
            _tiles.Children.Add(tile);
            _thumbnails.Add(entry);
        }
    }

    /// <summary>
    /// The buttons the program put under its window's preview (a player's previous, play, next), as
    /// Explorer's taskbar shows them; a click tells the program. Null if it has none.
    /// </summary>
    private StackPanel? ButtonsFor(IntPtr window, Brush text, Brush hover)
    {
        if (TaskbarReports.Current?.Buttons(window) is not { Count: > 0 } buttons) return null;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var button in buttons)
        {
            var face = new Border
            {
                Width = 32, Height = 28, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(Theme.Corners.Small),
                Background = Brushes.Transparent, BorderThickness = new Thickness(button.NoBackground ? 0 : 1),
                BorderBrush = button.NoBackground ? null : new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
                Opacity = button.Disabled ? 0.4 : 1,
                Child = button.Icon is { } icon
                    ? new Image { Source = icon, Width = 16, Height = 16 }
                    : new TextBlock { Text = button.Tip.Length > 0 ? button.Tip[..1] : "•", Foreground = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            if (button.Tip.Length > 0)
            {
                face.ToolTip = button.Tip;
                System.Windows.Automation.AutomationProperties.SetName(face, button.Tip);
            }
            if (!button.Disabled && !button.NonInteractive)
            {
                face.MouseEnter += (_, _) => face.Background = hover;
                face.MouseLeave += (_, _) => face.Background = Brushes.Transparent;
                face.MouseLeftButtonDown += (_, e) => e.Handled = true;
                face.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    TaskbarReports.Click(window, button.Id);
                    if (button.DismissOnClick) Close();
                };
            }
            else face.MouseLeftButtonUp += (_, e) => e.Handled = true;
            row.Children.Add(face);
        }
        return row;
    }

    /// <summary>A window's proportions: its size, or for a minimized one the size it has when restored.</summary>
    private static (double Width, double Height) Proportions(TrackedWindow window, WindowThumbnail thumbnail)
    {
        if (window.Minimized && WindowApps.RestoredSize(window.Handle) is { Width: > 0, Height: > 0 } restored) return restored;
        var (width, height) = thumbnail.SourceSize();
        return width > 0 && height > 0 ? (width, height) : (16, 10);
    }

    /// <summary>Next to the button, on the side away from the screen's edge, kept on its screen; then the pictures in their boxes.</summary>
    private void PlaceAll()
    {
        if (!IsLoaded || PresentationSource.FromVisual(_request.Anchor) is null) return;
        var anchor = _request.Anchor;
        var topLeft = anchor.PointToScreen(new Point(0, 0));
        var bottomRight = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
        NativeMethods.GetWindowRect(_handle, out var own);
        int width = own.Width, height = own.Height;
        var setup = DisplaySetup.Current();
        var screen = setup.FromRect(new NativeMethods.RECT { Left = (int)topLeft.X, Top = (int)topLeft.Y, Right = (int)bottomRight.X, Bottom = (int)bottomRight.Y });
        var gap = (int)Math.Round((Gap + _request.Growth) * screen.Scale);
        var middleX = (int)((topLeft.X + bottomRight.X) / 2);
        var middleY = (int)((topLeft.Y + bottomRight.Y) / 2);
        var (x, y) = _request.Edge switch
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

        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var (_, box, thumbnail) in _thumbnails)
        {
            if (!box.IsVisible) continue;
            var corner = box.TransformToAncestor(this).Transform(new Point(0, 0));
            thumbnail.Show(new NativeMethods.RECT
            {
                Left = (int)Math.Round(corner.X * dpi.DpiScaleX), Top = (int)Math.Round(corner.Y * dpi.DpiScaleY),
                Right = (int)Math.Round((corner.X + box.ActualWidth) * dpi.DpiScaleX), Bottom = (int)Math.Round((corner.Y + box.ActualHeight) * dpi.DpiScaleY),
            });
        }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>A window's own menu, as the taskbar's: restore, move, minimize, maximize, close.</summary>
internal static class WindowMenus
{
    /// <summary>The entries for <paramref name="window"/>; <paramref name="done"/> runs after one is chosen.</summary>
    public static IEnumerable<Control> For(TrackedWindow window, Action? done = null)
    {
        var maximized = WindowApps.IsMaximized(window.Handle);
        MenuItem Entry(string key, bool enabled, Action<IntPtr> act)
        {
            var item = new MenuItem { Header = Loc.Get(key), IsEnabled = enabled };
            item.Click += (_, _) =>
            {
                act(window.Handle);
                done?.Invoke();
            };
            return item;
        }
        yield return Entry("DockWindowRestore", window.Minimized || maximized, WindowApps.Restore);
        yield return Entry("DockWindowMove", !window.Minimized && !maximized, WindowApps.Move);
        yield return Entry("DockWindowMinimize", !window.Minimized, WindowApps.Minimize);
        yield return Entry("DockWindowMaximize", !maximized, WindowApps.Maximize);
        yield return new Separator();
        yield return Entry("DockCloseWindow", true, WindowApps.Close);
    }
}
