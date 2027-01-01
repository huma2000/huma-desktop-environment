using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// Dragging the dock along the screen, by its grip or any empty part of it: it follows the pointer;
/// near an edge, a rectangle shows where it would stay there. Esc puts it back.
/// </summary>
internal sealed partial class DockWindow
{
    private readonly Border _grip = new() { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Visibility = Visibility.Collapsed };

    /// <summary>The dock itself (without the room for grown icons) where it was last placed, and the band it keeps clear.</summary>
    private NativeMethods.RECT _frameAt;

    /// <summary>Where the dock is on the screen now (physical pixels), without room for zoomed icons; null while it isn't shown.</summary>
    internal NativeMethods.RECT? Frame => _shown && _handle != IntPtr.Zero ? _frameAt : null;
    private NativeMethods.RECT? _band;
    /// <summary>The length its items need, in device-independent pixels.</summary>
    private double _needAlong;

    private bool _dragging;
    private NativeMethods.POINT _dragFrom;
    private NativeMethods.RECT _dragWindow;
    private double _dragScale;
    private DockSpot? _dropSpot;
    private MonitorInfo? _dropScreen;
    private DockDropHint? _dropHint;
    /// <summary>Looks for Esc while dragging: the dock doesn't have the keyboard.</summary>
    private readonly DispatcherTimer _dragKeys = new() { Interval = TimeSpan.FromMilliseconds(40) };

