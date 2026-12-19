using System.Runtime.InteropServices;
using System.Text;
using static Huma.Core.Native.NativeMethods;

namespace MagicDocks.Services;

/// <summary>Which screens a program fills now (a game, a video): each on its own, so a dock only steps back on its own screen.</summary>
internal static class FullScreenPrograms
{
    /// <summary>A program's window, as it counts here.</summary>
    /// <param name="Maximized">Maximized with a title bar: not full screen, even where nothing keeps an edge clear.</param>
    internal readonly record struct Shown(RECT Rect, bool Maximized);

    /// <summary>The device names of the screens filled now. The tests say which themselves.</summary>
    internal static Func<HashSet<string>> Now { get; set; } = () => Filled(Windows(), DisplaySetup.Current().Monitors);

    /// <summary>The screens whose top window (<paramref name="windows"/> goes from top to bottom) covers them whole.</summary>
    internal static HashSet<string> Filled(IReadOnlyList<Shown> windows, IReadOnlyList<MonitorInfo> monitors)
    {
        var filled = new HashSet<string>();
        foreach (var monitor in monitors)
        {
            var b = monitor.Bounds;
            foreach (var w in windows)
            {
                // The window belongs to the screen its middle is on.
                int x = w.Rect.Left + w.Rect.Width / 2, y = w.Rect.Top + w.Rect.Height / 2;
                if (x < b.Left || x >= b.Right || y < b.Top || y >= b.Bottom) continue;
                if (!w.Maximized && w.Rect.Left <= b.Left && w.Rect.Top <= b.Top && w.Rect.Right >= b.Right && w.Rect.Bottom >= b.Bottom) filled.Add(monitor.Device);
                break;
            }
        }
        return filled;
    }

    /// <summary>Programs' windows, top to bottom: not HDE's, the desktop, the taskbar, overlays the mouse goes through or palettes.</summary>
    private static List<Shown> Windows()
    {
        var list = new List<Shown>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            var ex = GetWindowLongPtr(h, -20).ToInt64();
            if ((ex & (0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */)) != 0) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId || !GetWindowRect(h, out var r) || r.Width <= 1 || r.Height <= 1) return true;
            if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out var cloaked, 4) == 0 && cloaked != 0) return true; // on another virtual desktop, say
            var name = new StringBuilder(64);
            _ = GetClassName(h, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            var caption = (GetWindowLongPtr(h, -16).ToInt64() & 0xC00000 /* WS_CAPTION */) == 0xC00000;
            list.Add(new Shown(r, caption && IsZoomed(h)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    [DllImport("user32.dll", EntryPoint = "IsIconic")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "IsZoomed")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
