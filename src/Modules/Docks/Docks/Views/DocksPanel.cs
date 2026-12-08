using System.Windows;
using System.Windows.Controls;
using Docks.Models;
using Docks.Services;

namespace Docks.Views;

/// <summary>The Docks page in HUMA's settings: every dock, where it goes and how it looks.</summary>
internal sealed class DocksPanel : ScrollViewer
{
    public const string PageId = "docks";

    private readonly DockManager _manager;
    private readonly StackPanel _list = new();

    public DocksPanel(DockManager manager)
    {
        _manager = manager;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        var panel = new StackPanel { Margin = new Thickness(24, 8, 24, 20) };
        Content = panel;
        panel.Children.Add(new TextBlock { Text = Loc.Get("DocksHeading"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Get("DocksHint"), Style = (Style)FindResource("Hint") });
        var add = new Button { Content = Loc.Get("DockAdd"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 8) };
        add.Click += (_, _) => _manager.AddDock();
        panel.Children.Add(add);
        panel.Children.Add(_list);

        Fill();
        _manager.DocksChanged += Fill;
        Unloaded += (_, _) => _manager.DocksChanged -= Fill;
    }

    private void Fill()
    {
        _list.Children.Clear();
        if (_manager.Config.Docks.Count == 0)
            _list.Children.Add(new TextBlock { Text = Loc.Get("DockNone"), Style = (Style)FindResource("Hint") });
        foreach (var dock in _manager.Config.Docks) _list.Children.Add(DockSection(dock));
    }

    private FrameworkElement DockSection(DockSettings dock)
    {
        var section = new StackPanel { Margin = new Thickness(0, 12, 0, 4) };
        section.Children.Add(new TextBlock { Text = dock.Name, Style = (Style)FindResource("Heading") });

        var name = new TextBox { Text = dock.Name, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        name.LostFocus += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text == dock.Name) return;
            dock.Name = name.Text.Trim();
            _manager.Changed(dock);
            ((TextBlock)section.Children[0]).Text = dock.Name;
        };
        section.Children.Add(Row("DockName", name));

        var screens = DisplaySetup.Current().Monitors;
        var screenChoices = new List<(string, object?)> { (Loc.Get("DockScreenPrimary"), null) };
        for (var i = 0; i < screens.Count; i++)
            if (!screens[i].IsPrimary) screenChoices.Add((Loc.Format("DockScreenN", i + 1), screens[i].Device));
        if (dock.Monitor is { } missing && !screenChoices.Any(c => Equals(c.Item2, missing)))
            screenChoices.Add((Loc.Format("DockScreenN", "?"), missing)); // not connected now: kept
        section.Children.Add(Row("DockScreen", Combo(screenChoices, dock.Monitor, v => dock.Monitor = (string?)v, dock)));

        section.Children.Add(Row("DockEdge", Combo(new (string, object?)[]
        {
            (Loc.Get("DockEdgeBottom"), DockEdge.Bottom), (Loc.Get("DockEdgeTop"), DockEdge.Top),
            (Loc.Get("DockEdgeLeft"), DockEdge.Left), (Loc.Get("DockEdgeRight"), DockEdge.Right),
        }, dock.Edge, v => dock.Edge = (DockEdge)v!, dock)));

        section.Children.Add(Row("DockAlign", Combo(new (string, object?)[]
        {
            (Loc.Get("DockAlignStart"), DockAlign.Start), (Loc.Get("DockAlignCenter"), DockAlign.Center), (Loc.Get("DockAlignEnd"), DockAlign.End),
        }, dock.Align, v => dock.Align = (DockAlign)v!, dock)));

        var lengths = new List<(string, object?)> { (Loc.Get("DockLengthItems"), null) };
        lengths.AddRange(new[] { 25, 50, 75 }.Select(p => (Loc.Format("DockLengthPercent", p), (object?)p)));
        lengths.Add((Loc.Get("DockLengthFull"), 100));
        section.Children.Add(Row("DockLength", Combo(lengths, dock.LengthPercent, v => dock.LengthPercent = (int?)v, dock)));

        section.Children.Add(Row("DockIconSize", Combo(new[] { 24, 32, 40, 48, 64, 80, 96 }.Select(s => ($"{s}", (object?)s)),
            dock.IconSize, v => dock.IconSize = (int)v!, dock)));

        section.Children.Add(Row("DockMode", Combo(new (string, object?)[]
        {
            (Loc.Get("DockModeFloat"), DockMode.Float), (Loc.Get("DockModeReserve"), DockMode.Reserve),
            (Loc.Get("DockModeAutoHide"), DockMode.AutoHide), (Loc.Get("DockModeBelow"), DockMode.Below),
        }, dock.Mode, v => dock.Mode = (DockMode)v!, dock)));

        section.Children.Add(Row("DockZoom", Combo(new (string, object?)[]
        {
            (Loc.Get("DockZoomOff"), 100), ("125 %", 125), ("150 %", 150), ("200 %", 200),
        }, dock.ZoomPercent, v => dock.ZoomPercent = (int)v!, dock)));

        var labels = new CheckBox { Content = Loc.Get("DockShowLabels"), IsChecked = dock.ShowLabels };
        // Checked/Unchecked rather than Click: also ticked by the keyboard and by accessibility tools.
        RoutedEventHandler labelsChanged = (_, _) =>
        {
            dock.ShowLabels = labels.IsChecked == true;
            _manager.Changed(dock);
        };
        labels.Checked += labelsChanged;
        labels.Unchecked += labelsChanged;
        section.Children.Add(Row("DockLabels", labels));

        var colors = DockLook.Colors.Select(c => (Loc.Get(c.Key), (object?)c.Value)).ToList();
        if (!colors.Any(c => string.Equals((string?)c.Item2, dock.Background, StringComparison.OrdinalIgnoreCase)))
            colors.Add((dock.Background, dock.Background)); // a color set in docks.json by hand
        section.Children.Add(Row("DockBackground", Combo(colors,
            colors.First(c => string.Equals((string?)c.Item2, dock.Background, StringComparison.OrdinalIgnoreCase)).Item2,
            v => dock.Background = (string)v!, dock)));

        section.Children.Add(Row("DockOpacity", Combo(new[] { 100, 90, 75, 50, 25 }.Select(p => ($"{p} %", (object?)p)),
            dock.OpacityPercent, v => dock.OpacityPercent = (int)v!, dock)));

        section.Children.Add(Row("DockCorners", Combo(new (string, object?)[]
        {
            (Loc.Get("DockCornersSquare"), 0), (Loc.Get("DockCornersSoft"), 4), (Loc.Get("DockCornersRound"), 10), (Loc.Get("DockCornersPill"), 999),
        }, dock.Corners, v => dock.Corners = (int)v!, dock)));

        // Like gardens: only on some desktop pages, or some virtual desktops (rows only when there's a choice).
        if (DesktopPages.Names.Count > 1)
            section.Children.Add(Row("DockPages", Choices(
                DesktopPages.Names.Select((n, i) => (n, i)).ToList(), dock.Pages,
                chosen => _manager.SetShowOn(dock, chosen, dock.VirtualDesktops))));
        if (VirtualDesktops.List() is { Count: > 1 } desktops)
            section.Children.Add(Row("DockVirtualDesktops", Choices(
                desktops.Select(d => (d.Name, d.Id)).ToList(), dock.VirtualDesktops,
                chosen => _manager.SetShowOn(dock, dock.Pages, chosen))));

        var remove = new Button { Content = Loc.Get("DockRemove"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(Window.GetWindow(this)!, Loc.Format("DockConfirmRemove", dock.Name), Loc.Get("DocksHeading"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                _manager.RemoveDock(dock);
        };
        section.Children.Add(remove);
        return section;
    }

    private static FrameworkElement Row(string labelKey, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var label = new TextBlock { Text = Loc.Get(labelKey), Width = 200, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(label, System.Windows.Controls.Dock.Left);
        row.Children.Add(label);
        row.Children.Add(control);
        return row;
    }

    /// <summary>
    /// A box to tick per choice; none ticked means all. Values ticked but not offered now (a page or
    /// desktop that's gone) are kept.
    /// </summary>
    private static FrameworkElement Choices<T>(List<(string Name, T Value)> choices, List<T>? current, Action<List<T>?> set)
    {
        var panel = new StackPanel();
        var boxes = new WrapPanel();
        var kept = current?.Where(v => !choices.Any(c => Equals(c.Value, v))).ToList() ?? new List<T>();
        foreach (var (name, value) in choices)
        {
            var box = new CheckBox { Content = name, Tag = value, IsChecked = current?.Contains(value) == true, Margin = new Thickness(0, 0, 16, 4) };
            RoutedEventHandler changed = (_, _) =>
            {
                var chosen = boxes.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (T)b.Tag).ToList();
                set(chosen.Count == 0 ? null : chosen.Concat(kept).ToList());
            };
            box.Checked += changed;
            box.Unchecked += changed;
            boxes.Children.Add(box);
        }
        panel.Children.Add(boxes);
        panel.Children.Add(new TextBlock { Text = Loc.Get("DockShowsOnHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    private ComboBox Combo(IEnumerable<(string Text, object? Value)> choices, object? current, Action<object?> set, DockSettings dock)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (text, value) in choices)
        {
            var entry = new ComboBoxItem { Content = text, Tag = value };
            box.Items.Add(entry);
            if (Equals(value, current)) box.SelectedItem = entry;
        }
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem chosen) return;
            set(chosen.Tag);
            _manager.Changed(dock);
        };
        return box;
    }
}
