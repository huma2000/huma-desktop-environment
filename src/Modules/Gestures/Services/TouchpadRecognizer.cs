using Gestures.Models;

namespace Gestures.Services;

/// <summary>
/// Tells three- and four-finger swipes and taps from the touchpad's contacts, frame by frame.
/// A gesture begins when the third finger touches; it is a swipe once the fingers travel far enough
/// together (the most of the way they went decides which way; once per touch, as Windows does), and
/// a tap if every finger lifts soon without moving. Positions are shares of the pad's longer side,
/// so a swipe is as long either way. No interface, no Windows: tested alone.
/// </summary>
internal sealed class TouchpadRecognizer
{
    /// <summary>How far the fingers travel together for a swipe (share of the pad's longer side).</summary>
    public const double Travel = 0.1;

    /// <summary>A tap: lifted within this time, having moved less than this.</summary>
    public const int TapMs = 350;
    public const double TapMove = 0.03;

    /// <summary>Fingers that touch this soon after the gesture began count with it (they never land at once).</summary>
    public const int SettleMs = 150;

    public readonly record struct Contact(int Id, double X, double Y);

    private readonly Dictionary<int, (double X, double Y)> _start = new();
    private bool _active, _fired;
    private int _fingers;
    private long _began;
    private double _moved;

    /// <summary>The fingers on the pad now (<paramref name="contacts"/>, touching) at <paramref name="ms"/>; a gesture when this frame completes one.</summary>
    public (int Fingers, TouchMotion Motion)? Frame(IReadOnlyList<Contact> contacts, long ms)
    {
        var count = contacts.Count;
        if (!_active)
        {
            if (count < 3) return null;
            _active = true;
            _fired = false;
            _began = ms;
            _fingers = count;
            _moved = 0;
            _start.Clear();
            foreach (var c in contacts) _start[c.Id] = (c.X, c.Y);
            return null;
        }
        if (count == 0)
        {
            _active = false;
            var tap = !_fired && ms - _began <= TapMs && _moved < TapMove;
            return tap ? (Math.Min(_fingers, 4), TouchMotion.Tap) : null;
        }
        if (count > _fingers && !_fired && ms - _began <= SettleMs) _fingers = count;
        double dx = 0, dy = 0;
        var known = 0;
        foreach (var c in contacts)
        {
            if (!_start.TryGetValue(c.Id, out var from))
            {
                _start[c.Id] = (c.X, c.Y);
                continue;
            }
            dx += c.X - from.X;
            dy += c.Y - from.Y;
            known++;
        }
        if (known == 0) return null;
        dx /= known;
        dy /= known;
        _moved = Math.Max(_moved, Math.Max(Math.Abs(dx), Math.Abs(dy)));
        if (_fired || count < 3 || Math.Max(Math.Abs(dx), Math.Abs(dy)) < Travel) return null;
        _fired = true;
        var motion = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? TouchMotion.Right : TouchMotion.Left) : (dy > 0 ? TouchMotion.Down : TouchMotion.Up);
        return (Math.Min(_fingers, 4), motion);
    }

    /// <summary>The touchpad stopped reporting (it was turned off, the session locked): no gesture under way.</summary>
    public void Reset()
    {
        _active = false;
        _start.Clear();
    }
}
