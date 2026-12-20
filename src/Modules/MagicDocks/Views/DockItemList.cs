using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// A dock's items as a list, in the settings: dragged up and down (or moved with the arrows) and
/// removed, with the dock itself following at once, brought in front meanwhile.
/// </summary>
internal sealed class DockItemList : StackPanel
{
    private const string Icons = "Segoe Fluent Icons, Segoe MDL2 Assets";
    private readonly DockManager _manager;
    private readonly DockSettings _dock;
    private readonly DockTab _tab;
    private List<DockItem> _shown = new();
    private ItemMover? _moving;
    private Point? _pressed;
    private FrameworkElement? _row;
    private Window? _window;
    /// <summary>The order before the item held now was picked up.</summary>
    private List<DockItem> _before = new();

    public DockItemList(DockManager manager, DockSettings dock, DockTab tab)
    {
        (_manager, _dock, _tab) = (manager, dock, tab);
        HorizontalAlignment = HorizontalAlignment.Left;
        Width = 420;
        Background = Brushes.Transparent;
        Fill();
        Loaded += (_, _) =>
        {
            _manager.DockChanged += OnDockChanged;
            OnDockChanged(_dock);
        };
        Unloaded += (_, _) =>
        {
            _manager.DockChanged -= OnDockChanged;
            LetGo(keep: false);
        };
        MouseMove += (_, e) => Drag(e.GetPosition(this));
        MouseLeftButtonUp += (_, _) => LetGo(keep: true);
        LostMouseCapture += (_, _) => LetGo(keep: false);
    }

