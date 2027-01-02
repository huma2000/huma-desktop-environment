using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>
/// What a widget shows when clicked (the calendar, the sound's levels…): a small window next to it,
/// on the side away from the screen's edge, as the taskbar's flyouts open. It never takes the focus
/// from the window the user works in, and goes when the user clicks anywhere else.
/// </summary>
public sealed class WidgetFlyout : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    private const double Gap = 8;

    private static WidgetFlyout? _open;
    private readonly FrameworkElement _anchor;
    private readonly bool _horizontal;
    private readonly IntPtr _handle;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _wasDown = true; // the click that opened it isn't one elsewhere

    /// <summary>Whether a widget's flyout is open (a dock that hides itself stays out meanwhile).</summary>
    public static bool IsOpen => _open is not null;

    /// <summary>The same, of a widget in <paramref name="window"/> (one dock among several).</summary>
    public static bool IsOpenOn(Window window) => _open is { } open && GetWindow(open._anchor) == window || DesktopsPreview.IsOpenOn(window);

    /// <summary>A menu or dialog opened from the flyout keeps it open.</summary>
    public static bool Holding { get; set; }

    /// <summary>Opens <paramref name="content"/> next to <paramref name="anchor"/>; closes it if it was open there.</summary>
    /// <param name="keyboard">It takes the keyboard (a note typed in it): it's brought to the front, and closes when another window is.</param>
    public static WidgetFlyout? Toggle(FrameworkElement anchor, Func<FrameworkElement> content, bool horizontal = true, bool keyboard = false)
    {
        DesktopsPreview.CloseNow();
        if (_open is { } open)
        {
            var same = open._anchor == anchor;
            open.Close();
            if (same) return null;
        }
        var flyout = new WidgetFlyout(anchor, content(), horizontal, keyboard);
        _open = flyout;
        flyout.Show();
        if (keyboard)
        {
            flyout.Activate();
            NativeMethods.SetForegroundWindow(flyout._handle);
        }
        return flyout;
    }

    public static void CloseNow() => _open?.Close();

    private bool _typing;
    private IntPtr _typedOver;

    /// <summary>
    /// Something in the open flyout is typed in for a moment (a desktop's name): it takes the keyboard,
    /// and then gives it back to the window that had it.
    /// </summary>
    internal static void Typing(bool on)
    {
        if (_open is not { } open || open._typing == on) return;
        open._typing = on;
        var ex = (long)NativeMethods.GetWindowLongPtr(open._handle, GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(open._handle, GWL_EXSTYLE, (IntPtr)(on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE));
        if (on)
        {
            open._typedOver = NativeMethods.GetForegroundWindow();
            open.Activate();
            NativeMethods.SetForegroundWindow(open._handle);
        }
        else if (NativeMethods.GetForegroundWindow() == open._handle && NativeMethods.IsWindow(open._typedOver)) NativeMethods.SetForegroundWindow(open._typedOver);
    }

    private WidgetFlyout(FrameworkElement anchor, FrameworkElement content, bool horizontal, bool keyboard)
    {
        _anchor = anchor;
        _horizontal = horizontal;
        Title = "HUMA widget";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = keyboard;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -32000; // placed once its size is known
        // Drawn as HUMA's menus are: a plate in the menu colours, rounded as they are.
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        // Its buttons, boxes and sliders in the theme, as in HUMA's other windows.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        SetResourceReference(FontSizeProperty, "Huma.FontSize");
        SetResourceReference(FontFamilyProperty, "Huma.FontFamily");
        var plate = new Border { Padding = new Thickness(14), Child = content, BorderThickness = new Thickness(1) };
        plate.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        plate.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        plate.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        Content = plate;

        _handle = new WindowInteropHelper(this).EnsureHandle();
        var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | (keyboard ? 0 : WS_EX_NOACTIVATE)));
        if (keyboard)
        {
            // Typed in: it has the focus, and goes when another window takes it (unless a dialog of its own did).
            Deactivated += (_, _) =>
            {
                if (!Holding && IsLoaded) Dispatcher.BeginInvoke(() => { if (!IsActive && !Holding) Close(); }, DispatcherPriority.Background);
            };
        }
        else
        {
            HwndSource.FromHwnd(_handle)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (msg != WM_MOUSEACTIVATE || _typing) return IntPtr.Zero;
                handled = true; // clicked: the window the user works in keeps the focus
                return MA_NOACTIVATE;
            });
        }
        _watch.Tick += (_, _) => Watch();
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

    /// <summary>A click anywhere but the flyout and its widget closes it (the widget's own click toggles it).</summary>
    private void Watch()
    {
        if (PresentationSource.FromVisual(_anchor) is null)
        {
            Close(); // the widget went (its dock was rebuilt)
            return;
        }
        var down = NativeMethods.IsKeyDown(0x01) || NativeMethods.IsKeyDown(0x02) || NativeMethods.IsKeyDown(0x04);
        if (down && !_wasDown && !Holding && !Over(_handle) && !OverAnchor()) Close();
        _wasDown = down;
    }

    private static bool Over(IntPtr window) => NativeMethods.GetWindowRect(window, out var r) && PointerIn(r);

    private bool OverAnchor() => PointerIn(ScreenRect(_anchor));

    /// <summary>Whether the pointer is there, asked of Windows (WPF's own idea can be stale).</summary>
    internal static bool PointerIn(NativeMethods.RECT r)
    {
        NativeMethods.GetCursorPos(out var p);
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    internal static NativeMethods.RECT ScreenRect(FrameworkElement view)
    {
        var a = view.PointToScreen(new Point(0, 0));
        var b = view.PointToScreen(new Point(view.ActualWidth, view.ActualHeight));
        return new NativeMethods.RECT
        {
            Left = (int)Math.Min(a.X, b.X), Top = (int)Math.Min(a.Y, b.Y), Right = (int)Math.Max(a.X, b.X), Bottom = (int)Math.Max(a.Y, b.Y),
        };
    }

    /// <summary>Next to the widget, away from the screen edge it's nearest (a dock's edge), kept on its screen.</summary>
    private void Place()
    {
        if (PresentationSource.FromVisual(_anchor) is not null) PlaceBeside(_handle, _anchor, _horizontal);
    }

    /// <summary>Puts a window next to a widget, as its flyout is.</summary>
    internal static void PlaceBeside(IntPtr window, FrameworkElement widget, bool horizontal)
    {
        var anchor = ScreenRect(widget);
        var monitor = DisplaySetup.Current().FromRect(anchor);
        var work = monitor.Work;
        NativeMethods.GetWindowRect(window, out var mine);
        int w = mine.Width, h = mine.Height, gap = (int)Math.Round(Gap * monitor.Scale);
        var (x, y) = FlyoutPlace(anchor, work, w, h, gap, horizontal);
        NativeMethods.SetWindowPos(window, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010); // topmost, no size, no activation
    }

    /// <summary>
    /// Where a flyout of <paramref name="w"/>×<paramref name="h"/> goes for a widget at <paramref name="anchor"/>
    /// (screen pixels): above or below it in a row of things (<paramref name="horizontal"/>), beside it in
    /// a column, away from the nearer edge of the work area.
    /// </summary>
    public static (int X, int Y) FlyoutPlace(NativeMethods.RECT anchor, NativeMethods.RECT work, int w, int h, int gap, bool horizontal = true)
    {
        var side = horizontal
            ? work.Bottom - anchor.Bottom <= anchor.Top - work.Top ? 0 : 1
            : anchor.Left - work.Left <= work.Right - anchor.Right ? 2 : 3;
        int x, y;
        switch (side)
        {
            case 0: // bottom: above it
                x = (anchor.Left + anchor.Right - w) / 2;
                y = anchor.Top - gap - h;
                break;
            case 1: // top: below it
                x = (anchor.Left + anchor.Right - w) / 2;
                y = anchor.Bottom + gap;
                break;
            case 2: // left: to its right
                x = anchor.Right + gap;
                y = (anchor.Top + anchor.Bottom - h) / 2;
                break;
            default: // right: to its left
                x = anchor.Left - gap - w;
                y = (anchor.Top + anchor.Bottom - h) / 2;
                break;
        }
        // Kept inside the work area, but never further from the widget than the gap: the area may stop
        // well before the dock (Explorer keeping its hidden taskbar's space too).
        int left = work.Left, top = work.Top, right = work.Right, bottom = work.Bottom;
        if (side == 0) bottom = Math.Max(bottom, anchor.Top);
        else if (side == 1) top = Math.Min(top, anchor.Bottom);
        else if (side == 2) left = Math.Min(left, anchor.Right);
        else right = Math.Max(right, anchor.Left);
        x = Math.Clamp(x, left + gap, Math.Max(left + gap, right - gap - w));
        y = Math.Clamp(y, top + gap, Math.Max(top + gap, bottom - gap - h));
        return (x, y);
    }
}
