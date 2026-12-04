using System.Windows;
using System.Windows.Interop;

namespace Jardines.Services;

/// <summary>
/// An optional "Peek" button on the taskbar: a window that always stays minimized. Clicking its
/// taskbar button would restore it; instead, that click shows the gardens above all windows (or
/// puts them back).
/// </summary>
internal static class PeekTaskbarButton
{
    private const int WM_SYSCOMMAND = 0x0112, SC_RESTORE = 0xF120;
    private static Window? _window;

    /// <summary>Shows or removes the button, as the settings say. Also renames it after a language change.</summary>
    public static void Apply(GardenManager manager)
    {
        var on = manager.Config.PeekTaskbarButton;
        if (!on)
        {
            _window?.Close();
            _window = null;
            return;
        }
        if (_window is not null)
        {
            _window.Title = Loc.Get("PeekTaskbarTitle");
            return;
        }

        var w = new Window
        {
            Title = Loc.Get("PeekTaskbarTitle"),
            ShowInTaskbar = true,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = false,
            Width = 1,
            Height = 1,
            Left = -32000,
            Top = -32000,
            WindowState = WindowState.Minimized,
        };
        w.SourceInitialized += (_, _) =>
            HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)?.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
            {
                // The taskbar restores a minimized window with SC_RESTORE: peek instead.
                if (msg == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_RESTORE)
                {
                    handled = true;
                    manager.PeekFromTaskbar();
                }
                return IntPtr.Zero;
            });
        // Restored some other way (e.g. Win+Shift+number): peek and go back down.
        w.StateChanged += (_, _) =>
        {
            if (w.WindowState == WindowState.Minimized) return;
            w.WindowState = WindowState.Minimized;
            manager.PeekFromTaskbar();
        };
        w.Show();
        _window = w;
    }

    public static void Remove()
    {
        _window?.Close();
        _window = null;
    }
}
