using static Jardines.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// What the mouse hook needs to know about the desktop, as an immutable snapshot (screen pixels).
/// The garden manager publishes a new one whenever icons or gardens change; the hook thread only
/// ever reads the latest one, so it never has to wait for the UI thread.
/// </summary>
public sealed class DesktopHitTest
{
    public static readonly DesktopHitTest Empty = new(Array.Empty<RECT>(), Array.Empty<RECT>(), hidden: false);

    private readonly RECT[] _icons;
    private readonly RECT[] _gardens;
    private readonly bool _hidden;

    /// <param name="icons">Icon cells.</param>
    /// <param name="gardens">Visible garden windows, including their resize frames.</param>
    /// <param name="hidden">Quick-hide has the gardens and icons hidden.</param>
    public DesktopHitTest(RECT[] icons, RECT[] gardens, bool hidden)
    {
        _icons = icons;
        _gardens = gardens;
        _hidden = hidden;
    }

    public DesktopHitTest WithGardens(RECT[] gardens, bool hidden) => new(_icons, gardens, hidden);

    public DesktopHitTest WithIcons(RECT[] icons) => new(icons, _gardens, _hidden);

    /// <summary>Is there a desktop icon under this point?</summary>
    public bool IsIconAt(POINT p) => !_hidden && Any(_icons, p);

    /// <summary>Can a garden be drawn starting here: empty desktop, outside every garden?</summary>
    public bool CanDrawAt(POINT p) => !_hidden && !Any(_icons, p) && !Any(_gardens, p);

    private static bool Any(RECT[] rects, POINT p)
    {
        foreach (var r in rects)
            if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return true;
        return false;
    }
}
