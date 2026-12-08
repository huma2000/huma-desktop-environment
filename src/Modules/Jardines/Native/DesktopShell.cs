using static Huma.Core.Native.NativeMethods;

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

    /// <summary>
    /// Where a window must live to be drawn above the wallpaper but *behind* the desktop icons:
    /// the parent to attach to and the sibling to insert after. (Zero parent if not found.)
    /// </summary>
    public static (IntPtr Parent, IntPtr InsertAfter) FindBackdropLayer()
    {
        var progman = Progman;
        if (progman == IntPtr.Zero) return (IntPtr.Zero, IntPtr.Zero);

        // Ask Explorer to create the wallpaper WorkerW (the same message wallpaper apps use).
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), SMTO_NORMAL, 1000, out _);

        // Windows 11 24H2+: icons (SHELLDLL_DefView) and wallpaper (WorkerW) are both children of
        // Progman. A sibling inserted right after the DefView sits between the two.
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero) return (progman, defView);

        // Older Windows: the icons live in one top-level WorkerW and the wallpaper in the next one.
        var wallpaper = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
            wallpaper = FindWindowEx(IntPtr.Zero, h, "WorkerW", null);
            return false;
        }, IntPtr.Zero);
        return wallpaper != IntPtr.Zero ? (wallpaper, HWND_TOP) : (IntPtr.Zero, IntPtr.Zero);
    }
}
