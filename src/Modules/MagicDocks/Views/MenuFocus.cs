using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MagicDocks.Views;

/// <summary>
/// Menus of windows that never take the focus (docks, previews). Such a window's menu gets no
/// keys: Esc and the arrows would go to the window the user works in. So while the menu is open
/// its window takes the focus, and gives it back when the menu closes, unless something chosen in
/// it brought another window forward (a window of the app, HUMA's settings…).
/// </summary>
internal static class MenuFocus
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    /// <summary>A menu asked for and not open yet: the click that asked is still being handled.</summary>
    private static bool _pending;

    /// <summary>The window the user was in when the last menu opened (dialogs from the menu go back to it).</summary>
    public static IntPtr UserWindow { get; private set; }

    /// <summary>Opens the menu; false if one is already on its way (the same click asked twice).</summary>
    public static bool Open(ContextMenu menu, IntPtr owner, Action? closed = null)
    {
        // After the click is handled: activating the window while WPF handles it makes WPF deliver the click again.
        if (_pending) return false;
        _pending = true;
        menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            _pending = false;
            var before = NativeMethods.GetForegroundWindow();
            UserWindow = before;
            // Windows won't bring a window that never activates to the front: it may, while the menu is open.
            var style = owner != IntPtr.Zero ? (long)NativeMethods.GetWindowLongPtr(owner, GWL_EXSTYLE) : 0;
            if ((style & WS_EX_NOACTIVATE) != 0) NativeMethods.SetWindowLongPtr(owner, GWL_EXSTYLE, (IntPtr)(style & ~WS_EX_NOACTIVATE));
            var popup = IntPtr.Zero;
            menu.Opened += (_, _) =>
            {
                if (System.Windows.PresentationSource.FromVisual(menu) is HwndSource source) popup = source.Handle;
            };
            menu.Closed += (_, _) =>
            {
                if ((style & WS_EX_NOACTIVATE) != 0) NativeMethods.SetWindowLongPtr(owner, GWL_EXSTYLE, (IntPtr)style);
                var now = NativeMethods.GetForegroundWindow();
                if (before != IntPtr.Zero && before != owner && (now == owner || now == popup || now == IntPtr.Zero))
                    NativeMethods.SetForegroundWindow(before);
                closed?.Invoke();
            };
            if (owner != IntPtr.Zero) NativeMethods.SetForegroundWindow(owner);
            menu.IsOpen = true;
        });
        return true;
    }

    /// <summary>The window to give the focus back to after a dialog: the one in front, or if that's HUMA's own (a menu), the user's.</summary>
    public static IntPtr Restorable(IntPtr foreground)
    {
        NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        return pid == Environment.ProcessId && UserWindow != IntPtr.Zero ? UserWindow : foreground;
    }
}
