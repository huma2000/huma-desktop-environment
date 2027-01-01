using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Huma.Core;

/// <summary>
/// A frame HDE draws for its own windows (settings, dialogs) in place of Windows' title bar and
/// edges, when the theme has one (<see cref="Theme.Frame"/>): what every such frame shares. It's put
/// round the window's content; moving, resizing, snapping and the system menu stay Windows'.
/// </summary>
public abstract class OwnFrame : Panel
{
    private readonly Window _window;
    private readonly UIElement _content;
    private readonly ThemeFrame _look;
    private readonly DependencyPropertyDescriptor _titleProperty = DependencyPropertyDescriptor.FromProperty(Window.TitleProperty, typeof(Window));

    private protected OwnFrame(Window window, UIElement content, ThemeFrame look)
    {
        _window = window;
        _content = content;
        _look = look;
        Children.Add(content);
        _window.Activated += OnActive;
        _window.Deactivated += OnActive;
        _titleProperty.AddValueChanged(_window, Relayout);
        _window.Closed += OnClosed;
    }

    /// <summary>
    /// Let go of the window once it's closed: the title's watch is kept by WPF for good (the property's
    /// descriptor is shared), and would keep the window and everything in it alive after it closes.
    /// </summary>
    private void OnClosed(object? sender, EventArgs e) => Unhook();

    private void Unhook()
    {
        _window.Closed -= OnClosed;
        _window.Activated -= OnActive;
        _window.Deactivated -= OnActive;
        _titleProperty.RemoveValueChanged(_window, Relayout);
        _source?.RemoveHook(WndProc);
    }

    private protected Window Owner => _window;
    private protected UIElement Body => _content;
    private protected ThemeFrame Look => _look;
    internal bool Active => _window.IsActive;
    private protected bool Resizable => _window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
    private protected void Zoom() => _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Windows 11 may round the window's corners.</summary>
    protected abstract bool Round { get; }

    /// <summary>What's at a point of the window (in DIPs), as Windows wants it told (HTCAPTION, HTLEFT…).</summary>
    protected abstract int HitTest(double x, double y);

    protected abstract void Repaint();

    /// <summary>Cuts the window to the frame's shape, if it isn't a plain box.</summary>
    protected virtual void Cut() { }

    /// <summary>
    /// Gives <paramref name="window"/> the frame the theme asks for: one of HDE's, or Windows'
    /// own again. Windows that draw their own (no title bar, see-through, or a chrome of their own)
    /// are left alone.
    /// </summary>
    public static void Update(Window window)
    {
        var frame = window.Content as OwnFrame;
        if (frame is null && (window.WindowStyle == WindowStyle.None || window.AllowsTransparency || WindowChrome.GetWindowChrome(window) is not null)) return;
        var wanted = Theme.Frame;
        if (frame is not null)
        {
            if (frame._look == wanted)
            {
                frame.Relayout(null, EventArgs.Empty);
                return;
            }
            frame.Remove();
        }
        if (wanted == ThemeFrame.Windows || window.Content is not UIElement content) return;
        window.Content = null;
        frame = wanted == ThemeFrame.BeOS ? new HaikuFrame(window, content) : new PeriodFrame(window, content, wanted);
        window.Content = frame;
        frame.Chrome();
    }

    private void Remove()
    {
        Unhook();
        _window.Content = null;
        Children.Remove(_content);
        _window.Content = _content;
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return;
        SetWindowRgn(handle, IntPtr.Zero, true);
        Corners(handle, 0);
        FrameChanged(handle);
    }

    private HwndSource? _source;

    /// <summary>
    /// Takes over the window's frame: Windows draws none (the whole window is ours to draw), and
    /// its title bar moves it, the frame's edges resize it. Not WPF's WindowChrome: it sets the window's
    /// shape itself on every move, which would undo a frame's own (a Haiku tab's).
    /// </summary>
    private void Chrome()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        _source = HwndSource.FromHwnd(handle);
        if (_source is null) return;
        _source.AddHook(WndProc);
        Corners(handle, Round ? 2 : 1);
        FrameChanged(handle);
        Cut();
    }

    private static void FrameChanged(IntPtr handle) =>
        SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020 /* NOSIZE NOMOVE NOZORDER NOACTIVATE FRAMECHANGED */);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084, WM_NCACTIVATE = 0x0086, WM_SIZE = 0x0005;
        switch (msg)
        {
            case WM_NCCALCSIZE when wParam != IntPtr.Zero:
                // No frame of Windows'. Maximized, Windows hangs the frame off the screen's edges: keep the window on it.
                if (_window.WindowState == WindowState.Maximized)
                {
                    var p = Marshal.PtrToStructure<NcCalcSizeParams>(lParam);
                    // As Windows hangs it for the window's screen's DPI, not the main screen's.
                    var dpi = GetDpiForWindow(hwnd) is var d and > 0 ? d : 96u;
                    var x = GetSystemMetricsForDpi(32 /* SM_CXFRAME */, dpi) + GetSystemMetricsForDpi(92 /* SM_CXPADDEDBORDER */, dpi);
                    var y = GetSystemMetricsForDpi(33 /* SM_CYFRAME */, dpi) + GetSystemMetricsForDpi(92, dpi);
                    p.Left += x; p.Top += y; p.Right -= x; p.Bottom -= y;
                    Marshal.StructureToPtr(p, lParam, false);
                }
                handled = true;
                return IntPtr.Zero;
            case WM_NCACTIVATE:
                // Keeps Windows from painting its own frame on activation changes.
                handled = true;
                return DefWindowProc(hwnd, msg, wParam, new IntPtr(-1));
            case WM_NCHITTEST:
                handled = true;
                return new IntPtr(Hit(hwnd, lParam));
            case WM_SIZE:
                Dispatcher.BeginInvoke(Cut, System.Windows.Threading.DispatcherPriority.Render);
                break;
        }
        return IntPtr.Zero;
    }

    private int Hit(IntPtr hwnd, IntPtr lParam)
    {
        GetWindowRect(hwnd, out var rect);
        var s = Scale;
        return HitTest(((short)(lParam.ToInt64() & 0xFFFF) - rect.Left) / s, ((short)((lParam.ToInt64() >> 16) & 0xFFFF) - rect.Top) / s);
    }

    private void OnActive(object? sender, EventArgs e) => Repaint();

    private void Relayout(object? sender, EventArgs e)
    {
        InvalidateMeasure();
        Repaint();
        Dispatcher.BeginInvoke(Cut, System.Windows.Threading.DispatcherPriority.Render);
    }

    private protected double Scale => PresentationSource.FromVisual(_window)?.CompositionTarget?.TransformToDevice.M11 ?? VisualTreeHelper.GetDpi(_window).DpiScaleX;

    private static void Corners(IntPtr handle, int preference) // 0: as Windows likes, 1: square, 2: round
    {
        if (handle != IntPtr.Zero) DwmSetWindowAttribute(handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref preference, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NcCalcSizeParams { public int Left, Top, Right, Bottom; } // the first of its rectangles is all that's changed

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr region, bool redraw);
}
