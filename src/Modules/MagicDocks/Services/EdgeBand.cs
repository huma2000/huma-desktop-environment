using System.Windows.Interop;
using MagicDocks.Models;
using static Huma.Core.Native.NativeMethods;

namespace MagicDocks.Services;

/// <summary>
/// The space kept clear along one edge of one screen, shared by every dock there that keeps its edge
/// clear. Windows keeps a band across the whole edge for each app bar and stacks them, so docks side by
/// side along an edge, each with its own app bar, took a band each, one above the other. One app bar
/// per edge instead, as thick as the thickest dock on it; each dock sits at the edge within it.
/// The app bar belongs to a hidden window of its own, so docks come and go without the band
/// being given back and asked for again.
/// </summary>
internal sealed class EdgeBand : IDisposable
{
    private readonly HwndSource _window;
    private readonly AppBar _appBar;
    private readonly DockEdge _edge;
    /// <summary>How thick each dock on the band needs it.</summary>
    private readonly Dictionary<object, int> _docks = new();
    private RECT _bounds;
    private RECT? _given;

    /// <summary>Windows moved the band (the taskbar or another app bar moved, Explorer restarted): the docks on it place themselves again.</summary>
    public event Action? Changed;

    /// <summary>Windows says a program went full screen, or no longer is.</summary>
    public event Action? FullScreen;

    public EdgeBand(DockEdge edge)
    {
        _edge = edge;
        _window = new HwndSource(new HwndSourceParameters("HUMA dock band")
        {
            WindowStyle = unchecked((int)0x80000000), // a popup, never shown
            ExtendedWindowStyle = (int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE),
            Width = 0, Height = 0,
        });
        _window.AddHook(OnMessage);
        _appBar = new AppBar(_window.Handle);
    }

    /// <summary>The docks on the band.</summary>
    public IEnumerable<object> Docks => _docks.Keys;

    public bool IsEmpty => _docks.Count == 0;

    /// <summary>As much as the thickest dock on it needs; 0 if Windows refused.</summary>
    public int Thickness => _given is null || IsEmpty ? 0 : _docks.Values.Max();

    /// <summary>
    /// <paramref name="dock"/> needs <paramref name="thickness"/> pixels along the edge of the screen
    /// (<paramref name="bounds"/>): the band Windows keeps for all the docks on it, or null if it refused.
    /// <paramref name="changed"/>: the band moved or changed size, so the other docks on it place themselves again.
    /// </summary>
    public RECT? Reserve(object dock, RECT bounds, int thickness, out bool changed)
    {
        _docks[dock] = thickness;
        _bounds = bounds;
        return Ask(out changed);
    }

    /// <summary><paramref name="dock"/> left the band (hidden, moved, floating, closed): thinner if it was the thickest.</summary>
    public bool Leave(object dock)
    {
        if (!_docks.Remove(dock)) return false;
        if (_docks.Count == 0)
        {
            _appBar.Release();
            _given = null;
            return false;
        }
        Ask(out var changed);
        return changed;
    }

    /// <summary>Explorer's taskbar when the band was asked for.</summary>
    private IntPtr _explorer;

    private RECT? Ask(out bool changed)
    {
        if (_explorer == IntPtr.Zero) _explorer = Huma.Core.Native.TrayService.ExplorerTray();
        var given = _appBar.Reserve(_bounds, _edge, _docks.Values.Max());
        changed = !Equals(given, _given);
        _given = given;
        if (given is { } band && changed)
            SetWindowPos(_window.Handle, IntPtr.Zero, band.Left, band.Top, band.Width, band.Height, SWP_NOZORDER | SWP_NOACTIVATE); // stays hidden: only on the band's screen
        return given;
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == AppBar.TaskbarCreated)
        {
            // A new Explorer: the band is asked for again. HDE's own tray says so too when it starts,
            // with the same Explorer: registering again then, Explorer dropped the band.
            var explorer = Huma.Core.Native.TrayService.ExplorerTray();
            if (explorer != _explorer)
            {
                _explorer = explorer;
                _appBar.Forget();
                Again();
            }
        }
        else if (msg == AppBar.CallbackMessage)
        {
            if ((int)wParam == AppBar.ABN_POSCHANGED)
            {
                _appBar.Invalidate();
                Again();
            }
            else if ((int)wParam == AppBar.ABN_FULLSCREENAPP) _window.Dispatcher.InvokeAsync(() => FullScreen?.Invoke());
        }
        return IntPtr.Zero;
    }

    private void Again() => _window.Dispatcher.InvokeAsync(() =>
    {
        if (_docks.Count == 0) return;
        Ask(out var changed);
        if (changed) Changed?.Invoke();
    });

    public void Dispose()
    {
        _appBar.Dispose();
        _window.Dispose();
    }
}
