using System.Windows;
using System.Windows.Controls;
using Placing.Models;
using Placing.Services;

namespace Placing.Views;

/// <summary>The window placing page: dragging to edges, the layouts on the maximize button, and the placements' keys.</summary>
internal sealed class PlacingPage : ScrollViewer
{
    public const string PageId = "placing";

    private readonly PlacingModule _module;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };

    public PlacingPage(PlacingModule module)
    {
        _module = module;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Build(); };
        Build();
    }

    private TextBlock Heading(string key) => new() { Text = Loc.Get(key), Style = (Style)FindResource("Heading") };
    private TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint") };

    private void Build()
    {
        var s = _module.Settings;
        _panel.Children.Clear();

        _panel.Children.Add(Heading("PlacingDragHeading"));
        _panel.Children.Add(Hint(Loc.Get("PlacingDragHint")));
        _panel.Children.Add(When("PlacingDragWhen", s.DragSnap, v => s.DragSnap = v));
        _panel.Children.Add(Hint(Loc.Get(PlacingModule.WindowsSnaps() ? "PlacingWindowsSnaps" : "PlacingWindowsDoesnt")));

        _panel.Children.Add(Heading("PlacingLayoutsHeading"));
        _panel.Children.Add(Hint(Loc.Get("PlacingLayoutsHint")));
        _panel.Children.Add(When("PlacingLayoutsWhen", s.HoverLayouts, v => s.HoverLayouts = v));

        _panel.Children.Add(Heading("PlacingKeysHeading"));
        _panel.Children.Add(Hint(Loc.Get("PlacingKeysHint")));
        foreach (var placement in Enum.GetValues<Placement>())
            _panel.Children.Add(KeyRow(Loc.Get("PlacingPlace" + placement), s.KeysOf(placement)));
        _panel.Children.Add(KeyRow(Loc.Get("PlacingPickerTitle"), s.PickerKeys));
        var open = new Button { Content = Loc.Get("PlacingOpenShortcuts"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        open.Click += (_, _) => HumaSettings.Open("shortcuts");
        _panel.Children.Add(open);
    }

    private DockPanel KeyRow(string what, string? keys)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = what, Style = (Style)FindResource("Label") });
        row.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(keys) ? Loc.Get("PlacingNoKeys") : keys, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private DockPanel When(string labelKey, WhenUse now, Action<WhenUse> set)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        var box = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, key) in new[] { (WhenUse.Automatic, "PlacingWhenAutomatic"), (WhenUse.Always, "PlacingWhenAlways"), (WhenUse.Off, "PlacingWhenOff") })
            box.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = value, IsSelected = now == value });
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.Get(labelKey));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem { Tag: WhenUse value }) return;
            set(value);
            _module.Apply();
        };
        row.Children.Add(box);
        return row;
    }
}
