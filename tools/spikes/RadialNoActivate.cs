using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Huma.Core;

namespace Huma.Spikes;

/// <summary>
/// Question: can a radial menu be clicked without taking the focus, so the keys it sends (Ctrl+C,
/// say) go to the window the user was working in?
///
/// The window is WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST: showing it or clicking it
/// doesn't activate it, so the window in front stays in front and SendInput's keys reach it.
/// <c>--check</c> shows it far off screen and only checks that the window in front didn't change.
/// </summary>
internal static class RadialNoActivate
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;
    private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;

    public static int Run(bool check)
    {
        var result = 0;
        var thread = new Thread(() => result = Show(check));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }

    private static int Show(bool check)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var before = GetForegroundWindow();
        var window = Menu(check);
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var ex = (long)GetWindowLongPtr(handle, GWL_EXSTYLE);
            SetWindowLongPtr(handle, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST));
            // Clicks: Windows asks before activating; the answer is no.
            HwndSource.FromHwnd(handle)!.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
                handled = true;
                return MA_NOACTIVATE;
            });
        };
        var code = 0;
        if (check)
        {
            window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
            {
                var after = GetForegroundWindow();
                var handle = new WindowInteropHelper(window).Handle;
                code = after == before && after != handle ? 0 : 2;
                Console.WriteLine(code == 0
                    ? "OK: the menu showed and the window in front stayed in front."
                    : $"FAILED: the window in front changed ({before:X} -> {after:X}; the menu is {handle:X}).");
                window.Close();
                app.Shutdown();
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        else
        {
            Console.WriteLine("Click into a text editor, then on the menu's buttons: the keys go to the editor.");
            Console.WriteLine("Close the menu with its x button.");
            window.Closed += (_, _) => app.Shutdown();
        }
        window.Show();
        app.Run();
        return code;
    }

    private static Window Menu(bool check)
    {
        var panel = new WrapPanel { Margin = new Thickness(12) };
        foreach (var (title, keys) in new[] { ("Copy", "Ctrl+C"), ("Paste", "Ctrl+V"), ("Undo", "Ctrl+Z"), ("Select all", "Ctrl+A") })
        {
            var button = new Button { Content = title, Margin = new Thickness(4), Padding = new Thickness(10, 6, 10, 6), Focusable = false };
            button.Click += (_, _) => HumaActions.Run(new HumaAction { Kind = HumaActionKind.Keys, Target = keys });
            panel.Children.Add(button);
        }
        var close = new Button { Content = "x", Margin = new Thickness(4), Padding = new Thickness(10, 6, 10, 6), Focusable = false };
        panel.Children.Add(close);
        var window = new Window
        {
            Title = "HUMA radial spike", Content = panel, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowActivated = false,
            ShowInTaskbar = false, Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = check ? -32000 : SystemParameters.WorkArea.Right - 420, Top = check ? -32000 : SystemParameters.WorkArea.Bottom - 120,
        };
        close.Click += (_, _) => window.Close();
        return window;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
}