    private void FollowDrag()
    {
        _grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            BeginDrag();
        };
        Point? down = null;
        _frame.MouseLeftButtonDown += (_, e) => down = _dock.Movable && e.OriginalSource == _frame ? e.GetPosition(this) : null;
        _frame.MouseLeftButtonUp += (_, _) => down = null;
        _frame.MouseMove += (_, e) =>
        {
            if (down is not { } start || _dragging) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                down = null;
                return;
            }
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            BeginDrag();
        };
        MouseMove += (_, _) => Drag();
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            e.Handled = true;
            Drag();
            EndDrag(keep: true);
        };
        LostMouseCapture += (_, _) => EndDrag(keep: false);
        _dragKeys.Tick += (_, _) =>
        {
            if (NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE)) EndDrag(keep: false);
        };
    }

    /// <summary>The grip at the dock's start, across it: two lines of dots.</summary>
    private void ShowGrip(bool horizontal)
    {
        _grip.Visibility = _dock.Movable ? Visibility.Visible : Visibility.Collapsed;
        if (!_dock.Movable) return;
        DockPanel.SetDock(_grip, horizontal ? System.Windows.Controls.Dock.Left : System.Windows.Controls.Dock.Top);
        _grip.ToolTip = Loc.Get("DockGripTip");
        _grip.Padding = horizontal ? new Thickness(2, 0, 4, 0) : new Thickness(0, 2, 0, 4);
        // As many dots as fit across the dock: at least two, at most five.
        var count = Math.Clamp((int)(_dock.IconSize * 0.6 / 5), 2, 5);
        var dots = new StackPanel
        {
            Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.5,
        };
        for (var i = 0; i < 2; i++)
        {
            var line = new StackPanel { Orientation = horizontal ? Orientation.Vertical : Orientation.Horizontal };
            for (var j = 0; j < count; j++) line.Children.Add(new Ellipse { Width = 2, Height = 2, Fill = _text, Margin = new Thickness(1.5) });
            dots.Children.Add(line);
        }
        _grip.Child = dots;
    }

    /// <summary>Where the pointer is, in physical pixels. The tests move it themselves.</summary>
    internal static Func<NativeMethods.POINT?> PointerAt { get; set; } = () => NativeMethods.GetCursorPos(out var p) ? p : null;

    private void BeginDrag()
    {
        if (_dragging || !_dock.Movable || _handle == IntPtr.Zero || PointerAt() is not { } from) return;
        _dragFrom = from;
        Zoom(null);
        WindowPreview.CloseNow();
        _hideTimer.Stop();
        NativeMethods.GetWindowRect(_handle, out _dragWindow);
        _dragScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _dropSpot = null;
        if (!CaptureMouse()) return;
        _dragging = true;
        Settle(); // over everything while it moves
        _dragKeys.Start();
    }

    private void Drag()
    {
        if (!_dragging || PointerAt() is not { } at) return;
        if (_dropSpot is null && at.X == _dragFrom.X && at.Y == _dragFrom.Y) return; // not moved yet
        // On a screen of another scale everything of the dock is bigger or smaller by this, the place it's held by too.
        var by = VisualTreeHelper.GetDpi(this).DpiScaleX / _dragScale;
        int Scaled(int length) => (int)Math.Round(length * by);
        NativeMethods.RECT Held(NativeMethods.RECT r)
        {
            int x = at.X - Scaled(_dragFrom.X - r.Left), y = at.Y - Scaled(_dragFrom.Y - r.Top);
            return new NativeMethods.RECT { Left = x, Top = y, Right = x + Scaled(r.Width), Bottom = y + Scaled(r.Height) };
        }
        var window = Held(_dragWindow);
        var frame = Held(_frameAt);
        NativeMethods.SetWindowPos(_handle, IntPtr.Zero, window.Left, window.Top, window.Width, window.Height, SWP_NOZORDER | SWP_NOACTIVATE);

        var screen = DisplaySetup.Current().FromRect(new NativeMethods.RECT { Left = at.X, Top = at.Y, Right = at.X + 1, Bottom = at.Y + 1 });
        var work = DockDrag.WithBand(screen.Work, _band, _dock.Edge);
        var horizontal = DockLayout.IsHorizontal(_dock.Edge);
        var grab = horizontal ? at.X - frame.Left : at.Y - frame.Top;
        var content = (int)Math.Ceiling(_needAlong * screen.Scale);
        var spot = DockDrag.Drop(_dock, at, frame, grab, content, work, screen.Scale);
        (_dropSpot, _dropScreen) = (spot, screen);
        if (spot.Floating)
        {
            _dropHint?.ShowAt(null);
            return;
        }
        var there = new DockSettings { LengthPercent = _dock.LengthPercent, FullEdge = _dock.FullEdge };
        spot.ApplyTo(there);
        (_dropHint ??= new DockDropHint()).ShowAt(DockLayout.Place(work, there, content, horizontal ? frame.Height : frame.Width));
    }

    /// <summary>Let go: the dock stays there, or (<paramref name="keep"/> is false: Esc, or something took the mouse) goes back.</summary>
    private void EndDrag(bool keep)
    {
        if (!_dragging) return;
        _dragging = false; // first: letting the mouse go ends up here again
        _dragKeys.Stop();
        ReleaseMouseCapture();
        _dropHint?.Close();
        _dropHint = null;
        var spot = _dropSpot;
        _dropSpot = null;
        if (keep && spot is not null && _dropScreen is { } screen) _manager.MoveDock(_dock, screen.IsPrimary ? null : screen.Device, spot);
        else Refresh();
    }

    private MenuItem MovableEntry()
    {
        var entry = new MenuItem { Header = Loc.Get("DockMenuMovable"), IsCheckable = true, IsChecked = _dock.Movable };
        entry.Click += (_, _) => _manager.SetMovable(_dock, !_dock.Movable);
        return entry;
    }

    // ------------------------------------------------------------ the whole edge, as a taskbar

    /// <summary>The first item kept at the far end of a dock that fills its edge, and its margin without the gap before it.</summary>
    private (FrameworkElement View, Thickness Margin)? _far;

    /// <summary>
    /// A dock that fills its edge: its items from the start, and the notification area (with what
    /// follows it) at the far end, as on a taskbar. <paramref name="free"/>: the room left over, in
    /// device-independent pixels; 0 takes the gap away (before measuring).
    /// </summary>
    private void PushToEnd(double free, bool horizontal)
    {
        if (_far is { } before) before.View.Margin = before.Margin;
        _far = null;
        if (!_dock.Fills || free < 1) return;
        var index = DockLayout.RunningIndex(_dock.Items);
        if (index >= _dock.Items.Count) return; // nothing that goes at the end
        var first = _items.Children.OfType<FrameworkElement>().FirstOrDefault(v => v.Tag == _dock.Items[index]);
        if (first is null) return;
        _far = (first, first.Margin);
        var m = first.Margin;
        first.Margin = horizontal ? new Thickness(m.Left + free, m.Top, m.Right, m.Bottom) : new Thickness(m.Left, m.Top + free, m.Right, m.Bottom);
    }

    // ------------------------------------------------------------ brought forward while its keys are held

    private bool _broughtForward;

    /// <summary>In front of everything (hidden ones come out too) while the shortcut is held; then back as it was.</summary>
    public void BringForward(bool on)
    {
        if (_broughtForward == on) return;
        _broughtForward = on;
        if (!_shown || _handle == IntPtr.Zero) return;
        if (on && _hidden && _dock.Stays == DockMode.AutoHide) Reveal();
        if (on)
        {
            Topmost = true;
            NativeMethods.SetWindowPos(_handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); // over other windows always on top too
            return;
        }
        Settle();
        if (_dock.Stays == DockMode.AutoHide && !IsMouseOver) _hideTimer.Start();
    }
}
