using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using MagicStart.Services;

namespace MagicStart.Views;

/// <summary>
/// Opens a menu that belongs to no window (Win+X's, the cascading Start), with the keyboard. A window
/// of ours, never seen, comes to the front first, and the menu opens once that's done and stays as it
/// opened: its own window coming to the front would take the mouse from it, and it closed at once. That
/// happened when the desktop was in front, as on a virtual desktop without windows: gardens belong to the
/// desktop's window, so HDE and Explorer share their input.
/// </summary>
internal static class MenuFront
{
    private static HwndSource? _host;

    public static void Open(ContextMenu menu)
    {
        _host ??= new HwndSource(new HwndSourceParameters("HDE menus", 0, 0)
        {
            WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */,
        });
        var host = _host.Handle;
        var before = NativeMethods.GetForegroundWindow();
        var popup = IntPtr.Zero;
        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(menu) is HwndSource source) popup = source.Handle;
        };
        menu.Closed += (_, _) =>
        {
            // Back to where the user was, unless what they chose brought something else forward.
            var now = NativeMethods.GetForegroundWindow();
            if (before != IntPtr.Zero && before != host && (now == host || now == popup || now == IntPtr.Zero)) NativeMethods.SetForegroundWindow(before);
        };
        LoneWinKey.AllowForeground();
        NativeMethods.SetForegroundWindow(host);
        // After the messages of coming to the front (and the click that asked for the menu) are handled.
        menu.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => menu.IsOpen = true);
    }
}
