using static Jardines.Native.NativeMethods;

namespace Jardines.Native;

/// <summary>Helpers for talking to Explorer's desktop window (Progman / WorkerW / SHELLDLL_DefView).</summary>
internal static class DesktopShell
{
    private const int CmdToggleDesktopIcons = 0x7402;

    public static IntPtr Progman => FindWindow("Progman", null);

    public static IntPtr FindDefView()
    {
        var defView = FindWindowEx(Progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero) return defView;

        // Older layouts / after a wallpaper change, the DefView can live under a WorkerW.
        EnumWindows((h, _) =>
        {
            if (ClassOf(h) != "WorkerW") return true;
            var d = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (d == IntPtr.Zero) return true;
            defView = d;
            return false;
        }, IntPtr.Zero);
        return defView;
    }

    public static IntPtr FindListView()
    {
        var d = FindDefView();
        return d == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(d, IntPtr.Zero, "SysListView32", null);
    }

    public static bool AreIconsVisible()
    {
        var lv = FindListView();
        return lv != IntPtr.Zero && IsWindowVisible(lv);
    }

    /// <summary>Same as Desktop right-click → View → Show desktop icons.</summary>
    public static void SetIconsVisible(bool visible)
    {
        var d = FindDefView();
        if (d == IntPtr.Zero || AreIconsVisible() == visible) return;
        SendMessage(d, WM_COMMAND, new IntPtr(CmdToggleDesktopIcons), IntPtr.Zero);
    }

    public static bool IsDesktopWindow(IntPtr h)
    {
        var cls = ClassOf(h);
        if (cls == "SysListView32") return ClassOf(GetParent(h)) == "SHELLDLL_DefView";
        return cls is "SHELLDLL_DefView" or "WorkerW" or "Progman";
    }

    public static bool IsDesktopAt(POINT p) => IsDesktopWindow(WindowFromPoint(p));

    public static bool IsDesktopUnderCursor() => GetCursorPos(out var p) && IsDesktopAt(p);
}
