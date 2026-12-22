using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Huma.Core.Native;

namespace Huma;

/// <summary>
/// What shows while HDE starts: its mark, the icon of each module that's on (faint until it has
/// started), a bar and which module is starting now, all in the user's theme.
///
/// Modules start on the UI thread and keep it busy, so this has a thread of its own: it shows at
/// once and keeps moving. Everything it needs of the theme is taken before that thread starts.
/// It never takes the focus, and what opens meanwhile (a question of a module's) goes over it: while
/// one of HDE's own windows is open, the splash steps aside (started with Windows, HDE may not bring its
/// windows to the front, and a question left behind the splash held HDE up unseen). Windows doesn't
/// tell of a message box showing, so it looks: a few times a second, only while HDE starts.
/// </summary>
internal sealed class Splash
{
    private const double Inner = 380;

    /// <summary>The theme's part, taken on the UI thread; every brush is frozen.</summary>
    internal sealed record Look(Brush Back, Brush Edge, Brush Text, Brush Hint, Brush Accent, Brush Track, Brush TrackEdge, FontFamily Font, double FontSize, double Corner, bool Bevel)
    {
        public static Look Now() => new(
            Theme.Brush(ThemeColor.Dialog), Theme.Outline(ThemeColor.MenuBorder), Theme.Brush(ThemeColor.Text), Theme.Brush(ThemeColor.Hint),
            Theme.Brush(ThemeColor.Accent), Theme.Brush(ThemeColor.Input), Theme.Bevelled ? Theme.Edge(sunken: true) : Theme.Brush(ThemeColor.MenuBorder),
            Theme.Font, Theme.FontSize, Theme.Corners.Menu, Theme.Bevelled);
    }

    private readonly IReadOnlyList<(string Id, string Name)> _modules;
    private readonly Look _look;
    private Dispatcher? _dispatcher;

    // The splash thread's: made there, not here.
    private Window? _window;
    private IntPtr _handle;
    private DispatcherTimer? _aside;
    private readonly List<Image> _icons = new();
    private Border _fill = null!;
    private TextBlock _status = null!, _count = null!;

    private Splash(IReadOnlyList<(string Id, string Name)> modules, Look look)
    {
        _modules = modules;
        _look = look;
    }

    /// <summary>Shows it for these modules, in the order they start. Null if it couldn't (HDE starts without it).</summary>
    public static Splash? Show(IReadOnlyList<(string Id, string Name)> modules)
    {
        try
        {
            var splash = new Splash(modules, Look.Now());
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() => splash.Run(ready)) { IsBackground = true, Name = "HDE splash" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(); // only until it can be told things: it makes its window meanwhile
            return splash;
        }
        catch (Exception ex)
        {
            Log.Error("The splash screen failed", ex);
            return null;
        }
    }

