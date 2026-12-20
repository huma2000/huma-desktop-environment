using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Huma.Core.Widgets;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// The dock unlocked to rearrange it: its items have an outline and don't open; dragged, the others
/// make room as it goes. A note beside the dock says so and has the button to finish (Esc too).
/// Also, the line that shows where something dragged over the dock would go.
/// </summary>
internal sealed partial class DockWindow
{
    private readonly ArrangeLayer _layer = new();
    private bool _arranging;
    private ItemMover? _moving;
    private Point? _pressed;
    private Popup? _arrangeNote;
    private readonly DispatcherTimer _arrangeKeys = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private bool _escWasDown;

    /// <summary>Its items are being rearranged (a dock that hides itself stays out meanwhile).</summary>
    public bool Arranging => _arranging;

    private void FollowArranging()
    {
        _layer.Cursor = Cursors.SizeAll;
        _layer.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _pressed = ItemAt(e.GetPosition(_items)) is null ? null : e.GetPosition(_items);
            if (_pressed is not null) _layer.CaptureMouse();
        };
        _layer.MouseMove += (_, e) => MoveHeld(e.GetPosition(_items));
        _layer.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            LetGo(keep: true);
        };
        _layer.LostMouseCapture += (_, _) => LetGo(keep: false);
        _layer.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_pressed is not null) return;
            if (ItemAt(e.GetPosition(_items)) is { } item && ViewOf(item) is Border view && _keyActions.TryGetValue(view, out var actions) && actions.Menu is { } menu) menu();
            else OpenMenu(DockMenu());
        };
        _arrangeKeys.Tick += (_, _) =>
        {
            var down = NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE);
            if (down && !_escWasDown)
            {
                if (_moving is not null) LetGo(keep: false); // this one back first
                else if (!_menuOpen) Rearrange(false);
            }
            _escWasDown = down;
        };
    }

    private FrameworkElement? ViewOf(DockItem item) => _items.Children.OfType<FrameworkElement>().FirstOrDefault(v => v.Tag == item);

    /// <summary>Unlocks the items to move them, or locks them again.</summary>
    public void Rearrange(bool on)
    {
        if (on == _arranging || on && !_shown) return;
        LetGo(keep: false);
        _arranging = on;
        Zoom(null);
        WindowPreview.CloseNow();
        WidgetFlyout.CloseNow();
        _layer.Active = on;
        if (on)
        {
            KeyboardOff(giveBack: true);
            Reveal();
            _escWasDown = NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE);
            _arrangeKeys.Start();
            ShowArrangeNote();
        }
        else
        {
            _arrangeKeys.Stop();
            if (_arrangeNote is { } note) note.IsOpen = false;
            _arrangeNote = null;
            if (_dock.Stays == DockMode.AutoHide && !IsMouseOver) _hideTimer.Start();
        }
        Settle(); // in front while it's being arranged
    }

    /// <summary>"Drag the items…" and a button to finish, beside the dock, away from its edge.</summary>
    private void ShowArrangeNote()
    {
        var done = new Button { Content = Loc.Get("DockArrangeDone"), Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(14, 4, 14, 4), VerticalAlignment = VerticalAlignment.Center };
        done.Click += (_, _) => Rearrange(false);
        var text = new TextBlock { Text = Loc.Get("DockArrangeHint"), TextWrapping = TextWrapping.Wrap, MaxWidth = 320, VerticalAlignment = VerticalAlignment.Center };
        var plate = new Border { Padding = new Thickness(12, 8, 8, 8), BorderThickness = new Thickness(1), Margin = new Thickness(8), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { text, done } } };
        plate.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        plate.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        plate.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        plate.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        plate.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Huma.MenuForeground");
        plate.SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "Huma.FontSize");
        plate.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "Huma.FontFamily");
        _arrangeNote = new Popup
        {
            PlacementTarget = _frame, AllowsTransparency = true, StaysOpen = true, Child = plate,
            Placement = _dock.Edge switch { DockEdge.Bottom => PlacementMode.Top, DockEdge.Top => PlacementMode.Bottom, DockEdge.Left => PlacementMode.Right, _ => PlacementMode.Left },
        };
        _arrangeNote.IsOpen = true;
    }

    /// <summary>The dock was made again, or its open windows: the outlines and the note go where it is now.</summary>
    private void ArrangedAgain()
    {
        _layer.InvalidateVisual();
        if (_arrangeNote is not { } note) return;
        note.HorizontalOffset = 1; // a popup only looks at where its target is when something of its own changes
        note.HorizontalOffset = 0;
    }

    private MenuItem ArrangeEntry()
    {
        var entry = new MenuItem { Header = Loc.Get("DockMenuArrange"), IsCheckable = true, IsChecked = _arranging };
        entry.Click += (_, _) => Rearrange(!_arranging);
        return entry;
    }

    /// <summary>An item dragged without unlocking: along the dock (reordered) or onto another dock (moved there).</summary>
    private void DragItem(FrameworkElement view, DockItem item)
    {
        view.Opacity = 0.4;
        try
        {
            DragDrop.DoDragDrop(view, new DataObject(ItemFormat, $"{_dock.Id}|{_dock.Items.IndexOf(item)}"), DragDropEffects.Move);
        }
        finally
        {
            view.ClearValue(OpacityProperty);
            ShowInsert(null);
        }
    }

    private void MoveHeld(Point p)
    {
        if (_pressed is not { } from) return;
        var horizontal = _items.Orientation == Orientation.Horizontal;
        if (_moving is null)
        {
            if (Math.Abs(p.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (ItemAt(from) is not { } item) return;
            _moving = Hold(item, horizontal ? from.X : from.Y, horizontal);
        }
        _moving.Move(horizontal ? p.X : p.Y);
    }

    /// <summary>Where everything is on the dock now, and where it'd go in another order: the open windows keep their place among the items.</summary>
    private ItemMover Hold(DockItem held, double pointer, bool horizontal)
    {
        var items = _dock.Items.ToList();
        var views = items.Select(i => ViewOf(i)!).ToList();
        var rest = _runningStart < 0 ? [] : _items.Children.OfType<FrameworkElement>().Skip(_runningStart).Take(_runningCount).ToList();
        double Length(FrameworkElement view)
        {
            var margin = _far is { } far && far.View == view ? far.Margin : view.Margin; // without the gap before it
            return horizontal ? view.ActualWidth + margin.Left + margin.Right : view.ActualHeight + margin.Top + margin.Bottom;
        }
        var lengths = views.Select(Length).ToList();
        var restLength = rest.Sum(Length);
        var gap = _far is { } end ? (horizontal ? end.View.Margin.Left - end.Margin.Left : end.View.Margin.Top - end.Margin.Top) : 0;
        return new ItemMover(views, rest, horizontal, order =>
        {
            var at = DockLayout.RunningIndex(order.Select(i => items[i]).ToList());
            return ItemMover.Places(order, lengths, 0, at, restLength, at < order.Count ? gap : 0);
        }, items.IndexOf(held), pointer, _layer.InvalidateVisual);
    }

    private void LetGo(bool keep)
    {
        _pressed = null;
        var moving = _moving;
        _moving = null; // first: letting the mouse go ends up here again
        if (_layer.IsMouseCaptured) _layer.ReleaseMouseCapture();
        if (moving is null) return;
        moving.End();
        if (keep && moving.Changed) _manager.Reorder(_dock, _dock.Current, moving.Order.Select(i => _dock.Items[i]).ToList());
        else
        {
            RefreshRunning(); // what changed meanwhile
            PlaceSoon();
        }
    }

    // ------------------------------------------------------------ where a drop would go

    /// <summary>A line where what's dragged over the dock would go; null: none.</summary>
    private void ShowInsert(int? index)
    {
        if (index is not { } at || _dock.Items.Count == 0)
        {
            _layer.Insert = null;
            return;
        }
        var horizontal = _items.Orientation == Orientation.Horizontal;
        var after = at >= _dock.Items.Count;
        if (ViewOf(_dock.Items[after ? _dock.Items.Count - 1 : at]) is not { } view) return;
        var bounds = view.TransformToVisual(_layer).TransformBounds(new Rect(0, 0, view.ActualWidth, view.ActualHeight));
        _layer.Insert = horizontal
            ? new Rect((after ? bounds.Right : bounds.Left) - 1.5, bounds.Top, 3, bounds.Height)
            : new Rect(bounds.Left, (after ? bounds.Bottom : bounds.Top) - 1.5, bounds.Width, 3);
    }

    /// <summary>Over the items: the outlines while they're unlocked (taking the mouse from them), and the line of a drop.</summary>
    private sealed class ArrangeLayer : FrameworkElement
    {
        private bool _active;
        private Rect? _insert;

        public ArrangeLayer() => IsHitTestVisible = false;

        public Panel? Items { get; set; }

        public bool Active
        {
            get => _active;
            set
            {
                IsHitTestVisible = _active = value;
                InvalidateVisual();
            }
        }

        public Rect? Insert
        {
            get => _insert;
            set
            {
                if (_insert == value) return;
                _insert = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var accent = Theme.Brush(ThemeColor.Accent);
            if (_active && Items is { } items)
            {
                drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // takes the mouse
                var pen = new Pen(accent, 1) { DashStyle = new DashStyle([3, 2], 0) };
                foreach (var view in items.Children.OfType<FrameworkElement>().Where(v => v.Tag is DockItem && v.IsVisible))
                {
                    var r = view.TransformToVisual(this).TransformBounds(new Rect(0, 0, view.ActualWidth, view.ActualHeight));
                    r.Inflate(r.Width > 3 ? -0.5 : 2, r.Height > 3 ? -0.5 : 2); // a separator is only a line
                    drawing.DrawRoundedRectangle(null, pen, r, Theme.Corners.Small, Theme.Corners.Small);
                }
            }
            if (_insert is { } line) drawing.DrawRoundedRectangle(accent, null, line, 1.5, 1.5);
        }
    }
}
