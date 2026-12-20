using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Huma.Core.Native;
using Microsoft.Win32;
using RECT = Huma.Core.Native.NativeMethods.RECT;

namespace Huma.Core.Widgets;

/// <summary>
/// Every virtual desktop in small, shown while the pointer rests on the desktops' widget: its
/// wallpaper, and its windows where they are, live (Windows draws them, DWM thumbnails: HDE keeps no
/// copies). Only the windows of the screen the widget is on. Click one to go there.
/// </summary>
internal sealed class DesktopsPreview : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14, DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const double TileHeight = 116, SmallestWidth = 110;

    private static DesktopsPreview? _open;
    private static (FrameworkElement Anchor, bool Horizontal)? _pending;
    private static readonly DispatcherTimer OpenTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private readonly FrameworkElement _anchor;
    private readonly bool _horizontal;
    private readonly IntPtr _handle;
    private readonly StackPanel _rows = new() { Margin = new Thickness(6) };
    private readonly List<(Border Screen, Guid Desktop, RECT Monitor)> _screens = new();
    private readonly List<WindowThumbnail> _thumbnails = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string _shown = "";
    private int _away, _ticks;

    static DesktopsPreview() => OpenTimer.Tick += (_, _) =>
    {
        OpenTimer.Stop();
        if (_pending is not { } next) return;
        _pending = null;
        Open(next.Anchor, next.Horizontal);
    };

    /// <summary>Whether it's showing for a widget in <paramref name="window"/> (a dock that hides itself stays out meanwhile).</summary>
    public static bool IsOpenOn(Window window) => _open is { } open && GetWindow(open._anchor) == window;

    /// <summary>The pointer came onto the widget: shown after a moment.</summary>
    public static void Hover(FrameworkElement anchor, bool horizontal)
    {
        if (_open?._anchor == anchor || WidgetFlyout.IsOpen) return;
        _pending = (anchor, horizontal);
        OpenTimer.Stop();
        OpenTimer.Start();
    }

    /// <summary>The pointer left the widget before it showed. (Once shown, it watches the pointer itself.)</summary>
    public static void Leave()
    {
        OpenTimer.Stop();
        _pending = null;
    }

    /// <summary>The widget was clicked, dragged, or went.</summary>
    public static void CloseNow()
    {
        Leave();
        _open?.Close();
    }

    private static void Open(FrameworkElement anchor, bool horizontal)
    {
        _open?.Close();
        if (PresentationSource.FromVisual(anchor) is null || WidgetFlyout.IsOpen) return;
        try
        {
            _open = new DesktopsPreview(anchor, horizontal);
            _open.Fill();
            _open.Show();
        }
        catch (Exception ex)
        {
            Log.Error("The desktops' preview failed", ex);
            _open?.Close();
        }
    }

    private DesktopsPreview(FrameworkElement anchor, bool horizontal)
    {
        (_anchor, _horizontal) = (anchor, horizontal);
        Title = "HUMA desktops preview";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -32000; // placed once its size is known
        SetResourceReference(BackgroundProperty, "Huma.MenuBackground");
        SetResourceReference(BorderBrushProperty, "Huma.MenuBorder");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        SetResourceReference(FontSizeProperty, "Huma.FontSize");
        SetResourceReference(FontFamilyProperty, "Huma.FontFamily");
        BorderThickness = new Thickness(1);
        Content = _rows;

        _handle = new WindowInteropHelper(this).EnsureHandle();
        var ex = (long)NativeMethods.GetWindowLongPtr(_handle, GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(_handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        var round = Theme.Corners.Menu > 0 ? 2 /* DWMWCP_ROUND */ : 1 /* DWMWCP_DONOTROUND */;
        DwmSetWindowAttribute(_handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        HwndSource.FromHwnd(_handle)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled = true; // clicked: the window the user works in keeps the focus
            return MA_NOACTIVATE;
        });

        _watch.Tick += (_, _) => Watch();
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
            Clear();
            if (_open == this) _open = null;
        };
    }

    /// <summary>Closed once the pointer has been off it and the widget for a moment; meanwhile, kept as the desktops are.</summary>
    private void Watch()
    {
        if (PresentationSource.FromVisual(_anchor) is null)
        {
            Close(); // the widget went (its dock was rebuilt)
            return;
        }
        NativeMethods.GetWindowRect(_handle, out var own);
        _away = WidgetFlyout.PointerIn(own) || WidgetFlyout.PointerIn(WidgetFlyout.ScreenRect(_anchor)) ? 0 : _away + 1;
        if (_away >= 2) Close();
        else if (++_ticks % 5 == 0 && Signature() != _shown) Fill(); // once a second
    }

    private static string Signature()
    {
        var desktops = VirtualDesktops.List();
        return string.Join("|", desktops.Select(d => d.Id + d.Name)) + ">" + VirtualDesktops.Current() + ">"
               + string.Join("|", Windows().Select(w => $"{w.Handle}{w.Desktop}{w.Bounds.Left},{w.Bounds.Top},{w.Bounds.Right},{w.Bounds.Bottom}"));
    }

    private void Clear()
    {
        foreach (var thumbnail in _thumbnails) thumbnail.Dispose();
        _thumbnails.Clear();
    }

    /// <summary>A picture per desktop, in rows as wide as the screen allows; the windows go in once it's laid out (<see cref="PlaceAll"/>).</summary>
    private void Fill()
    {
        Clear();
        _shown = Signature();
        _screens.Clear();
        _rows.Children.Clear();
        var monitor = DisplaySetup.Current().FromRect(WidgetFlyout.ScreenRect(_anchor));
        var desktops = VirtualDesktops.List();
        var current = VirtualDesktopControl.CurrentIndex(desktops);
        if (desktops.Count == 0) desktops.Add(new VirtualDesktops.Desktop(Guid.Empty, Loc.Format("HumaVirtualDesktopNumber", 1)));
        var (perRow, width, height) = Tiles(desktops.Count, monitor.Bounds.Width, monitor.Bounds.Height, monitor.Work.Width / monitor.Scale * 0.94, monitor.Work.Height / monitor.Scale * 0.8);
        StackPanel? row = null;
        for (var i = 0; i < desktops.Count; i++)
        {
            if (i % perRow == 0) _rows.Children.Add(row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center });
            row!.Children.Add(Tile(desktops[i], i, i == current || (current < 0 && i == 0), monitor, width, height));
        }
        if (IsLoaded) Dispatcher.InvokeAsync(PlaceAll, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// How many desktops go in a row and how big each is (DIPs), with the screen's proportions: the usual
    /// height, smaller if they wouldn't fit, then in more rows.
    /// </summary>
    internal static (int PerRow, double Width, double Height) Tiles(int count, double screenWidth, double screenHeight, double roomWide, double roomHigh)
    {
        const double around = 20, below = 48;
        var shape = Math.Clamp(screenWidth / screenHeight, 0.4, 4);
        var height = TileHeight;
        while (true)
        {
            var width = Math.Round(height * shape);
            var perRow = Math.Clamp((int)(roomWide / (width + around)), 1, count);
            var rows = (count + perRow - 1) / perRow;
            if ((rows == 1 || height * shape <= SmallestWidth) && rows * (height + below) <= roomHigh || height < 40) return (perRow, width, Math.Round(height));
            height -= 4;
        }
    }

    private FrameworkElement Tile(VirtualDesktops.Desktop desktop, int index, bool current, MonitorInfo monitor, double width, double height)
    {
        var wallpaper = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ShowWallpaper(wallpaper, WallpaperOf(desktop, index), (int)Math.Ceiling(width * monitor.Scale));
        var screen = new Border { Width = width, Height = height, Background = SystemColors.DesktopBrush, ClipToBounds = true, Child = wallpaper };
        _screens.Add((screen, desktop.Id, monitor.Bounds));
        var frame = new Border { BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Child = screen };
        if (current) frame.SetResourceReference(Border.BorderBrushProperty, "Huma.Accent");
        var name = new TextBlock
        {
            Text = desktop.Name, MaxWidth = width, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 5), FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var tile = Widget.Rounded(new Border
        {
            Padding = new Thickness(6), Margin = new Thickness(2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Child = new StackPanel { Children = { name, frame } },
        });
        System.Windows.Automation.AutomationProperties.SetName(tile, desktop.Name);
        tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            Close();
            if (!current) await VirtualDesktopControl.SwitchTo(index);
        };
        return tile;
    }

    /// <summary>Next to the widget; then each desktop's windows in its picture, the front ones last (over the others).</summary>
    private void PlaceAll()
    {
        if (!IsLoaded || PresentationSource.FromVisual(_anchor) is null) return;
        WidgetFlyout.PlaceBeside(_handle, _anchor, _horizontal);
        Clear();
        var dpi = VisualTreeHelper.GetDpi(this);
        var windows = Windows();
        var now = VirtualDesktops.Current();
        foreach (var (screen, desktop, monitor) in _screens)
        {
            if (!screen.IsVisible) continue;
            var at = screen.TransformToAncestor(this).Transform(new Point(0, 0));
            var picture = new RECT
            {
                Left = (int)Math.Round(at.X * dpi.DpiScaleX), Top = (int)Math.Round(at.Y * dpi.DpiScaleY),
                Right = (int)Math.Round((at.X + screen.ActualWidth) * dpi.DpiScaleX), Bottom = (int)Math.Round((at.Y + screen.ActualHeight) * dpi.DpiScaleY),
            };
            // A window Windows names no desktop for is on all of them (pinned), or there's only one.
            foreach (var window in windows.Where(w => (w.Desktop ?? (w.Everywhere ? desktop : now ?? desktop)) == desktop))
            {
                var thumbnail = new WindowThumbnail(_handle, window.Handle);
                if (!thumbnail.IsValid) continue;
                var (wide, high) = thumbnail.SourceSize();
                if (Fit(window.Bounds, monitor, picture, wide, high) is not { } part)
                {
                    thumbnail.Dispose();
                    continue;
                }
                thumbnail.Show(part.Destination, part.Source);
                _thumbnails.Add(thumbnail);
            }
        }
    }

    /// <summary>
    /// Where a window at <paramref name="window"/> goes in the <paramref name="picture"/> of its screen, and
    /// the part of it that's on that screen (its picture is <paramref name="wide"/>×<paramref name="high"/>
    /// pixels); null if none is.
    /// </summary>
    internal static (RECT Destination, RECT Source)? Fit(RECT window, RECT monitor, RECT picture, int wide, int high)
    {
        int left = Math.Max(window.Left, monitor.Left), top = Math.Max(window.Top, monitor.Top);
        int right = Math.Min(window.Right, monitor.Right), bottom = Math.Min(window.Bottom, monitor.Bottom);
        if (left >= right || top >= bottom || wide <= 0 || high <= 0) return null;
        double sx = (double)picture.Width / monitor.Width, sy = (double)picture.Height / monitor.Height;
        double px = (double)wide / window.Width, py = (double)high / window.Height;
        return (new RECT
        {
            Left = picture.Left + (int)Math.Round((left - monitor.Left) * sx), Top = picture.Top + (int)Math.Round((top - monitor.Top) * sy),
            Right = picture.Left + (int)Math.Round((right - monitor.Left) * sx), Bottom = picture.Top + (int)Math.Round((bottom - monitor.Top) * sy),
        }, new RECT
        {
            Left = (int)Math.Round((left - window.Left) * px), Top = (int)Math.Round((top - window.Top) * py),
            Right = (int)Math.Round((right - window.Left) * px), Bottom = (int)Math.Round((bottom - window.Top) * py),
        });
    }

    // ------------------------------------------------------------ the windows

    /// <param name="Desktop">The desktop it's on; null: Windows names none.</param>
    /// <param name="Everywhere">It's on every desktop (pinned there).</param>
    private sealed record Seen(IntPtr Handle, Guid? Desktop, bool Everywhere, RECT Bounds);

    /// <summary>The windows the taskbar would list, on every desktop and not minimized, the one at the back first.</summary>
    private static List<Seen> Windows()
    {
        var found = new List<Seen>();
        var several = VirtualDesktops.List().Count > 1;
        var now = VirtualDesktops.Current();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var away = OwnDesktops.Running && OwnDesktops.IsAway(hwnd); // hidden by HDE: on another of its desktops
            if (!away && !NativeMethods.IsWindowVisible(hwnd) || IsIconic(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
            var ex = (long)NativeMethods.GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & 0x40000 /* WS_EX_APPWINDOW */) == 0) return true; // spared the questions below
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0) cloaked = 0;
            var desktop = VirtualDesktopControl.DesktopOf(hwnd);
            var owned = GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero;
            if (!WindowTracker.IsListed(ex, owned, cloaked, desktop is null || now is null ? null : desktop == now)) return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT bounds, Marshal.SizeOf<RECT>()) != 0) NativeMethods.GetWindowRect(hwnd, out bounds);
            if (bounds.Width > 0 && bounds.Height > 0) found.Add(new Seen(hwnd, desktop, several && desktop is null, bounds));
            return true;
        }, IntPtr.Zero);
        found.Reverse();
        return found;
    }

    // ------------------------------------------------------------ the wallpaper

    private static readonly Dictionary<string, (DateTime Written, int Width, ImageSource Picture)> Wallpapers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The desktop's own wallpaper (Windows 11 keeps one for each; HDE's own desktops too), else the one in use.</summary>
    private static string? WallpaperOf(VirtualDesktops.Desktop desktop, int index)
    {
        if (OwnDesktops.Running)
        {
            var own = DesktopPlans.Current.HdeWallpapers;
            if (index < own.Count && LocalFile.Find(own[index]) is { } chosen) return chosen;
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops\{desktop.Id:B}");
            if (LocalFile.Find(key?.GetValue("Wallpaper") as string) is { } its) return its;
        }
        var text = new System.Text.StringBuilder(520);
        return SystemParametersInfo(0x0073 /* SPI_GETDESKWALLPAPER */, (uint)text.Capacity, text, 0) ? LocalFile.Find(text.ToString()) : null;
    }

    /// <summary>Decoded at the size shown, on another thread; none (or not a picture): the desktop's colour stays.</summary>
    private static async void ShowWallpaper(Image view, string? file, int width)
    {
        if (file is null) return;
        try
        {
            var written = File.GetLastWriteTimeUtc(file);
            if (!Wallpapers.TryGetValue(file, out var known) || known.Written != written || known.Width < width)
            {
                var picture = await Task.Run(() =>
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
                    image.DecodePixelWidth = width;
                    image.UriSource = new Uri(file);
                    image.EndInit();
                    image.Freeze();
                    return image;
                });
                if (Wallpapers.Count >= 12) Wallpapers.Clear();
                Wallpapers[file] = known = (written, width, picture);
            }
            view.Source = known.Picture;
        }
        catch (Exception ex)
        {
            Log.Error($"The wallpaper {file} couldn't be shown in the desktops' preview", ex);
        }
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint param, System.Text.StringBuilder value, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
