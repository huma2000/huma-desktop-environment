using System.Windows.Threading;
using MagicWheel.Models;
using MagicWheel.Views;
using static Huma.Core.Native.NativeMethods;

namespace MagicWheel.Services;

/// <summary>
/// The magic wheel at work: opened by holding a mouse button, a shortcut or a command; which slice
/// is under the pointer, which rings are open, and running what's chosen. Two ways to choose: hold
/// the button, move towards a slice and let go (a quick flick works before the menu has even drawn),
/// or let go in the middle and click. Nothing here takes the focus, so the keys a slice presses go
/// to the window the menu opened over.
/// </summary>
internal sealed class WheelController : WheelMouseHook.IListener, Gamepad.IListener, IDisposable
{
    private enum State { Closed, Pending, Holding, Clicking }

    private readonly WheelStore _store;
    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _hold;
    private WheelMouseHook? _hook;
    private GlobalHotkey? _hotkey;
    private bool _hotkeyPaused;
    private string? _hotkeyText;
    private ClipboardRing? _clipboard;
    private Gamepad? _pad;
    /// <summary>With a game controller: the ring its stick points into (0: the first).</summary>
    private int _padRing;
    private WheelWindow? _window;
    private State _state;
    private POINT _center;
    private double _scale = 1;
    private WheelMenu _menu = new();
    private SliceMaker _maker;

    /// <summary>The first ring's slices, and a submenu's in its place when the rings ran out (the middle goes back).</summary>
    private readonly List<IReadOnlyList<Slice>> _roots = new();

    /// <summary>The rings open now, from the inside: their slices and where they are.</summary>
    internal readonly List<(WheelGeometry.Arc Arc, IReadOnlyList<Slice> Slices)> Rings = new();

    /// <summary>In each ring but the last, the slice whose ring is open outside it.</summary>
    internal readonly List<int> OpenPath = new();

