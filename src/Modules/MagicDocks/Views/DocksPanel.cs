using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>The Docks page in HUMA's settings: every dock, where it goes and how it looks.</summary>
internal sealed class DocksPanel : ScrollViewer
{
    public const string PageId = "magicdocks";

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
        var add = new Button { Content = Loc.Get("DockAddAsk"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 8) };
        add.Click += (_, _) =>
        {
            var places = new ContextMenu { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            DockPlaces.Fill(places, _manager);
            places.IsOpen = true;
        };
        var deskbar = new Button { Content = Loc.Get("DockAddDeskbar"), ToolTip = Loc.Get("DockAddDeskbarTip"), Margin = new Thickness(0, 8, 0, 8) };
        deskbar.Click += (_, _) => _manager.AddDeskbar();
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { add, deskbar } });
        var reports = new CheckBox { Content = Loc.Get("DockAppReports"), IsChecked = _manager.Config.AppReports, Margin = new Thickness(0, 4, 0, 0) };
        RoutedEventHandler reportsChanged = (_, _) => _manager.SetAppReports(reports.IsChecked == true);
        reports.Checked += reportsChanged;
        reports.Unchecked += reportsChanged;
        panel.Children.Add(reports);
        panel.Children.Add(new TextBlock { Text = Loc.Get("DockAppReportsHint"), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 2, 0, 8) });
        panel.Children.Add(_tray);
        panel.Children.Add(_widgets);
        panel.Children.Add(_list);

        Fill();
        FillTray();
        FillWidgets();
        _manager.DocksChanged += Fill;
        _manager.DocksChanged += FillWidgets;
        _manager.TrayChanged += FillTray;
        Unloaded += (_, _) =>
        {
            _manager.DocksChanged -= Fill;
            _manager.DocksChanged -= FillWidgets;
            _manager.TrayChanged -= FillTray;
        };
    }

    // ------------------------------------------------------------ the notification area

    private readonly StackPanel _tray = new() { Margin = new Thickness(0, 4, 0, 12) };
    private string? _trayShown;

    /// <summary>
    /// Every icon programs have in the notification area, and where it goes on docks: shown, in
    /// the overflow or hidden; shown ones in order. Built again only when icons or places change
    /// (not when a program changes its tip, which some do every second).
    /// </summary>
    private void FillTray()
    {
        var places = new[] { TrayPlace.Shown, TrayPlace.Overflow, TrayPlace.Hidden };
        var icons = places.SelectMany(p => _manager.TrayIcons(p).Select(i => (Icon: i, Place: p))).ToList();
        var shown = (_manager.Tray is null) + "|" + string.Join("|", icons.Select(i => $"{i.Icon.Key}:{i.Place}"));
        if (shown == _trayShown) return;
        _trayShown = shown;

        _tray.Children.Clear();
        _tray.Children.Add(new TextBlock { Text = Loc.Get("DockNotificationArea"), Style = (Style)FindResource("Heading") });
        if (_manager.Tray is null)
        {
            _tray.Children.Add(new TextBlock { Text = Loc.Get("DockTrayNone"), Style = (Style)FindResource("Hint") });
            return;
        }
        _tray.Children.Add(new TextBlock { Text = Loc.Get("DockTrayHint"), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 0, 0, 6) });
        var shownCount = icons.Count(i => i.Place == TrayPlace.Shown);
        var index = 0;
        foreach (var (icon, place) in icons)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), ToolTip = string.IsNullOrWhiteSpace(icon.Tip) ? null : icon.Tip };
            var picture = new Image { Source = icon.Image, Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(picture, System.Windows.Controls.Dock.Left);
            row.Children.Add(picture);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Right);
            var choice = new ComboBox { MinWidth = 200, Margin = new Thickness(8, 0, 4, 0) };
            foreach (var p in places)
            {
                var entry = new ComboBoxItem { Content = Loc.Get(p switch { TrayPlace.Shown => "DockTrayShown", TrayPlace.Overflow => "DockTrayOverflow", _ => "DockTrayHidden" }), Tag = p };
                choice.Items.Add(entry);
                if (p == place) choice.SelectedItem = entry;
            }
            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedItem is ComboBoxItem { Tag: TrayPlace chosen } && chosen != place) _manager.SetTrayPlace(icon, chosen);
            };
            buttons.Children.Add(choice);
            var at = index++;
            Button Arrow(string glyph, string tip, bool enabled, int by)
            {
                var arrow = new Button
                {
                    Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 },
                    ToolTip = Loc.Get(tip), IsEnabled = enabled, Width = 28, MinHeight = 24, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0),
                    Visibility = place == TrayPlace.Shown ? Visibility.Visible : Visibility.Hidden,
                };
                arrow.Click += (_, _) => _manager.MoveTrayIcon(icon, by);
                return arrow;
            }
            buttons.Children.Add(Arrow(Glyph(0xE70E), "DockTrayEarlier", at > 0, -1));
            buttons.Children.Add(Arrow(Glyph(0xE70D), "DockTrayLater", at < shownCount - 1, +1));
            row.Children.Add(buttons);

            row.Children.Add(new TextBlock { Text = DockManager.TrayName(icon), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            _tray.Children.Add(row);
        }
    }

    private static string Glyph(int code) => char.ConvertFromUtf32(code);

    // ------------------------------------------------------------ widgets on the desktop

    private readonly StackPanel _widgets = new() { Margin = new Thickness(0, 4, 0, 12) };

    /// <summary>Widgets on their own on the desktop: added here, each with its size, where it shows, and a way to remove it.</summary>
    private void FillWidgets()
    {
        _widgets.Children.Clear();
        _widgets.Children.Add(new TextBlock { Text = Loc.Get("DockDesktopWidgets"), Style = (Style)FindResource("Heading") });
        _widgets.Children.Add(new TextBlock { Text = Loc.Get("DockDesktopWidgetsHint"), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 0, 0, 6) });
        var add = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
        add.Items.Add(new ComboBoxItem { Content = Loc.Get("DockAddWidget"), IsEnabled = false });
        foreach (var kind in Huma.Core.Widgets.Widget.Kinds) add.Items.Add(new ComboBoxItem { Content = Huma.Core.Widgets.Widget.KindName(kind), Tag = kind });
        add.SelectedIndex = 0;
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedItem is ComboBoxItem { Tag: Huma.Core.Widgets.WidgetKind kind }) _manager.AddDesktopWidget(kind);
        };
        _widgets.Children.Add(add);
        foreach (var widget in _manager.Config.DesktopWidgets)
        {
            var section = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            var line = new DockPanel();
            var remove = new Button { Content = Loc.Get("DockWidgetRemove"), Margin = new Thickness(8, 0, 0, 0) };
            remove.Click += (_, _) => _manager.RemoveDesktopWidget(widget);
            DockPanel.SetDock(remove, System.Windows.Controls.Dock.Right);
            line.Children.Add(remove);
            var size = new ComboBox { MinWidth = 120, Margin = new Thickness(8, 0, 0, 0) };
            foreach (var (value, key) in DesktopWidget.Sizes.Zip(new[] { "DockWidgetSmall", "DockWidgetMedium", "DockWidgetLarge" }))
            {
                var entry = new ComboBoxItem { Content = Loc.Get(key), Tag = value };
                size.Items.Add(entry);
                if (value == widget.Size) size.SelectedItem = entry;
            }
            size.SelectionChanged += (_, _) =>
            {
                if (size.SelectedItem is ComboBoxItem { Tag: int chosen } && chosen != widget.Size) _manager.SetDesktopWidgetSize(widget, chosen);
            };
            DockPanel.SetDock(size, System.Windows.Controls.Dock.Right);
            line.Children.Add(size);
            line.Children.Add(new TextBlock { Text = Huma.Core.Widgets.Widget.KindName(widget.Widget.Kind), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            section.Children.Add(line);
            if (DesktopPages.Names.Count > 1)
                section.Children.Add(Row("DockPages", Choices(
                    DesktopPages.Names.Select((n, i) => (n, i)).ToList(), widget.Pages,
                    chosen => _manager.SetShowOn(widget, chosen, widget.VirtualDesktops))));
            if (VirtualDesktops.List() is { Count: > 1 } desktops)
                section.Children.Add(Row("DockVirtualDesktops", Choices(
                    desktops.Select(d => (d.Name, d.Id)).ToList(), widget.VirtualDesktops,
                    chosen => _manager.SetShowOn(widget, widget.Pages, chosen))));
            _widgets.Children.Add(section);
        }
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
        section.Children.Add(Row("DockItems", ItemLists(dock)));

        var screens = DisplaySetup.Current().Monitors;
        var screenChoices = new List<(string, object?)> { (Loc.Get("DockScreenPrimary"), null) };
        for (var i = 0; i < screens.Count; i++)
            if (!screens[i].IsPrimary) screenChoices.Add((Loc.Format("DockScreenN", i + 1), screens[i].Device));
        if (dock.Monitor is { } missing && !screenChoices.Any(c => Equals(c.Item2, missing)))
            screenChoices.Add((Loc.Format("DockScreenN", "?"), missing)); // not connected now: kept
        section.Children.Add(Row("DockScreen", Combo(screenChoices, dock.Monitor, v => dock.Monitor = (string?)v, dock)));

        // What it does with a program full screen: until chosen, it follows how the dock stays.
        ComboBox? fullScreen = null;
        var following = false;
        // Only docks on an edge have a length and a position on it (one that fills it, no position).
        FrameworkElement? align = null, length = null;
        void onAnEdge()
        {
            align!.IsEnabled = !dock.Floating && !dock.FullEdge;
            length!.IsEnabled = !dock.Floating;
            foreach (var row in new[] { align, length }) row.Opacity = row.IsEnabled ? 1 : 0.4;
        }
        section.Children.Add(Row("DockEdge", Combo(new (string, object?)[]
        {
            (Loc.Get("DockEdgeBottom"), DockEdge.Bottom), (Loc.Get("DockEdgeTop"), DockEdge.Top),
            (Loc.Get("DockEdgeLeft"), DockEdge.Left), (Loc.Get("DockEdgeRight"), DockEdge.Right),
            (Loc.Get("DockFloatAcross"), "across"), (Loc.Get("DockFloatUpright"), "upright"),
        }, !dock.Floating ? dock.Edge : DockLayout.IsHorizontal(dock.Edge) ? "across" : "upright", v =>
        {
            dock.Floating = v is string;
            dock.Edge = v switch
            {
                DockEdge edge => edge,
                "across" => dock.Y < 0.5 ? DockEdge.Top : DockEdge.Bottom, // its outer side: the nearest one
                _ => dock.X < 0.5 ? DockEdge.Left : DockEdge.Right,
            };
            onAnEdge();
            onMode();
        }, dock)));

        var movable = new CheckBox { Content = Loc.Get("DockMovable"), IsChecked = dock.Movable };
        RoutedEventHandler movableChanged = (_, _) =>
        {
            dock.Movable = movable.IsChecked == true;
            _manager.Changed(dock);
        };
        movable.Checked += movableChanged;
        movable.Unchecked += movableChanged;
        var moving = new StackPanel();
        moving.Children.Add(movable);
        moving.Children.Add(new TextBlock { Text = Loc.Get("DockMovableHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        section.Children.Add(Row("DockMoving", moving));

        var places = new List<(string, object?)>
        {
            (Loc.Get("DockAlignStart"), DockAlign.Start), (Loc.Get("DockAlignCenter"), DockAlign.Center), (Loc.Get("DockAlignEnd"), DockAlign.End),
        };
        if (dock.Along is not null) places.Add((Loc.Get("DockAlignDragged"), dock.Along));
        section.Children.Add(Row("DockAlign", align = Combo(places, dock.Along is { } at ? at : dock.Align, v =>
        {
            if (v is DockAlign chosen) (dock.Align, dock.Along) = (chosen, null);
            else dock.Along = v as double?;
        }, dock)));

        var lengths = new List<(string, object?)> { (Loc.Get("DockLengthItems"), null) };
        lengths.AddRange(new[] { 25, 50, 75 }.Select(p => (Loc.Format("DockLengthPercent", p), (object?)p)));
        lengths.Add((Loc.Get("DockLengthFull"), 100));
        lengths.Add((Loc.Get("DockLengthTaskbar"), "taskbar"));
        section.Children.Add(Row("DockLength", length = Combo(lengths, dock.FullEdge ? "taskbar" : dock.LengthPercent, v =>
        {
            dock.FullEdge = v is string;
            if (!dock.FullEdge) dock.LengthPercent = v as int?;
            onAnEdge();
        }, dock)));
        onAnEdge();

        section.Children.Add(Row("DockIconSize", SizeChoice(_manager, dock)));

        section.Children.Add(Row("DockMode", Combo(new (string, object?)[]
        {
            (Loc.Get("DockModeFloat"), DockMode.Float), (Loc.Get("DockModeReserve"), DockMode.Reserve),
            (Loc.Get("DockModeAutoHide"), DockMode.AutoHide), (Loc.Get("DockModeBelow"), DockMode.Below),
        }, dock.Mode, v =>
        {
            dock.Mode = (DockMode)v!;
            onMode();
        }, dock)));

        fullScreen = Combo(new (string, object?)[]
        {
            (Loc.Get("DockFullScreenOver"), true), (Loc.Get("DockFullScreenBehind"), false),
        }, dock.StaysOverFullScreen, v =>
        {
            if (!following) dock.OverFullScreen = (bool)v!;
        }, dock);
        void onMode()
        {
            if (fullScreen is null) return;
            following = true;
            fullScreen.SelectedIndex = dock.StaysOverFullScreen ? 0 : 1;
            following = false;
            fullScreen.IsEnabled = dock.Mode != DockMode.Below; // it's behind windows anyway
            fullScreen.Opacity = fullScreen.IsEnabled ? 1 : 0.4;
        }
        onMode();
        section.Children.Add(Row("DockFullScreen", fullScreen));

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
        var beside = new CheckBox { Content = Loc.Get("DockLabelsBeside"), IsChecked = dock.LabelsBeside };
        RoutedEventHandler besideChanged = (_, _) =>
        {
            dock.LabelsBeside = beside.IsChecked == true;
            _manager.Changed(dock);
        };
        beside.Checked += besideChanged;
        beside.Unchecked += besideChanged;
        section.Children.Add(Row("DockLabelsBesideRow", beside));

        var clock = new CheckBox { Content = Loc.Get("DockClockShown"), IsChecked = DockManager.HasClock(dock) };
        RoutedEventHandler clockChanged = (_, _) => _manager.SetClock(dock, clock.IsChecked == true);
        clock.Checked += clockChanged;
        clock.Unchecked += clockChanged;
        section.Children.Add(Row("DockClock", clock));

        var running = new StackPanel();
        running.Children.Add(Combo(DockManager.RunningChoices.Select(c => (Loc.Get(c.Key), (object?)c.Which)).ToArray(), dock.RunningWindows, v => dock.RunningWindows = (DockWindows)v!, dock));
        running.Children.Add(new TextBlock { Text = Loc.Get("DockRunningHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var combine = new CheckBox { Content = Loc.Get("DockCombine"), IsChecked = dock.CombineWindows, Margin = new Thickness(0, 6, 0, 0) };
        RoutedEventHandler combineChanged = (_, _) =>
        {
            dock.CombineWindows = combine.IsChecked == true;
            _manager.Changed(dock);
        };
        combine.Checked += combineChanged;
        combine.Unchecked += combineChanged;
        running.Children.Add(combine);
        section.Children.Add(Row("DockRunning", running));

        var taskbar = new StackPanel();
        var hideTaskbar = new CheckBox { Content = Loc.Get("DockHideTaskbar"), IsChecked = dock.HideTaskbar };
        RoutedEventHandler hideTaskbarChanged = (_, _) =>
        {
            dock.HideTaskbar = hideTaskbar.IsChecked == true;
            _manager.Changed(dock);
        };
        hideTaskbar.Checked += hideTaskbarChanged;
        hideTaskbar.Unchecked += hideTaskbarChanged;
        taskbar.Children.Add(hideTaskbar);
        taskbar.Children.Add(new TextBlock { Text = Loc.Get("DockHideTaskbarHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        section.Children.Add(Row("DockTaskbar", taskbar));

        // Colors, as for gardens: a palette, or any color picked from the screen or typed.
        section.Children.Add(Row("DockBackground", ColorChoice(dock.Background, new[] { ("DockColorAuto", (string?)"auto") }, v =>
        {
            dock.Background = v ?? "auto";
            _manager.Changed(dock);
        })));
        section.Children.Add(Row("DockBorder", ColorChoice(dock.BorderColor, new[] { ("DockBorderAuto", (string?)"auto"), ("DockBorderNone", "none") }, v =>
        {
            dock.BorderColor = v ?? "auto";
            _manager.Changed(dock);
        })));
        section.Children.Add(Row("DockText", ColorChoice(dock.TextColor, new[] { ("DockTextAuto", (string?)"auto") }, v =>
        {
            dock.TextColor = v ?? "auto";
            _manager.Changed(dock);
        })));
        var tabColors = new StackPanel();
        for (var i = 0; i < dock.Tabs.Count; i++)
        {
            var index = i;
            var line = new System.Windows.Controls.DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var tabName = new TextBlock { Text = DockManager.TabName(dock, i), Width = 120, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            System.Windows.Controls.DockPanel.SetDock(tabName, System.Windows.Controls.Dock.Left);
            line.Children.Add(tabName);
            line.Children.Add(ColorChoice(dock.Tabs[i].Color, new[] { ("DockTabColorSame", (string?)null) }, v => _manager.SetTabColor(dock, index, v)));
            tabColors.Children.Add(line);
        }
        section.Children.Add(Row("DockTabColors", tabColors));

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

    /// <summary>
    /// The icon size: a slider that goes one by one, and a box with the number to type another. The
    /// dock follows while the slider moves (a few times a second at most: each change is saved).
    /// </summary>
    internal static FrameworkElement SizeChoice(DockManager manager, DockSettings dock)
    {
        var slider = new Slider
        {
            Minimum = DockSettings.MinIconSize, Maximum = DockSettings.MaxIconSize, Value = dock.IconSize, Width = 220,
            TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 4, VerticalAlignment = VerticalAlignment.Center,
        };
        var range = Loc.Format("DockIconSizeRange", DockSettings.MinIconSize, DockSettings.MaxIconSize);
        var box = new TextBox { Text = $"{dock.IconSize}", Width = 48, MaxLength = 3, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = range };
        System.Windows.Automation.AutomationProperties.SetName(slider, Loc.Get("DockIconSize"));
        System.Windows.Automation.AutomationProperties.SetName(box, $"{Loc.Get("DockIconSize")}, {range}");
        var soon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        soon.Tick += (_, _) =>
        {
            soon.Stop();
            if (manager.Config.Docks.Contains(dock)) manager.Changed(dock); // not if it was removed meanwhile
        };
        slider.ValueChanged += (_, e) =>
        {
            dock.IconSize = (int)Math.Round(e.NewValue);
            box.Text = $"{dock.IconSize}";
            if (!soon.IsEnabled) soon.Start();
        };
        void Typed()
        {
            if (int.TryParse(box.Text.Trim(), out var size)) slider.Value = Math.Clamp(size, DockSettings.MinIconSize, DockSettings.MaxIconSize);
            box.Text = $"{dock.IconSize}"; // as it was kept (not a number, or out of range)
        }
        box.LostFocus += (_, _) => Typed();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            Typed();
            box.SelectAll();
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, box } };
    }

    /// <summary>The dock's items (each tab's, if it has several), to drag into another order; and the same on the dock itself.</summary>
    private FrameworkElement ItemLists(DockSettings dock)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = Loc.Get("DockItemsHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        var lists = new StackPanel();
        panel.Children.Add(lists);
        var arrange = new Button { Content = Loc.Get("DockArrangeOnDock"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), IsEnabled = _manager.ShowsNow(dock) };
        arrange.Click += (_, _) => _manager.Arrange(dock);
        panel.Children.Add(arrange);
        string? shown = null;
        void Fill(DockSettings changed)
        {
            if (changed != dock) return;
            var tabs = string.Join("|", dock.Tabs.Select((t, i) => $"{t.GetHashCode()}{DockManager.TabName(dock, i)}"));
            if (tabs == shown) return; // each list follows its own items
            shown = tabs;
            lists.Children.Clear();
            for (var i = 0; i < dock.Tabs.Count; i++)
            {
                if (dock.Tabs.Count > 1) lists.Children.Add(new TextBlock { Text = DockManager.TabName(dock, i), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, i > 0 ? 8 : 0, 0, 2) });
                lists.Children.Add(new DockItemList(_manager, dock, dock.Tabs[i]));
            }
        }
        Fill(dock);
        panel.Loaded += (_, _) =>
        {
            _manager.DockChanged += Fill;
            Fill(dock);
        };
        panel.Unloaded += (_, _) => _manager.DockChanged -= Fill;
        return panel;
    }

    private static FrameworkElement Row(string labelKey, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var label = new TextBlock { Text = Loc.Get(labelKey), TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(WidthProperty, "Huma.LabelWidth");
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

    private static readonly object PickTag = new();

    /// <summary>
    /// A color choice: <paramref name="first"/> (automatic and the like), the palette with swatches,
    /// a color set before that isn't in it, then "Pick from the screen…" and "Enter a color…".
    /// </summary>
    private ComboBox ColorChoice(string? current, (string Key, string? Value)[] first, Action<string?> set)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        var filling = false;
        static bool Same(object? a, string? b) => !ReferenceEquals(a, PickTag) && string.Equals(a as string, b, StringComparison.OrdinalIgnoreCase);
        static FrameworkElement Swatch(string text, Color? color)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (color is { } c)
                row.Children.Add(new Border
                {
                    Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                });
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            System.Windows.Automation.AutomationProperties.SetName(row, text); // read out by screen readers
            return row;
        }
        static ComboBoxItem Item(string text, Color? color, object? tag)
        {
            var item = new ComboBoxItem { Content = Swatch(text, color), Tag = tag };
            System.Windows.Automation.AutomationProperties.SetName(item, text); // what screen readers say
            return item;
        }
        void Fill()
        {
            filling = true;
            box.Items.Clear();
            foreach (var (key, value) in first) box.Items.Add(Item(Loc.Get(key), null, value));
            foreach (var (key, value) in DockLook.Palette) box.Items.Add(Item(Loc.Get(key), DockLook.Color(value), value));
            if (!box.Items.OfType<ComboBoxItem>().Any(i => Same(i.Tag, current)) && current is not null)
                box.Items.Add(Item(current, DockLook.Color(current), current)); // picked, typed or set by hand
            box.Items.Add(Item(Loc.Get("ColorPickerMore"), null, PickTag));
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Same(i.Tag, current))
                               ?? box.Items.OfType<ComboBoxItem>().First();
            filling = false;
        }
        void Choose(string? value)
        {
            current = value;
            set(value);
            Fill();
        }
        box.SelectionChanged += (_, _) =>
        {
            if (filling || box.SelectedItem is not ComboBoxItem chosen) return;
            if (chosen.Tag == PickTag)
            {
                Fill(); // back to the color in use while choosing
                if (ColorPicker.Ask(DockLook.Color(current) is { } now ? ThemeSpec.Format(now) : null) is { } picked) Choose(picked);
            }
            else Choose(chosen.Tag as string);
        };
        Fill();
        return box;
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
