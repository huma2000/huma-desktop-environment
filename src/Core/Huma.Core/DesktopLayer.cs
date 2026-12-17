using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core;

/// <summary>
/// Who goes above whom among HUMA's own windows on the desktop: docks always above gardens (and
/// what comes with them: loose icons, desktop widgets, what dims the screen while peeking), so a
/// garden never covers a dock. Gardens keep to the bottom (or the top, while peeking) and are only
/// listed here; docks listen to <see cref="Changed"/> and go back above them when needed.
/// Everything here runs on the interface's thread.
/// </summary>
public static class DesktopLayer
{
    private const int WM_WINDOWPOSCHANGED = 0x47, WM_NCDESTROY = 0x82, ExStyle = -20;
    private const uint NoZOrder = 0x4, ShowsWindow = 0x40, ForegroundEvent = 3;

    private static readonly HashSet<IntPtr> Low = new(), Docks = new();
    private static readonly WinEventProc OnForeground = (_, _, _, _, _, _, _) => ForegroundChanged();
    private static IntPtr _hook;
    private static bool _pending;
    private static DispatcherTimer? _later;

    /// <summary>The order may have changed: docks check that they are above the gardens.</summary>
    public static event Action? Changed;

    /// <summary>Gardens are above every window now (peeking): docks, even those below windows, go above them.</summary>
    public static bool Raised { get; private set; }

    /// <summary>A WPF window docks go above (a garden). It's forgotten when it closes.</summary>
    public static void Add(IntPtr hwnd)
    {
        if (!Low.Add(hwnd)) return;
        HwndSource.FromHwnd(hwnd)?.AddHook(OnMessage);
        CheckSoon();
    }

    private static IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGED)
        {
            var flags = Marshal.PtrToStructure<WINDOWPOS>(lParam).flags;
            if ((flags & NoZOrder) == 0 || (flags & ShowsWindow) != 0) CheckSoon();
        }
        else if (msg == WM_NCDESTROY) Low.Remove(hwnd);
        return IntPtr.Zero;
    }

    /// <summary>The same for a window that isn't WPF's: whoever made it says when it's gone (<see cref="Remove"/>).</summary>
    public static void AddPlain(IntPtr hwnd)
    {
        Low.Add(hwnd);
        CheckSoon();
    }

    public static void Remove(IntPtr hwnd) => Low.Remove(hwnd);

    public static void AddDock(IntPtr hwnd)
    {
        Docks.Add(hwnd);
        // Explorer moves the desktop's windows (the gardens too) when the desktop is shown or left.
        if (_hook == IntPtr.Zero) _hook = SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero, OnForeground, 0, 0, 0);
    }

    public static void RemoveDock(IntPtr hwnd)
    {
        Docks.Remove(hwnd);
        if (Docks.Count > 0 || _hook == IntPtr.Zero) return;
        UnhookForeground(_hook);
        _hook = IntPtr.Zero;
        _later?.Stop();
    }

    /// <summary>Peeking starts (before the gardens rise) or ends (once they're back down).</summary>
    public static void SetRaised(bool raised)
    {
        if (Raised == raised) return;
        Raised = raised;
        CheckSoon();
    }

    private static void ForegroundChanged()
    {
        CheckSoon();
        // Showing the desktop takes Explorer a moment, and it goes on moving windows meanwhile.
        if (_later is null)
        {
            _later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _later.Tick += (_, _) =>
            {
                _later.Stop();
                CheckSoon();
            };
        }
        _later.Stop();
        _later.Start();
    }

    /// <summary>Docks look at the order once what's going on is done (however many gardens moved).</summary>
    private static void CheckSoon()
    {
        if (_pending || Docks.Count == 0) return;
        _pending = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            _pending = false;
            Changed?.Invoke();
        });
    }

    /// <summary>Whether a garden is above this dock.</summary>
    public static bool IsCovered(IntPtr dock)
    {
        var order = Order();
        var top = order.FindIndex(w => w.Visible && Low.Contains(w.Hwnd));
        return top >= 0 && order.FindIndex(w => w.Hwnd == dock) > top;
    }

    /// <summary>Whether a dock that stays below windows is where it belongs: just above the gardens.</summary>
    public static bool IsInPlace(IntPtr dock) => Place(Order(), dock, Low.Contains, Docks.Contains).InPlace;

    /// <summary>What such a dock goes after (as SetWindowPos takes it).</summary>
    public static IntPtr AboveGardens(IntPtr dock)
    {
        var after = Place(Order(), dock, Low.Contains, Docks.Contains).After;
        // The top of the windows that aren't always on top: said so if this one still is.
        return after == HWND_TOP && IsTopmost(dock) ? new IntPtr(-2) /* HWND_NOTOPMOST */ : after;
    }

    public static bool IsTopmost(IntPtr hwnd) => (GetWindowLongPtr(hwnd, ExStyle).ToInt64() & 0x8 /* WS_EX_TOPMOST */) != 0;

    internal readonly record struct Entry(IntPtr Hwnd, bool Visible, bool Topmost);

    private static List<Entry> Order()
    {
        var order = new List<Entry>();
        EnumWindows((h, _) =>
        {
            order.Add(new Entry(h, IsWindowVisible(h), IsTopmost(h)));
            return true;
        }, IntPtr.Zero);
        return order;
    }

    /// <summary>
    /// Where <paramref name="dock"/> goes in <paramref name="order"/> (top to bottom) to be just
    /// above the highest garden: after the window over it, not counting other docks there. No
    /// garden shown: the bottom.
    /// </summary>
    internal static (IntPtr After, bool InPlace) Place(IReadOnlyList<Entry> order, IntPtr dock, Func<IntPtr, bool> isLow, Func<IntPtr, bool> isDock)
    {
        var top = -1;
        for (var i = 0; i < order.Count && top < 0; i++)
            if (order[i].Visible && isLow(order[i].Hwnd)) top = i;
        if (top < 0) return (HWND_BOTTOM, false);
        var inPlace = false;
        for (var i = top - 1; i >= 0; i--)
        {
            if (order[i].Hwnd == dock) inPlace = true;
            else if (order[i].Visible && (order[i].Topmost || !isDock(order[i].Hwnd)))
                return (order[i].Topmost ? HWND_TOP : order[i].Hwnd, inPlace);
        }
        return (HWND_TOP, inPlace);
    }

    [DllImport("user32.dll", EntryPoint = "UnhookWinEvent")] private static extern bool UnhookForeground(IntPtr hook);
}