    public WheelController(WheelStore store, Dispatcher ui)
    {
        _store = store;
        _ui = ui;
        Settings = store.Load();
        _maker = new SliceMaker(Settings, () => _clipboard);
        _hold = new DispatcherTimer(DispatcherPriority.Input, ui);
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            if (_state == State.Pending) Show(State.Holding);
        };
    }

    public WheelSettings Settings { get; private set; }

    /// <summary>The slice under the pointer: (ring, index); ring -1 the middle; null nothing.</summary>
    internal (int Ring, int Index)? Hot { get; private set; }

    internal double CenterRadius => Settings.Size * 0.16;
    internal double RingWidth => Settings.Size / 2.0 - CenterRadius;
    internal double OuterRadius => CenterRadius + RingWidth * Settings.Rings;

    /// <summary>The middle goes back to the ring before (a submenu shown in the first ring's place).</summary>
    internal bool CenterGoesBack => _roots.Count > 1;

    internal HumaAction? CenterAction => _menu.Center;

    public bool IsOpen => _state is State.Holding or State.Clicking;

    public bool HotkeyWorks => _hotkey?.Working ?? true;

    public void Start()
    {
        WindowActions.Register();
        HumaActions.Register("magicwheel.open", () => Loc.Get("WheelOpenCommand"), OpenAtPointer);
        // The menus made for particular programs, each to open anywhere (the command above opens the
        // one for the program in front).
        HumaSearch.AddSource("magicwheel", () => Settings.Menus.Where(m => m.Programs.Count > 0).Select(m => new HumaFind(
            "magicwheel:" + string.Join("|", m.Programs), Loc.Format("WheelFindMenu", m.Name.Length > 0 ? m.Name : string.Join(", ", m.Programs)),
            string.Join(", ", m.Programs), "", "magicwheel", () => OpenMenu(m))));
        Apply();
    }

    /// <summary>The settings as they are now: the button, the shortcut, the clipboard ring; saved.</summary>
    public void Apply()
    {
        Settings.Normalize();
        _store.Save(Settings);
        if (Settings.NeedsHook)
        {
            if (_hook is null)
            {
                _hook = new WheelMouseHook(_ui, this);
                _hook.Install();
            }
            _hook.Configure(Settings.Button, Settings.HoldMilliseconds, Settings.ClickButton, Settings.ClickKeys, Settings.Gesture, Settings.PenTouch);
        }
        else
        {
            _hook?.Dispose();
            _hook = null;
        }
        // Not taken while a shortcut is being typed in the settings (it would be pressed instead).
        var hotkey = _hotkeyPaused ? null : Settings.Hotkey;
        if (hotkey != _hotkeyText)
        {
            _hotkey?.Dispose();
            _hotkey = null;
            _hotkeyText = hotkey;
            if (GlobalHotkey.Parse(hotkey) is not null)
                _hotkey = new GlobalHotkey(hotkey!, OpenAtPointer, "the magic wheel");
        }
        // Copied text is only followed once the menu can be opened at all.
        if (Settings.Gamepad != WheelPadButton.None) (_pad ??= new Gamepad(_ui, this)).Opener = Settings.Gamepad;
        else
        {
            _pad?.Dispose();
            _pad = null;
        }
        var ring = Settings.ClipboardRing && (Settings.NeedsHook || Settings.Gamepad != WheelPadButton.None || GlobalHotkey.Parse(Settings.Hotkey) is not null);
        if (ring && _clipboard is null) _clipboard = new ClipboardRing();
        else if (!ring && _clipboard is not null)
        {
            _clipboard.Dispose();
            _clipboard = null;
        }
    }

    /// <summary>While the shortcut box in the settings has the focus, the shortcut isn't taken from it.</summary>
    public void PauseHotkey(bool pause)
    {
        _hotkeyPaused = pause;
        if (pause)
        {
            _hotkey?.Dispose();
            _hotkey = null;
            _hotkeyText = null;
        }
        else Apply();
    }

    /// <summary>New settings (imported, or reset): used and saved.</summary>
    public void Replace(WheelSettings settings)
    {
        Close();
        Settings = settings.Normalize();
        _maker = new SliceMaker(Settings, () => _clipboard);
        Apply();
    }

    // ------------------------------------------------------------ opening

    /// <summary>The shortcut or a command: open at the pointer, for clicking (or closed, if it was open).</summary>
    public void OpenAtPointer()
    {
        if (_state != State.Closed)
        {
            Close();
            return;
        }
        GetCursorPos(out var pt);
        Prepare(pt);
        Show(State.Clicking);
    }

    /// <summary>A particular menu (not the one for the program in front) at the pointer, for clicking: from a search.</summary>
    public void OpenMenu(WheelMenu menu)
    {
        if (_state != State.Closed) Close();
        GetCursorPos(out var pt);
        Prepare(pt, menu);
        Show(State.Clicking);
    }

    /// <summary>What the menu holds for the window in front (or <paramref name="chosen"/>), centred at <paramref name="pt"/> (not shown yet).</summary>
    private void Prepare(POINT pt, WheelMenu? chosen = null)
    {
        var target = GetForegroundWindow();
        WindowActions.Target = target;
        _menu = chosen ?? Settings.MenuFor(target == IntPtr.Zero ? null : WindowActions.ProgramOf(target));
        _center = pt;
        _scale = ScaleAt(pt);
        _roots.Clear();
        _roots.Add(_maker.Make(_menu.Items));
        ResetRings();
    }

    private void ResetRings()
    {
        Rings.Clear();
        OpenPath.Clear();
        Hot = null;
        var first = _roots[^1];
        Rings.Add((WheelGeometry.FirstRing(first.Count), first));
    }

    private void Show(State state)
    {
        _state = state;
        _hold.Stop();
        if (state == State.Holding || _window is null || !_window.IsVisible)
        {
            KeepOnScreen();
            _window ??= new WheelWindow(this);
            _window.ShowAt(_center, _scale);
        }
        if (_hook is not null) _hook.Open = true;
        _window.Refresh();
    }

    /// <summary>Near a screen's edge, the menu moves in (and the pointer with it) so its first ring can be reached all round.</summary>
    private void KeepOnScreen()
    {
        var monitor = MonitorFromPoint(_center, 2);
        var info = new ScreenInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<ScreenInfo>() };
        if (!GetScreenInfo(monitor, ref info)) return;
        var reach = (int)Math.Ceiling((CenterRadius + RingWidth) * _scale);
        var screen = info.Monitor;
        var x = Math.Clamp(_center.X, screen.Left + reach, Math.Max(screen.Left + reach, screen.Right - reach));
        var y = Math.Clamp(_center.Y, screen.Top + reach, Math.Max(screen.Top + reach, screen.Bottom - reach));
        if (x == _center.X && y == _center.Y) return;
        _center = new POINT { X = x, Y = y };
        PutCursor(x, y);
    }

    public void Close()
    {
        WindowActions.Target = IntPtr.Zero; // a command run from elsewhere later acts on the window in front
        _hold.Stop();
        _state = State.Closed;
        if (_hook is not null) _hook.Open = false;
        _window?.Close();
        _window = null; // made again when next opened: nothing kept while closed
        _roots.Clear();
        Rings.Clear();
        OpenPath.Clear();
        Hot = null;
    }

    // ------------------------------------------------------------ the mouse

    public void Pressed(POINT pt)
    {
        if (_state != State.Closed) return;
        Prepare(pt);
        _state = State.Pending;
        _hold.Interval = TimeSpan.FromMilliseconds(Settings.HoldMilliseconds);
        _hold.Start();
    }

    public void Moved(POINT pt)
    {
        if (_state == State.Pending)
        {
            if (Math.Abs(pt.X - _center.X) <= 2 * GetSystemMetrics(SM_CXDRAG) && Math.Abs(pt.Y - _center.Y) <= 2 * GetSystemMetrics(SM_CYDRAG)) return;
            Show(State.Holding);
        }
        if (_state is State.Holding or State.Clicking) Hover(pt);
    }

    public void Released(POINT pt)
    {
        switch (_state)
        {
            case State.Pending:
                // A flick: chosen by its direction, before the menu has drawn.
                Hover(pt);
                if (Hot is { Ring: >= 0 } flicked) Choose(flicked.Ring, flicked.Index);
                else Show(State.Clicking);
                break;
            case State.Holding:
                Hover(pt);
                if (Hot is { Ring: >= 0 } hot) Choose(hot.Ring, hot.Index);
                else
                {
                    _state = State.Clicking; // let go in the middle: it stays open for clicking
                    _window?.Refresh();
                }
                break;
        }
    }

    public void ClickOpened(POINT pt)
    {
        if (_state != State.Closed) return;
        Prepare(pt);
        Show(State.Clicking);
    }

    public void Cancelled()
    {
        if (_state != State.Pending) return;
        WindowActions.Target = IntPtr.Zero;
        _hold.Stop();
        _state = State.Closed;
        _roots.Clear();
        Rings.Clear();
    }

    public void Clicked(POINT pt, bool left)
    {
        if (!IsOpen) return;
        if (!left)
        {
            Close();
            return;
        }
        Hover(pt);
        switch (Hot)
        {
            case { Ring: -1 }:
                Center();
                break;
            case { } hot:
                Choose(hot.Ring, hot.Index);
                break;
            default:
                if (Distance(pt) > OuterRadius) Close(); // a click away from the menu
                break;
        }
    }

    /// <summary>Esc: back out of a submenu, or close.</summary>
    public void Escape()
    {
        if (CenterGoesBack) Back();
        else Close();
    }

    private double Distance(POINT pt)
    {
        var dx = (pt.X - _center.X) / _scale;
        var dy = (pt.Y - _center.Y) / _scale;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Which slice is under <paramref name="pt"/>; a submenu's ring opens as its slice is reached.</summary>
    private void Hover(POINT pt)
    {
        var dx = (pt.X - _center.X) / _scale;
        var dy = (pt.Y - _center.Y) / _scale;
        var ring = WheelGeometry.RingAt(Math.Sqrt(dx * dx + dy * dy), CenterRadius, RingWidth, Rings.Count);
        var before = Hot;
        if (ring < 0) Hot = (-1, 0);
        else if (Rings[ring].Arc.IndexAt(WheelGeometry.Angle(dx, dy)) is { } index)
        {
            Hot = (ring, index);
            OpenRing(ring, index);
        }
        else Hot = null; // where a submenu's ring has no slice: what's open stays open
        if (before != Hot) _window?.Refresh();
    }

    /// <summary>The rings outside <paramref name="ring"/> closed, and the slice's own opened if it has one (and there's room).</summary>
    private void OpenRing(int ring, int index)
    {
        if (OpenPath.Count > ring && OpenPath[ring] == index) return;
        while (Rings.Count > ring + 1) Rings.RemoveAt(Rings.Count - 1);
        while (OpenPath.Count > ring) OpenPath.RemoveAt(OpenPath.Count - 1);
        var slice = Rings[ring].Slices[index];
        if (slice.Children is not { } children || ring + 1 >= Settings.Rings) return;
        var slices = children();
        OpenPath.Add(index);
        Rings.Add((WheelGeometry.ChildRing(Rings[ring].Arc, index, slices.Count), slices));
    }

    private void Choose(int ring, int index)
    {
        var slice = Rings[ring].Slices[index];
        if (slice.Children is { } children)
        {
            if (ring + 1 >= Settings.Rings)
            {
                // No more rings: the submenu takes the first ring's place, the middle goes back.
                _roots.Add(children());
                ResetRings();
            }
            Show(State.Clicking);
            return;
        }
        var target = WindowActions.Target;
        Close();
        if (slice.Run is not { } run) return;
        // Once the menu is gone, and the window it opened over still in front.
        _ui.InvokeAsync(() =>
        {
            if (slice.Used is { } used)
            {
                Settings.Used(used, DateTime.Now);
                _store.Save(Settings);
            }
            RunOn(target, run);
        }, DispatcherPriority.Background);
    }

    private void Center()
    {
        if (CenterGoesBack)
        {
            Back();
            return;
        }
        var action = _menu.Center;
        var target = WindowActions.Target;
        Close();
        if (action is not null) _ui.InvokeAsync(() => RunOn(target, () => HumaActions.Run(action)), DispatcherPriority.Background);
    }

    /// <summary>A chosen command, acting on the window the wheel was opened over: only while it runs.</summary>
    private static void RunOn(IntPtr target, Action run)
    {
        WindowActions.Target = target;
        try { run(); }
        finally { WindowActions.Target = IntPtr.Zero; }
    }

    private void Back()
    {
        _roots.RemoveAt(_roots.Count - 1);
        ResetRings();
        _window?.Refresh();
    }

    // ------------------------------------------------------------ a game controller

    /// <summary>The controller's button: open over the middle of the window in front (a game's, say), or close.</summary>
    public void PadToggle()
    {
        if (_state != State.Closed)
        {
            Close();
            return;
        }
        var front = GetForegroundWindow();
        POINT pt;
        if (front != IntPtr.Zero && GetWindowRect(front, out var r) && r.Right > r.Left && r.Bottom > r.Top)
            pt = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        else GetCursorPos(out pt);
        Prepare(pt);
        _padRing = 0;
        Show(State.Clicking);
    }

    /// <summary>A stick points: the slice that way in the ring it's in; let go, the middle.</summary>
    public void PadAim((double X, double Y)? direction)
    {
        if (!IsOpen) return;
        _padRing = Math.Min(_padRing, Rings.Count - 1);
        if (direction is not { } d)
        {
            if (Hot != (-1, 0) && _padRing == 0)
            {
                Hot = (-1, 0);
                _window?.Refresh();
            }
            return;
        }
        var radius = CenterRadius + RingWidth * (_padRing + 0.5);
        Hover(new POINT { X = _center.X + (int)Math.Round(d.X * radius * _scale), Y = _center.Y + (int)Math.Round(d.Y * radius * _scale) });
    }

    /// <summary>A: a submenu's ring is entered (its slices pointed at next); anything else runs; the middle as a click on it.</summary>
    public void PadSelect()
    {
        if (!IsOpen) return;
        switch (Hot)
        {
            case { Ring: -1 }:
                Center();
                _padRing = 0;
                break;
            case { } hot when Rings[hot.Ring].Slices[hot.Index].Children is not null && hot.Ring + 1 < Settings.Rings:
                OpenRing(hot.Ring, hot.Index);
                _padRing = hot.Ring + 1;
                Hot = null;
                _window?.Refresh();
                break;
            case { } hot:
                var roots = _roots.Count;
                Choose(hot.Ring, hot.Index);
                if (_roots.Count != roots) _padRing = 0; // a submenu in the first ring's place
                break;
        }
    }

    /// <summary>B: out of the ring entered last, out of a submenu, or closed.</summary>
    public void PadBack()
    {
        if (!IsOpen) return;
        if (_padRing > 0)
        {
            _padRing--;
            while (Rings.Count > _padRing + 1) Rings.RemoveAt(Rings.Count - 1);
            while (OpenPath.Count > _padRing) OpenPath.RemoveAt(OpenPath.Count - 1);
            Hot = null;
            _window?.Refresh();
            return;
        }
        Escape();
    }

    private static double ScaleAt(POINT pt)
    {
        var monitor = MonitorFromPoint(pt, 2);
        return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
    }

    public void Dispose()
    {
        Close();
        _hook?.Dispose();
        _hook = null;
        _hotkey?.Dispose();
        _hotkey = null;
        _pad?.Dispose();
        _pad = null;
        _clipboard?.Dispose();
        _clipboard = null;
        HumaActions.Unregister("magicwheel.");
        HumaSearch.RemoveSource("magicwheel");
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ScreenRect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ScreenInfo
    {
        public int Size;
        public ScreenRect Monitor, Work;
        public uint Flags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetScreenInfo(IntPtr monitor, ref ScreenInfo info);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetCursorPos")] private static extern bool PutCursor(int x, int y);
}
