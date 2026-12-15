using System.Windows.Threading;
using Gestures.Models;
using Gestures.Views;
using static Huma.Core.Native.NativeMethods;

namespace Gestures.Services;

/// <summary>
/// Runs the module: reads the touchpad while its gestures are wanted, hooks the mouse while mouse
/// gestures are on, and runs what each gesture is set to do. Only what's turned on is started.
/// </summary>
internal sealed class GestureController : MouseGestureHook.IListener, IDisposable
{
    private readonly GestureStore _store;
    private readonly Dispatcher _ui;
    private TouchpadReader? _touchpad;
    private MouseGestureHook? _mouse;
    private GestureTrail? _trail;
    private ScreenSpots? _spots;

    public GestureController(GestureStore store, Dispatcher ui)
    {
        _store = store;
        _ui = ui;
        Settings = store.Load();
    }

    public GestureSettings Settings { get; }

    /// <summary>The touchpad is being read (false: off, or Windows refused).</summary>
    public bool TouchpadWorking => _touchpad?.Working == true;

    /// <summary>The mouse gestures' hooks are in (false: off, or Windows refused).</summary>
    public bool MouseWorking => _mouse?.Working == true;

    /// <summary>Starts or stops each part as the settings say, and saves them.</summary>
    public void Apply(bool save = true)
    {
        if (save) _store.Save(Settings);
        // As the shell only: beside Explorer the touchpad isn't even read (HDE as the shell is decided when it starts).
        var touchpad = Settings.Touchpad == TouchpadUse.Always || (Settings.Touchpad == TouchpadUse.AsShell && TrayService.ExplorerTray() == IntPtr.Zero);
        if (!touchpad)
        {
            _touchpad?.Dispose();
            _touchpad = null;
        }
        else _touchpad ??= new TouchpadReader(OnTouchpad);

        // Corners and edges: watched only while one of them does something.
        if (Settings.Spots.Any(b => b.Action is not null)) _spots ??= new ScreenSpots(() => Settings, Run);
        else
        {
            _spots?.Dispose();
            _spots = null;
        }

        var mouseOn = Settings.MouseOn && Settings.MouseGestures.Count > 0;
        if (mouseOn && _mouse is null)
        {
            _mouse = new MouseGestureHook(_ui, this);
            _mouse.Install();
        }
        _mouse?.Configure(mouseOn, Settings.MouseTrigger, Settings.MouseKeys, Scale());
        if (!mouseOn)
        {
            _mouse?.Dispose();
            _mouse = null;
            CloseTrail();
        }
    }

    private static double Scale()
    {
        try { return GetDpiForSystem() / 96.0; }
        catch (EntryPointNotFoundException) { return 1; }
    }

    // ------------------------------------------------------------ the touchpad

    /// <summary>What the touchpad gesture does now: nothing when off, or (as the shell only) while Explorer is there to do it.</summary>
    internal HumaAction? ActionFor(int fingers, TouchMotion motion, bool explorerThere)
    {
        if (Settings.Touchpad == TouchpadUse.Off || (Settings.Touchpad == TouchpadUse.AsShell && explorerThere)) return null;
        return Settings.TouchpadGestures.Find(b => b.Fingers == fingers && b.Motion == motion)?.Action;
    }

    private void OnTouchpad(int fingers, TouchMotion motion)
    {
        if (ActionFor(fingers, motion, TrayService.ExplorerTray() != IntPtr.Zero) is { } action) Run(action);
    }

    // ------------------------------------------------------------ the mouse

    internal HumaAction? ActionFor(string? strokes) =>
        string.IsNullOrEmpty(strokes) ? null : Settings.MouseGestures.Find(b => b.Strokes == strokes)?.Action;

    public void Began(POINT start)
    {
        if (!Settings.ShowTrail) return;
        _trail ??= new GestureTrail();
        _trail.Begin(start);
    }

    public void Moved(POINT pt, string? strokes)
    {
        if (_trail is not { IsVisible: true } trail) return;
        var what = ActionFor(strokes) is { } action ? HumaActions.Describe(action) : null;
        trail.Move(pt, what is null ? null : $"{StrokeRecognizer.Arrows(strokes!)}  {what}");
    }

    public void Ended(string? strokes)
    {
        _trail?.End();
        if (ActionFor(strokes) is { } action) Run(action);
    }

    public void Cancelled() => _trail?.End();

    private void CloseTrail()
    {
        _trail?.Close();
        _trail = null;
    }

    /// <summary>Runs it, unless it's a command whose module is off now (no error for that: it just does nothing).</summary>
    private static void Run(HumaAction action)
    {
        if (action.Kind == HumaActionKind.Command && !HumaActions.Offers(action.Target)) return;
        HumaActions.Run(action);
    }

    public void Dispose()
    {
        _spots?.Dispose();
        _spots = null;
        _touchpad?.Dispose();
        _touchpad = null;
        _mouse?.Dispose();
        _mouse = null;
        CloseTrail();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForSystem();
}
