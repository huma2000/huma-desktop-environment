using System.Runtime.InteropServices;
using System.Windows.Threading;
using MagicSnap.Views;
using static Huma.Core.Native.WindowFrames;

namespace MagicSnap.Services;

/// <summary>
/// Dragging a window by its title bar to a screen's edge snaps it, as Windows does beside Explorer:
/// the top edge maximizes it, the left and right edges give it that half, their ends a quarter. A
/// preview shows where it will go; letting go there puts it. A window HDE placed gets its size back
/// when it's dragged off and dropped elsewhere. Windows tells when a move starts and ends
/// (out-of-context WinEvents, no hook in other programs); in between the pointer is looked at a
/// few dozen times a second, only then.
/// </summary>
internal sealed class DragSnap : IDisposable
{
    private const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B;

    private readonly WinEventProc _proc;
    private readonly IntPtr _hook;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private SnapPreview? _preview;
    private IntPtr _moving;
    private RECT _startFrame;
    private Placement? _zone;
    private RECT _zoneFrame;

    private readonly Func<bool> _wanted;

    /// <param name="wanted">Whether it's wanted now (asked as each move starts: Windows' own may be there).</param>
    public DragSnap(Func<bool> wanted)
    {
        _wanted = wanted;
        _proc = OnEvent;
        _hook = SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, _proc, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);
        if (_hook == IntPtr.Zero) Log.Error("Snapping windows by dragging can't follow moves");
        _timer.Tick += (_, _) => Follow();
    }

    private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero) return;
        try
        {
            if (type == EVENT_SYSTEM_MOVESIZESTART) Started(hwnd);
            else if (type == EVENT_SYSTEM_MOVESIZEEND) Ended(hwnd);
        }
        catch (Exception ex)
        {
            Log.Error("Snapping a dragged window failed", ex);
            Stop();
        }
    }

    private void Started(IntPtr hwnd)
    {
        if (!WindowPlacer.Placeable(hwnd) || !_wanted()) return;
        _moving = hwnd;
        _startFrame = Frame(hwnd);
        _zone = null;
        _timer.Start();
    }

    /// <summary>While moving (not resizing: the window's size stays): the zone under the pointer, previewed.</summary>
    private void Follow()
    {
        if (_moving == IntPtr.Zero) return;
        var now = Frame(_moving);
        var moved = now.Right - now.Left == _startFrame.Right - _startFrame.Left && now.Bottom - now.Top == _startFrame.Bottom - _startFrame.Top;
        if (!moved || !GetCursorPos(out var pt))
        {
            Hide();
            return;
        }
        var screen = Screens.At(pt.X, pt.Y);
        var zone = Placements.DragZone(pt.X, pt.Y, screen.Bounds, Screens.OpenEdges(screen.Bounds, pt.X, pt.Y), Screens.Scale(_moving));
        if (zone is not { } z)
        {
            Hide();
            return;
        }
        _zone = z;
        _zoneFrame = z == Placement.Maximize ? screen.Work : Placements.Frame(z, screen.Work) ?? screen.Work;
        _preview ??= new SnapPreview();
        _preview.ShowAt(_zoneFrame);
    }

    private void Hide()
    {
        _zone = null;
        _preview?.HideNow();
    }

    private void Ended(IntPtr hwnd)
    {
        if (hwnd != _moving) return;
        Follow();
        var zone = _zone;
        Stop();
        if (zone is { } z)
        {
            WindowPlacer.Place(hwnd, z);
            return;
        }
        // Dragged off a place HDE put it, and dropped elsewhere: its own size back, where it was dropped.
        if (WindowPlacer.Earlier(hwnd) is { } earlier)
        {
            var frame = Frame(hwnd);
            if (frame.Right - frame.Left != _startFrame.Right - _startFrame.Left || frame.Bottom - frame.Top != _startFrame.Bottom - _startFrame.Top) return; // resized
            if (frame.Left == _startFrame.Left && frame.Top == _startFrame.Top) return; // not moved
            WindowPlacer.Forget(hwnd);
            int width = earlier.Right - earlier.Left, height = earlier.Bottom - earlier.Top;
            // Under the pointer as it was held: the same share of the title bar across.
            var left = frame.Left;
            if (GetCursorPos(out var pt) && frame.Right > frame.Left)
                left = pt.X - (int)((pt.X - frame.Left) * (double)width / (frame.Right - frame.Left));
            WindowFrames.Place(hwnd, new RECT { Left = left, Top = frame.Top, Right = left + width, Bottom = frame.Top + height });
        }
    }

    private void Stop()
    {
        _timer.Stop();
        _moving = IntPtr.Zero;
        Hide();
    }

    public void Dispose()
    {
        Stop();
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _preview?.Close();
        _preview = null;
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
}