    /// <summary>Esc while an item is held: it goes back, and the window stays.</summary>
    private void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || _moving is null) return;
        e.Handled = true;
        LetGo(keep: false);
    }

    private void OnDockChanged(DockSettings dock)
    {
        if (dock == _dock && _moving is null && !_shown.SequenceEqual(_tab.Items)) Fill();
    }

    /// <summary>What an item is called in the list (and in its menus).</summary>
    internal static string NameOf(DockItem item) => item.Kind switch
    {
        DockItemKind.Separator => Loc.Get("DockItemSeparator"),
        DockItemKind.NotificationArea => Loc.Get("DockNotificationArea"),
        DockItemKind.Widget => Huma.Core.Widgets.Widget.KindName(item.Widget?.Kind ?? default),
        DockItemKind.Start => Loc.Get("DockItemStart"),
        _ => HumaActions.Describe(DockManager.BuiltInAction(item.Kind) ?? item.Action ?? new HumaAction()),
    };

    private static string GlyphOf(DockItem item) => item.Kind switch
    {
        DockItemKind.Separator => "\uE76F", DockItemKind.NotificationArea => "\uE70D", DockItemKind.Start => "\uE71D",
        DockItemKind.Widget => item.Widget?.Kind switch
        {
            Huma.Core.Widgets.WidgetKind.Clock => "\uE823", Huma.Core.Widgets.WidgetKind.Volume => "\uE767", Huma.Core.Widgets.WidgetKind.Network => "\uE701",
            Huma.Core.Widgets.WidgetKind.Battery => "\uE83F", Huma.Core.Widgets.WidgetKind.Disk => "\uEDA2", Huma.Core.Widgets.WidgetKind.NowPlaying => "\uE8D6",
            Huma.Core.Widgets.WidgetKind.Note => "\uE70B", Huma.Core.Widgets.WidgetKind.Timer => "\uE916", Huma.Core.Widgets.WidgetKind.Files => "\uE8B7",
            Huma.Core.Widgets.WidgetKind.Weather => "\uE706", Huma.Core.Widgets.WidgetKind.Calendar => "\uE787", Huma.Core.Widgets.WidgetKind.Desktops => "\uE7C4", Huma.Core.Widgets.WidgetKind.Phone => "\uE8EA",
            _ => "\uE9D9",
        },
        _ => DockManager.TaskbarButtons.FirstOrDefault(b => b.Kind == item.Kind) is { Glyph: { } glyph } ? glyph
            : item.Action?.Kind switch { HumaActionKind.Keys => "\uE765", HumaActionKind.Command => "\uE945", _ => "\uE8A5" },
    };

    private void Fill()
    {
        _shown = _tab.Items.ToList();
        Children.Clear();
        if (_shown.Count == 0) Children.Add(new TextBlock { Text = Loc.Get("DockItemsNone"), Opacity = 0.7 });
        for (var i = 0; i < _shown.Count; i++) Children.Add(Row(_shown[i], i));
    }

    private static TextBlock Glyph(string glyph, double size) => new()
    {
        Text = glyph, FontFamily = new FontFamily(Icons), FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    private FrameworkElement Row(DockItem item, int index)
    {
        var name = NameOf(item);
        var row = new DockPanel();
        var grip = Glyph("\uE784", 14); // a grip to take it by
        grip.Opacity = 0.6;
        grip.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(grip, System.Windows.Controls.Dock.Left);
        row.Children.Add(grip);
        var picture = PictureOf(item) is { } image ? (FrameworkElement)new Image { Source = image, Width = 20, Height = 20 } : Glyph(GlyphOf(item), 16);
        var pictureRoom = new Grid { Width = 24, Margin = new Thickness(0, 0, 8, 0), Children = { picture } };
        DockPanel.SetDock(pictureRoom, System.Windows.Controls.Dock.Left);
        row.Children.Add(pictureRoom);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Right);
        Button Small(string glyph, string tip, bool enabled, Action click)
        {
            var button = new Button { Content = Glyph(glyph, 10), ToolTip = Loc.Get(tip), IsEnabled = enabled, Width = 28, MinHeight = 24, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0), Cursor = Cursors.Arrow };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{Loc.Get(tip)}: {name}");
            button.Click += (_, _) => click();
            return button;
        }
        buttons.Children.Add(Small("\uE70E", "DockItemEarlier", index > 0, () => Step(item, -1)));
        buttons.Children.Add(Small("\uE70D", "DockItemLater", index < _shown.Count - 1, () => Step(item, +1)));
        buttons.Children.Add(Small("\uE711", "DockMenuRemoveItem", true, () => _manager.RemoveItem(_dock, item)));
        row.Children.Add(buttons);
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });

        var view = new Border { Padding = new Thickness(8, 4, 4, 4), Margin = new Thickness(0, 1, 0, 1), BorderThickness = new Thickness(1), Child = row, Cursor = Cursors.SizeNS };
        TouchScroll.SetDrags(view, true);
        view.SetResourceReference(Border.BackgroundProperty, "Huma.DialogBackground");
        view.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        view.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerSmall");
        view.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            (_row, _pressed) = (view, e.GetPosition(this));
            CaptureMouse();
        };
        return view;
    }

    private static ImageSource? PictureOf(DockItem item)
    {
        if (item.Kind != DockItemKind.Action || item.Action is not { Kind: HumaActionKind.Open or HumaActionKind.Run } action) return null;
        return DockWindow.ShellPicture(action.Target, 20, 2);
    }

    /// <summary>One place up or down, for the keyboard: the same button of the same item keeps it.</summary>
    private void Step(DockItem item, int by)
    {
        var items = _tab.Items.ToList();
        var at = items.IndexOf(item);
        if (at < 0 || at + by < 0 || at + by >= items.Count) return;
        items.RemoveAt(at);
        items.Insert(at + by, item);
        _manager.Reorder(_dock, _tab, items);
        Dispatcher.InvokeAsync(() =>
        {
            if (_shown.IndexOf(item) is var now and >= 0 && Children[now] is Border { Child: DockPanel row } && row.Children.OfType<StackPanel>().FirstOrDefault() is { } buttons)
                buttons.Children.OfType<Button>().Skip(by < 0 ? 0 : 1).Concat(buttons.Children.OfType<Button>()).FirstOrDefault(b => b.IsEnabled)?.Focus();
        }, DispatcherPriority.Input);
    }

    private void Drag(Point p)
    {
        if (_pressed is not { } from || _row is null) return;
        if (_moving is null)
        {
            if (Math.Abs(p.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var rows = Children.OfType<FrameworkElement>().ToList();
            if (rows.IndexOf(_row) is not (var held and >= 0)) return;
            var lengths = rows.Select(r => r.ActualHeight + r.Margin.Top + r.Margin.Bottom).ToList();
            _before = _tab.Items.ToList();
            _manager.ShowTab(_dock, _tab); // what moves is seen on the dock
            _manager.BringForward(_dock, true);
            if (Window.GetWindow(this) is { } window) (_window = window).PreviewKeyDown += OnWindowKey;
            _moving = new ItemMover(rows, [], false, order => ItemMover.Places(order, lengths, 0), held, from.Y, () => { });
        }
        if (_moving.Move(p.Y)) _manager.Reorder(_dock, _tab, _moving.Order.Select(i => _before[i]).ToList(), keep: false);
        BringNear(p);
    }

    /// <summary>The page goes on when the item is held at its top or bottom.</summary>
    private void BringNear(Point p) => BringIntoView(new Rect(0, Math.Clamp(p.Y - 30, 0, ActualHeight), 1, 60));

    private void LetGo(bool keep)
    {
        _pressed = null;
        var moving = _moving;
        _moving = null; // first: letting the mouse go ends up here again
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (moving is null) return;
        moving.End();
        if (_window is { } window) window.PreviewKeyDown -= OnWindowKey;
        _window = null;
        _manager.Reorder(_dock, _tab, keep ? moving.Order.Select(i => _before[i]).ToList() : _before);
        _manager.BringForward(_dock, false);
        OnDockChanged(_dock);
    }
}
