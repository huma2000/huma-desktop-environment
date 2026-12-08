using static Huma.Core.Native.NativeMethods;

namespace Jardines.Services;

/// <summary>
/// What the mouse hook needs to know about the desktop, as an immutable snapshot (screen pixels).
/// The garden manager publishes a new one whenever icons or gardens change; the hook thread only
/// ever reads the latest one, so it never has to wait for the UI thread.
/// </summary>
public sealed class DesktopHitTest
{
    public static readonly DesktopHitTest Empty = new(Array.Empty<RECT>(), Array.Empty<RECT>(), Array.Empty<(Guid, RECT)>(), hidden: false, iconsHidden: false, peeking: false);

    private readonly RECT[] _icons;
    private readonly RECT[] _gardens;
    private readonly (Guid Garden, RECT Body)[] _scrollables;
    private readonly bool _hidden;
    private readonly bool _iconsHidden;

    /// <summary>Gardens are peeking above all windows: a click anywhere else ends it.</summary>
    public bool Peeking { get; }

    /// <param name="icons">Icon cells.</param>
    /// <param name="gardens">Visible garden windows, including their resize frames.</param>
    /// <param name="scrollables">Bodies of gardens that scroll (the mouse wheel over them scrolls).</param>
    /// <param name="hidden">Quick-hide has the gardens hidden.</param>
    /// <param name="iconsHidden">... and the desktop icons too (unless it leaves loose icons visible).</param>
    /// <param name="peeking">Gardens are peeking above all windows.</param>
    public DesktopHitTest(RECT[] icons, RECT[] gardens, (Guid, RECT)[] scrollables, bool hidden, bool iconsHidden, bool peeking)
    {
        _icons = icons;
        _gardens = gardens;
        _scrollables = scrollables;
        _hidden = hidden;
        _iconsHidden = iconsHidden;
        Peeking = peeking;
    }

    public DesktopHitTest WithGardens(RECT[] gardens, (Guid, RECT)[] scrollables, bool hidden, bool iconsHidden) =>
        new(_icons, gardens, scrollables, hidden, iconsHidden, Peeking);

    public DesktopHitTest WithIcons(RECT[] icons) => new(icons, _gardens, _scrollables, _hidden, _iconsHidden, Peeking);

    public DesktopHitTest WithPeeking(bool peeking) => new(_icons, _gardens, _scrollables, _hidden, _iconsHidden, peeking);

    /// <summary>Is this point on a garden (including its resize frame)?</summary>
    public bool IsInGarden(POINT p) => Any(_gardens, p);

    /// <summary>The scrolling garden whose body is under this point, if any.</summary>
    public Guid? ScrollableAt(POINT p)
    {
        if (_hidden) return null;
        foreach (var (id, r) in _scrollables)
            if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return id;
        return null;
    }

    /// <summary>Is there a desktop icon under this point?</summary>
    public bool IsIconAt(POINT p) => !_iconsHidden && Any(_icons, p);

    /// <summary>Can a garden be drawn starting here: empty desktop, outside every garden?</summary>
    public bool CanDrawAt(POINT p) => !_hidden && !Any(_icons, p) && !Any(_gardens, p);

    private static bool Any(RECT[] rects, POINT p)
    {
        foreach (var r in rects)
            if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return true;
        return false;
    }
}
