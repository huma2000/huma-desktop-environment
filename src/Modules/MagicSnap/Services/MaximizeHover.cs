using System.Runtime.InteropServices;
using System.Windows.Threading;
using MagicSnap.Views;

namespace MagicSnap.Services;

/// <summary>
/// Resting the pointer on a window's maximize button opens the layouts under it (Windows 11's snap
/// layouts, which are Explorer's). The pointer is looked at a few times a second; only when it's in
/// a window's title bar near its right end is the window asked what's there (WM_NCHITTEST, with a
/// short time limit, so a hung program never holds HDE up). Moving away closes the layouts.
/// </summary>
internal sealed class MaximizeHover : IDisposable
{
    private const int HTMAXBUTTON = 9, WM_NCHITTEST = 0x0084;
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(450), Away = TimeSpan.FromMilliseconds(450);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly Func<bool> _wanted;
    private IntPtr _over;
    private DateTime _since, _awaySince;
    private LayoutPicker? _picker;
    private IntPtr _pickerFor;

    /// <param name="wanted">Whether it's wanted now (asked every few seconds: Windows' own may be there).</param>
    public MaximizeHover(Func<bool> wanted)
    {
        _wanted = wanted;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private DateTime _askedWanted;
    private bool _isWanted;

    private void Tick()
    {
        try
        {
            if (DateTime.UtcNow - _askedWanted > TimeSpan.FromSeconds(5))
            {
                _askedWanted = DateTime.UtcNow;
                _isWanted = _wanted();
            }
            if (!_isWanted || !GetCursorPos(out var pt)) return;
            var button = OnMaximize(pt);
            if (_picker is { } picker)
            {
                var b = picker.Bounds;
                var inside = pt.X >= b.Left && pt.X < b.Right && pt.Y >= b.Top && pt.Y < b.Bottom;
                if (inside || button == _pickerFor) _awaySince = default;
                else if (_awaySince == default) _awaySince = DateTime.UtcNow;
                else if (DateTime.UtcNow - _awaySince > Away) Close();
                return;
            }
            if (button == IntPtr.Zero || (GetAsyncKeyState(0x01) & 0x8000) != 0)
            {
                _over = IntPtr.Zero;
                return;
            }
            if (button != _over)
            {
                _over = button;
                _since = DateTime.UtcNow;
                return;
            }
            if (DateTime.UtcNow - _since < Rest) return;
            _over = IntPtr.Zero;
            Open(button, pt.X, pt.Y + 12);
        }
        catch (Exception ex)
        {
            Log.Error("Watching for the maximize button failed", ex);
        }
    }

    /// <summary>The window whose maximize button is under the pointer, if any.</summary>
    private static IntPtr OnMaximize(POINT pt)
    {
        var hwnd = GetAncestor(WindowFromPoint(pt), 2 /* GA_ROOT */);
        if (!WindowPlacer.Placeable(hwnd) || !GetWindowRect(hwnd, out var r)) return IntPtr.Zero;
        // Only the title bar's right end is worth asking about.
        var scale = Screens.Scale(hwnd);
        if (pt.Y > r.Top + 64 * scale || pt.X < r.Right - 200 * scale) return IntPtr.Zero;
        var lParam = (IntPtr)((pt.Y << 16) | (pt.X & 0xFFFF));
        if (SendMessageTimeout(hwnd, WM_NCHITTEST, IntPtr.Zero, lParam, 0x0002 /* SMTO_ABORTIFHUNG */, 60, out var hit) == IntPtr.Zero) return IntPtr.Zero;
        return hit.ToInt64() == HTMAXBUTTON ? hwnd : IntPtr.Zero;
    }

    private void Open(IntPtr target, int x, int y)
    {
        Close();
        _picker = new LayoutPicker(target, keyboard: false);
        _pickerFor = target;
        _awaySince = default;
        _picker.Closed += (_, _) =>
        {
            _picker = null;
            _pickerFor = IntPtr.Zero;
        };
        _picker.ShowAt(x, y);
    }

    private void Close() => _picker?.Close();

    public void Dispose()
    {
        _timer.Stop();
        Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Huma.Core.Native.WindowFrames.RECT r);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
}
