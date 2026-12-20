using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MagicDocks.Views;

/// <summary>Where everything in a row goes, in some order: where each item starts, and what isn't an item (a dock's open windows).</summary>
internal readonly record struct ItemPlaces(double[] Starts, double Rest);

/// <summary>
/// One of a row's (or a column's) items held with the pointer: it follows it, and the others slide
/// aside to where they'd be if it were let go there. Only drawn elsewhere: the panel keeps its
/// children as they are until the new order is wanted.
/// </summary>
internal sealed class ItemMover
{
    private readonly IReadOnlyList<FrameworkElement> _items, _rest;
    private readonly bool _horizontal;
    private readonly Func<IReadOnlyList<int>, ItemPlaces> _places;
    private readonly int _held;
    private readonly double _from;
    private readonly ItemPlaces _before;
    private readonly Action _moved;
    private ItemPlaces _now;
    private double _pointer;

    /// <param name="items">The items, in their order now.</param>
    /// <param name="rest">What moves aside together without being an item.</param>
    /// <param name="places">Where everything goes with the items in the order given (by their index now).</param>
    /// <param name="held">The one held, and where along the row (<paramref name="pointer"/>).</param>
    /// <param name="moved">Something was drawn elsewhere, or the order changed.</param>
    public ItemMover(IReadOnlyList<FrameworkElement> items, IReadOnlyList<FrameworkElement> rest, bool horizontal,
        Func<IReadOnlyList<int>, ItemPlaces> places, int held, double pointer, Action moved)
    {
        (_items, _rest, _horizontal, _places, _held, _from, _pointer, _moved) = (items, rest, horizontal, places, held, pointer, pointer, moved);
        Order = Enumerable.Range(0, items.Count).ToArray();
        _now = _before = places(Order);
        foreach (var view in _items.Concat(_rest)) view.RenderTransform = new TranslateTransform();
        Panel.SetZIndex(_items[_held], 10000);
        _items[_held].Opacity = 0.85;
        CompositionTarget.Rendering += Slide;
    }

    /// <summary>The order the items would have now, by their index before.</summary>
    public int[] Order { get; private set; }

    public bool Changed => !Order.SequenceEqual(Enumerable.Range(0, Order.Length));

    /// <summary>The pointer moved along the row. True: the order is another one.</summary>
    public bool Move(double pointer)
    {
        _pointer = pointer;
        var order = Best(_items.Count, _held, _before.Starts[_held] + pointer - _from, _places);
        if (order.SequenceEqual(Order)) return false;
        Order = order;
        _now = _places(order);
        return true;
    }

    /// <summary>Everything drawn where it is again.</summary>
    public void End()
    {
        CompositionTarget.Rendering -= Slide;
        foreach (var view in _items.Concat(_rest)) view.ClearValue(UIElement.RenderTransformProperty);
        _items[_held].ClearValue(UIElement.OpacityProperty);
        Panel.SetZIndex(_items[_held], 0);
        _moved();
    }

    /// <summary>Each frame, a third of the way to where it goes.</summary>
    private void Slide(object? sender, EventArgs e)
    {
        var drawn = false;
        void To(FrameworkElement view, double offset, bool atOnce = false)
        {
            var transform = (TranslateTransform)view.RenderTransform;
            var at = _horizontal ? transform.X : transform.Y;
            if (Math.Abs(at - offset) < 0.01) return;
            var next = atOnce || Math.Abs(at - offset) < 0.5 ? offset : at + (offset - at) / 3;
            if (_horizontal) transform.X = next;
            else transform.Y = next;
            drawn = true;
        }
        for (var i = 0; i < _items.Count; i++)
        {
            if (i == _held) To(_items[i], _pointer - _from, atOnce: true);
            else To(_items[i], _now.Starts[i] - _before.Starts[i]);
        }
        foreach (var view in _rest) To(view, _now.Rest - _before.Rest);
        if (drawn) _moved();
    }

    /// <summary>
    /// The order that puts <paramref name="held"/> nearest to where it's drawn (<paramref name="start"/>).
    /// It depends only on where the pointer is, not on how it got there: items of different sizes don't
    /// change places back and forth.
    /// </summary>
    internal static int[] Best(int count, int held, double start, Func<IReadOnlyList<int>, ItemPlaces> places)
    {
        int[]? best = null;
        var nearest = double.MaxValue;
        for (var at = 0; at < count; at++)
        {
            var order = Enumerable.Range(0, count).Where(i => i != held).ToList();
            order.Insert(at, held);
            var away = Math.Abs(places(order).Starts[held] - start);
            if (away >= nearest) continue;
            nearest = away;
            best = order.ToArray();
        }
        return best ?? [];
    }

    /// <summary>
    /// The items one after another from <paramref name="first"/>, each as long as <paramref name="lengths"/> says
    /// (by its index); before the one at <paramref name="restAt"/>, the rest (<paramref name="rest"/> long) and a
    /// <paramref name="gap"/>.
    /// </summary>
    internal static ItemPlaces Places(IReadOnlyList<int> order, IReadOnlyList<double> lengths, double first, int restAt = -1, double rest = 0, double gap = 0)
    {
        var starts = new double[order.Count];
        double at = first, restStart = first;
        for (var i = 0; i <= order.Count; i++)
        {
            if (i == restAt)
            {
                restStart = at;
                at += rest + gap;
            }
            if (i == order.Count) break;
            starts[order[i]] = at;
            at += lengths[order[i]];
        }
        return new ItemPlaces(starts, restStart);
    }
}