    private void Run(ManualResetEventSlim ready)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        ready.Set();
        // Nothing that goes wrong here may end HDE.
        _dispatcher.UnhandledException += (_, e) =>
        {
            Log.Error("The splash screen failed", e.Exception);
            e.Handled = true;
        };
        try
        {
            _window = MakeWindow();
            _window.Show();
            _window.Topmost = false; // in front of what was open, but under what opens from now on
            _aside = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => StepAside(), _dispatcher);
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            Log.Error("The splash screen failed", ex);
        }
    }

    /// <summary>A module is about to start: its name shows and the bar goes on towards its end.</summary>
    public void Starting(int index) => Tell(() =>
    {
        _status.Text = Loc.Format("SplashStarting", _modules[index].Name);
        _count.Text = $"{index + 1} / {_modules.Count}";
        // Most of the way, ever slower: how long it takes isn't known.
        MoveTo((index + 0.85) / _modules.Count, TimeSpan.FromSeconds(2.5));
    });

    /// <summary>A module started (its icon lights up), or failed to (it stays faint).</summary>
    public void Started(int index, bool ok) => Tell(() =>
    {
        MoveTo((index + 1.0) / _modules.Count, TimeSpan.FromMilliseconds(150));
        if (ok) _icons[index].BeginAnimation(UIElement.OpacityProperty, Calm(new DoubleAnimation(1, TimeSpan.FromMilliseconds(250))));
    });

    /// <summary>HDE is ready: it fades away and its thread ends.</summary>
    public void Close() => Tell(() =>
    {
        _status.Text = Loc.Get("SplashReady");
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { BeginTime = TimeSpan.FromMilliseconds(150) };
        fade.Completed += (_, _) =>
        {
            _aside?.Stop();
            _window?.Close();
            Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        };
        _window!.BeginAnimation(UIElement.OpacityProperty, fade);
    });

    private void Tell(Action what) => _dispatcher?.BeginInvoke(() => { if (_window is not null) what(); });

    private void MoveTo(double part, TimeSpan time) => _fill.BeginAnimation(FrameworkElement.WidthProperty,
        Calm(new DoubleAnimation(Math.Clamp(part, 0, 1) * BarRoom, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));

    /// <summary>
    /// Few frames a second: each one draws the whole see-through window, and WPF's locks and drawing
    /// thread are shared with the modules starting meanwhile (at 60 a second they took a tenth longer).
    /// </summary>
    private static T Calm<T>(T animation) where T : AnimationTimeline
    {
        Timeline.SetDesiredFrameRate(animation, 15);
        return animation;
    }

    private double BarRoom => Inner - 2; // inside the bar's edge

    private Window MakeWindow()
    {
        var window = new Window
        {
            Title = Loc.Get("SplashTitle"), WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false,
            SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            FontFamily = _look.Font, FontSize = _look.FontSize, Foreground = _look.Text, UseLayoutRounding = true, Content = MakeContent(),
        };
        // Not an app's window: the docks, the window switcher and the window rules leave it alone.
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            const int exStyle = -20, toolWindow = 0x80, noActivate = 0x08000000;
            NativeMethods.SetWindowLongPtr(handle, exStyle, NativeMethods.GetWindowLongPtr(handle, exStyle) | toolWindow | noActivate);
            _handle = handle;
        };
        return window;
    }

    /// <summary>Hidden while HDE has a window of its own open (not a tool window or one on top of everything: docks, gardens), shown again after.</summary>
    private void StepAside()
    {
        if (_window is null) return;
        var asking = false;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (hwnd == _handle || !NativeMethods.IsWindowVisible(hwnd)) return true;
            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != Environment.ProcessId) return true;
            const long topmost = 0x8, toolWindow = 0x80, noActivate = 0x08000000, transparent = 0x20;
            if ((NativeMethods.GetWindowLongPtr(hwnd, -20).ToInt64() & (topmost | toolWindow | noActivate | transparent)) != 0) return true;
            asking = true;
            return false;
        }, IntPtr.Zero);
        var shown = asking ? Visibility.Hidden : Visibility.Visible;
        if (_window.Visibility != shown) _window.Visibility = shown;
    }

    internal FrameworkElement MakeContent()
    {
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        name.Children.Add(new TextBlock { Text = "HUMA", FontSize = _look.FontSize * 2.1, FontWeight = FontWeights.Bold });
        name.Children.Add(new TextBlock { Text = "Desktop Environment", Foreground = _look.Hint, FontSize = _look.FontSize * 1.1 });
        var top = new StackPanel { Orientation = Orientation.Horizontal, Children = { HumaIcons.View(HumaIcons.Hde, 64), name } };

        var icons = new WrapPanel { Margin = new Thickness(-4, 20, -4, 16) };
        foreach (var (id, module) in _modules)
        {
            var icon = HumaIcons.View(id, 28);
            icon.Margin = new Thickness(4);
            icon.Opacity = 0.25;
            System.Windows.Automation.AutomationProperties.SetName(icon, module);
            _icons.Add(icon);
            icons.Children.Add(icon);
        }

        var height = _look.Bevel ? 14 : 6;
        var round = new CornerRadius(_look.Bevel ? 0 : Math.Min(_look.Corner, height / 2.0));
        _fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = _look.Accent, CornerRadius = round };
        var bar = new Border
        {
            Width = Inner, Height = height, Background = _look.Track, BorderBrush = _look.TrackEdge, BorderThickness = new Thickness(1), CornerRadius = round,
            Child = _fill, HorizontalAlignment = HorizontalAlignment.Left,
        };

        _status = new TextBlock { Text = Loc.Get("SplashLoading"), TextTrimming = TextTrimming.CharacterEllipsis };
        _count = new TextBlock { Foreground = _look.Hint, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(_count, Dock.Right);
        var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { _count, _status } };

        return new Border
        {
            Background = _look.Back, BorderBrush = _look.Edge, BorderThickness = new Thickness(_look.Bevel ? 2 : 1),
            CornerRadius = new CornerRadius(_look.Bevel ? 0 : _look.Corner * 1.5), Padding = new Thickness(26, 24, 26, 18),
            Child = new StackPanel { Width = Inner, Children = { top, icons, bar, line } },
        };
    }
}
