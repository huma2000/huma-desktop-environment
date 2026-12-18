using System.Runtime.InteropServices;
using System.Windows.Threading;
using MagicWheel.Models;

namespace MagicWheel.Services;

/// <summary>
/// Xbox-style game controllers (XInput) for the magic wheel, as Kando has them: the chosen button
/// opens it (or closes it), either stick points at a slice, A chooses (a submenu's ring is entered),
/// B goes back out (or closes). Read by polling, as XInput has no events: every 50 ms while the menu
/// is closed, every 16 ms while it's open; controllers not plugged in are looked for every 2 s only,
/// as asking an empty slot is slow.
/// </summary>
internal sealed class Gamepad : IDisposable
{
    /// <summary>What the controller tells the menu (on the UI thread).</summary>
    public interface IListener
    {
        bool IsOpen { get; }

        /// <summary>The opening button: open the menu, or close it if it's open.</summary>
        void PadToggle();

        /// <summary>Where a stick points (screen directions, length up to 1); null when both are let go.</summary>
        void PadAim((double X, double Y)? direction);

        /// <summary>A: choose the slice pointed at (or the middle).</summary>
        void PadSelect();

        /// <summary>B: back out of a ring, or close.</summary>
        void PadBack();
    }

    public const ushort ButtonView = 0x0020, ButtonLeftStick = 0x0040, ButtonRightStick = 0x0080, ButtonA = 0x1000, ButtonB = 0x2000, ButtonY = 0x8000;

    /// <summary>How far a stick goes before it points (a resting stick never quite centres).</summary>
    public const double DeadZone = 0.4;

    private readonly IListener _listener;
    private readonly DispatcherTimer _timer;
    private readonly ushort[] _before = new ushort[4];
    private readonly bool[] _connected = new bool[4];
    private DateTime _nextProbe;
    private bool _aimed;

    public Gamepad(Dispatcher ui, IListener listener)
    {
        _listener = listener;
        _timer = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    /// <summary>The button that opens the menu.</summary>
    public WheelPadButton Opener { get; set; }

    public static ushort MaskOf(WheelPadButton button) => button switch
    {
        WheelPadButton.View => ButtonView,
        WheelPadButton.LeftStick => ButtonLeftStick,
        WheelPadButton.RightStick => ButtonRightStick,
        WheelPadButton.Y => ButtonY,
        _ => 0,
    };

    /// <summary>Whether <paramref name="mask"/> went down between two readings.</summary>
    public static bool Pressed(ushort before, ushort now, ushort mask) => mask != 0 && (now & mask) == mask && (before & mask) != mask;

    /// <summary>
    /// The direction the stick pushed furthest points (screen directions: y grows downwards), or
    /// null if neither is past the dead zone.
    /// </summary>
    public static (double X, double Y)? Aim(short lx, short ly, short rx, short ry)
    {
        static (double X, double Y, double Length) Of(short x, short y)
        {
            var dx = Math.Max(-1, x / 32767.0);
            var dy = -Math.Max(-1, y / 32767.0); // up on the stick is up on the screen
            return (dx, dy, Math.Sqrt(dx * dx + dy * dy));
        }
        var left = Of(lx, ly);
        var right = Of(rx, ry);
        var best = left.Length >= right.Length ? left : right;
        return best.Length < DeadZone ? null : (best.X / best.Length, best.Y / best.Length);
    }

    private void Poll()
    {
        var now = DateTime.UtcNow;
        var probe = now >= _nextProbe || !Array.Exists(_connected, c => c);
        if (probe) _nextProbe = now.AddSeconds(2);
        var opener = MaskOf(Opener);
        (double X, double Y)? aim = null;
        var anyConnected = false;
        for (uint i = 0; i < 4; i++)
        {
            if (!_connected[i] && !probe) continue;
            if (XInputGetState(i, out var state) != 0)
            {
                _connected[i] = false;
                continue;
            }
            anyConnected = true;
            var first = !_connected[i];
            _connected[i] = true;
            var buttons = state.Gamepad.Buttons;
            var before = first ? buttons : _before[i]; // a button already down when it's plugged in isn't a press
            _before[i] = buttons;
            if (Pressed(before, buttons, opener))
            {
                _listener.PadToggle();
                continue;
            }
            if (!_listener.IsOpen) continue;
            aim ??= Aim(state.Gamepad.ThumbLX, state.Gamepad.ThumbLY, state.Gamepad.ThumbRX, state.Gamepad.ThumbRY);
            if (Pressed(before, buttons, ButtonA)) _listener.PadSelect();
            else if (Pressed(before, buttons, ButtonB)) _listener.PadBack();
        }
        if (_listener.IsOpen)
        {
            if (aim is not null || _aimed) _listener.PadAim(aim);
            _aimed = aim is not null;
        }
        else _aimed = false;
        // With no gamepad there's only one to wait for: a look every two seconds, not twenty a second.
        var every = TimeSpan.FromMilliseconds(!anyConnected ? 2000 : _listener.IsOpen ? 16 : 50);
        if (_timer.Interval != every) _timer.Interval = every; // setting it starts the wait again
    }

    public void Dispose() => _timer.Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputPad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputPad Gamepad;
    }

    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint user, out XInputState state);
}
