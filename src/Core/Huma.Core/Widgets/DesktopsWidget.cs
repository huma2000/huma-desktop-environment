using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>
/// Windows' virtual desktops: a box for each on the face, the one in use filled. The mouse wheel
/// over it goes to the next or the previous; its flyout lists them by name to switch to, makes a
/// new one, closes the one in use, or opens Task View. It follows Windows as desktops change
/// (Explorer's registry key is watched, nothing polled). Pointed at, it shows every desktop in small,
/// live (<see cref="DesktopsPreview"/>).
/// </summary>
internal sealed class DesktopsWidget : Widget
{
    private const int MostBoxes = 9;
    private readonly StackPanel _boxes;
    private VirtualDesktops.Watcher? _watcher;
    private string _shown = "";
    private bool _hovered;
    private Action? _refreshFlyout;

    public DesktopsWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _boxes = new StackPanel { Orientation = look.Horizontal ? Orientation.Horizontal : Orientation.Vertical, Margin = new Thickness(2, 0, 2, 0) };
        SetFace(_boxes);
        Loaded += (_, _) =>
        {
            _watcher ??= new VirtualDesktops.Watcher(() => Dispatcher.InvokeAsync(() =>
            {
                Update();
                _refreshFlyout?.Invoke();
            }));
            Update();
        };
        Unloaded += (_, _) =>
        {
            _watcher?.Dispose();
            _watcher = null;
            if (_hovered) DesktopsPreview.CloseNow();
        };
        MouseEnter += (_, e) =>
        {
            // Not while something is dragged over it.
            if (Settings.NoPreview || e.LeftButton == MouseButtonState.Pressed) return;
            _hovered = true;
            DesktopsPreview.Hover(this, Look.Horizontal);
        };
        MouseLeave += (_, _) =>
        {
            _hovered = false;
            DesktopsPreview.Leave();
        };
        PreviewMouseDown += (_, _) => DesktopsPreview.CloseNow(); // its flyout, its menu, or a drag
        PreviewTouchDown += (_, _) => DesktopsPreview.CloseNow();
        PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            _ = VirtualDesktopControl.Switch(e.Delta < 0 ? 1 : -1);
        };
    }

    protected override void Update()
    {
        var desktops = VirtualDesktops.List();
        var current = VirtualDesktopControl.CurrentIndex(desktops);
        var count = Math.Max(1, desktops.Count);
        var name = current >= 0 ? desktops[current].Name : Loc.Format("HumaVirtualDesktopNumber", 1);
        var tip = Loc.Format("WidgetDesktopsTip", name, count);
        ToolTip = Settings.NoPreview ? tip : null; // the preview says it
        System.Windows.Automation.AutomationProperties.SetName(this, tip);
        var key = $"{count}/{current}/{Look.Size}";
        if (key == _shown) return;
        _shown = key;
        _boxes.Children.Clear();
        var side = Math.Max(10, Math.Round(Look.Size * 0.34));
        if (count > MostBoxes)
        {
            // Too many for boxes: "3/12".
            var text = FaceText(bold: true);
            text.Text = $"{Math.Max(1, current + 1)}/{count}";
            _boxes.Children.Add(FaceGlyph("", 0.4));
            _boxes.Children.Add(text);
            return;
        }
        for (var i = 0; i < count; i++)
        {
            var isCurrent = i == current || (current < 0 && i == 0);
            var box = Rounded(new Border
            {
                Width = side, Height = side, Margin = new Thickness(1.5), BorderThickness = new Thickness(1), BorderBrush = Look.Text,
                Child = new TextBlock
                {
                    Text = (i + 1).ToString(Formats), FontSize = Math.Max(8, Math.Round(side * 0.55)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            });
            if (isCurrent)
            {
                box.SetResourceReference(Border.BackgroundProperty, "Huma.Accent");
                ((TextBlock)box.Child).Foreground = TryFindResource("Huma.AccentText") as Brush ?? Look.Text;
            }
            else ((TextBlock)box.Child).Foreground = Look.Text;
            _boxes.Children.Add(box);
        }
    }

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetDesktopsPreview", !Settings.NoPreview, on => { Settings.NoPreview = !on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetDesktopsNew"), VirtualDesktopControl.New));
        menu.Items.Add(Entry(Loc.Get("WidgetDesktopsTaskView"), VirtualDesktopControl.TaskView));
    }

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = 280 };
        panel.Children.Add(Line(Loc.Get("WidgetDesktops"), 0.7));
        var list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(list);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Button(Loc.Get("WidgetDesktopsNew"), VirtualDesktopControl.New));
        buttons.Children.Add(Button(Loc.Get("WidgetDesktopsClose"), VirtualDesktopControl.CloseCurrent));
        panel.Children.Add(buttons);
        panel.Children.Add(Link(Loc.Get("WidgetDesktopsTaskView"), VirtualDesktopControl.TaskView));

        void Fill()
        {
            list.Children.Clear();
            var desktops = VirtualDesktops.List();
            var current = VirtualDesktopControl.CurrentIndex(desktops);
            if (desktops.Count == 0) desktops.Add(new VirtualDesktops.Desktop(Guid.Empty, Loc.Format("HumaVirtualDesktopNumber", 1)));
            for (var i = 0; i < desktops.Count; i++)
            {
                var index = i;
                var isCurrent = i == current || (current < 0 && i == 0);
                var row = Rounded(new Border { Padding = new Thickness(8, 5, 8, 5), Cursor = Cursors.Hand, Background = Brushes.Transparent });
                var text = new TextBlock { Text = $"{i + 1}   {desktops[i].Name}", FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal };
                row.Child = text;
                if (isCurrent)
                {
                    row.SetResourceReference(Border.BackgroundProperty, "Huma.Accent");
                    text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.AccentText");
                }
                else
                {
                    row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
                    row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
                    row.MouseLeftButtonUp += async (_, e) =>
                    {
                        e.Handled = true;
                        await VirtualDesktopControl.SwitchTo(index);
                    };
                }
                list.Children.Add(row);
            }
        }

        _refreshFlyout = Fill;
        panel.Loaded += (_, _) => Fill();
        panel.Unloaded += (_, _) => _refreshFlyout = null;
        return panel;

        static Button Button(string text, Action click)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6) };
            button.Click += (_, _) => Run(click);
            return button;
        }
    }
}
