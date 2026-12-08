using System.Windows.Threading;
using Jardines.Native;

namespace Jardines.Services;

/// <summary>
/// Runs the garden backdrops on their own thread. They are child windows of Explorer's desktop,
/// which ties Explorer's input to the thread that owns them; keeping that thread tiny means a
/// busy Jardines UI can never make the desktop unresponsive.
/// </summary>
public sealed class BackdropHost : IDisposable
{
    private readonly Dispatcher _dispatcher;

    public BackdropHost()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.UnhandledException += (_, e) =>
            {
                Log.Error("Backdrop thread error", e.Exception);
                e.Handled = true;
            };
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Jardines backdrops",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        _dispatcher = dispatcher!;
    }

    public Backdrop Create() => new(_dispatcher);

    /// <summary>No garden uses a blurred background any more: let the wallpaper copies go.</summary>
    public void ReleaseWallpaper() => _dispatcher.InvokeAsync(BackdropWindow.ReleaseWallpaper);

    /// <summary>No garden shows a picture any more: let the loaded pictures go (they're per thread).</summary>
    public void ReleasePictures() => _dispatcher.InvokeAsync(GardenPictures.Release);

    public void Dispose() => _dispatcher.InvokeShutdown();
}

/// <summary>UI-thread handle to one backdrop. Updates are coalesced so dragging stays smooth.</summary>
public sealed class Backdrop
{
    private readonly Dispatcher _dispatcher;
    private readonly object _lock = new();
    private BackdropState _pending;
    private bool _scheduled;
    private bool _destroyed;
    private BackdropWindow? _window;

    internal Backdrop(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public void Update(BackdropState state)
    {
        lock (_lock)
        {
            _pending = state;
            if (_scheduled) return;
            _scheduled = true;
        }
        _dispatcher.InvokeAsync(Apply, DispatcherPriority.Render);
    }

    public void Destroy() => _dispatcher.InvokeAsync(() =>
    {
        _destroyed = true;
        _window?.Destroy();
        _window = null;
    });

    private void Apply()
    {
        BackdropState state;
        lock (_lock)
        {
            state = _pending;
            _scheduled = false;
        }
        if (_destroyed) return;

        if (_window is null || !_window.IsAlive)
        {
            _window?.Destroy();
            _window = state.Visible ? BackdropWindow.Create() : null; // re-attaches after an Explorer restart
        }
        _window?.Update(state);
    }
}
