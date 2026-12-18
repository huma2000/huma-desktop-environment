using System.Windows;
using System.Windows.Controls;
using MagicSnap.Models;
using MagicSnap.Services;

namespace MagicSnap.Views;

/// <summary>The window placing page: dragging to edges, the layouts on the maximize button, and the placements' keys.</summary>
internal sealed class SnapPage : ScrollViewer
{
    public const string PageId = "magicsnap";

    private readonly MagicSnapModule _module;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };

    public SnapPage(MagicSnapModule module)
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

        _panel.Children.Add(Heading("SnapDragHeading"));
        _panel.Children.Add(Hint(Loc.Get("SnapDragHint")));
        _panel.Children.Add(When("SnapDragWhen", s.DragSnap, v => s.DragSnap = v));
        _panel.Children.Add(Hint(Loc.Get(MagicSnapModule.WindowsSnaps() ? "SnapWindowsSnaps" : "SnapWindowsDoesnt")));

        _panel.Children.Add(Heading("SnapLayoutsHeading"));
        _panel.Children.Add(Hint(Loc.Get("SnapLayoutsHint")));
        _panel.Children.Add(When("SnapLayoutsWhen", s.HoverLayouts, v => s.HoverLayouts = v));

        _panel.Children.Add(Heading("SnapKeysHeading"));
        _panel.Children.Add(Hint(Loc.Get("SnapKeysHint")));
        foreach (var placement in Enum.GetValues<Placement>())
            _panel.Children.Add(KeyRow(Loc.Get("SnapPlace" + placement), s.KeysOf(placement)));
        _panel.Children.Add(KeyRow(Loc.Get("SnapPickerTitle"), s.PickerKeys));
        var open = new Button { Content = Loc.Get("SnapOpenShortcuts"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        open.Click += (_, _) => HumaSettings.Open("shortcuts");
        _panel.Children.Add(open);
    }

    private DockPanel KeyRow(string what, string? keys)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = what, Style = (Style)FindResource("Label") });
        row.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(keys) ? Loc.Get("SnapNoKeys") : keys, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private DockPanel When(string labelKey, WhenUse now, Action<WhenUse> set)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        var box = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, key) in new[] { (WhenUse.Automatic, "SnapWhenAutomatic"), (WhenUse.Always, "SnapWhenAlways"), (WhenUse.Off, "SnapWhenOff") })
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
