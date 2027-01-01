using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Huma.Core.Widgets;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// The Docks tab: what applies to every dock (with a picture of the screens and where the docks
/// are), a card per dock to choose the one to edit, its settings in tabs (where it goes, how it
/// behaves, how it looks), and what's on it.
/// </summary>
internal sealed partial class DocksPanel
{
    private readonly StackPanel _docks = new();
    private readonly WrapPanel _cards = new() { Margin = new Thickness(0, 18, 0, 0) };
    private readonly ContentControl _options = new();
    private readonly ContentControl _editor = new();
    private ContentControl _editorSettings = new();
    private DockScreenMap? _map;
    /// <summary>The docks there were: one that appears is the one just added, and gets edited.</summary>
    private HashSet<string> _known = new();
    /// <summary>What the chosen dock's settings showed when made (<see cref="Key"/>): made again when it changes elsewhere.</summary>
    private string? _builtKey;
    /// <summary>A change made here is going on: what shows is right already.</summary>
    private bool _quiet;
    private bool _refreshSoon;
    /// <summary>The tab of the dock's settings open (kept while HDE runs).</summary>
    private static int _optionsTab;

    private DockSettings? Selected => _manager.Config.Docks.FirstOrDefault(d => d.Id == _selected);

    private FrameworkElement DocksTab()
    {
        _docks.Children.Add(new TextBlock { Text = Loc.Get("DocksHint"), Style = (Style)FindResource("Hint") });

        var common = new StackPanel();
        _map = new DockScreenMap(_manager, Select, () => _selected);
        common.Children.Add(_map);
        common.Children.Add(new TextBlock { Text = Loc.Get("DockMapHint"), Style = (Style)FindResource("Hint") });
        var reports = Check("DockAppReports", _manager.Config.AppReports, on => _manager.SetAppReports(on));
        reports.Margin = new Thickness(0, 8, 0, 0);
        common.Children.Add(WithHint(reports, "DockAppReportsHint"));
        _docks.Children.Add(Section("docks.common", Loc.Get("DockCommon"), common, big: true));

        _docks.Children.Add(_cards);
        _docks.Children.Add(_options);
        _docks.Children.Add(_editor);
        return _docks;
    }

    /// <summary>Docks added or removed: the cards again, and the chosen dock (the new one, if one was just added).</summary>
    private void FillDocks()
    {
        var docks = _manager.Config.Docks;
        var ids = docks.Select(d => d.Id).ToHashSet();
        var added = ids.Except(_known).ToList();
        if (_known.Count > 0 && added.Count == 1) _selected = added[0];
        _known = ids;
        if (_selected is null || !ids.Contains(_selected)) _selected = docks.FirstOrDefault()?.Id;
        Build();
    }

    private void Select(string id)
    {
        if (_selected == id) return;
        _selected = id;
        Dispatcher.InvokeAsync(Build); // not while the card clicked is being handled: it's made again
    }

    /// <summary>The cards, the chosen dock's settings and what's on it, and the picture.</summary>
    private void Build()
    {
        FillCards();
        if (Selected is { } dock)
        {
            _options.Content = Options(dock);
            _editor.Content = Editor(dock);
            _builtKey = Key(dock);
        }
        else
        {
            _options.Content = new TextBlock { Text = Loc.Get("DockNone"), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 4, 0, 0) };
            _editor.Content = null;
            _builtKey = null;
        }
        _map?.Refresh();
    }

    /// <summary>The chosen dock's settings made again (rows shown or hidden), keeping the list of its items as it is.</summary>
    private void Refresh()
    {
        if (Selected is not { } dock) return;
        FillCards();
        _options.Content = Options(dock);
        _editorSettings.Content = EditorSettings(dock);
        _builtKey = Key(dock);
    }

    private void RefreshSoon()
    {
        if (_refreshSoon) return;
        _refreshSoon = true;
        Dispatcher.InvokeAsync(() =>
        {
            _refreshSoon = false;
            Refresh();
        }, DispatcherPriority.Background);
    }

    /// <summary>A dock changed: here, or on the dock itself (dragged, or its menu).</summary>
    private void OnDockChanged(DockSettings dock)
    {
        _map?.RefreshSoon();
        if (_quiet || dock.Id != _selected) return;
        if (Key(dock) != _builtKey) RefreshSoon();
    }

    /// <summary>What the dock's settings show (not its icon size, followed as the slider moves, nor its name, typed here).</summary>
    private static string Key(DockSettings d) => string.Join("|",
        d.Monitor, d.Edge, d.Floating, d.Along, d.Align, d.FullEdge, d.LengthPercent, d.Movable, d.Mode, d.StaysOverFullScreen,
        d.ZoomPercent, d.ShowLabels, d.LabelsBeside, d.HideTaskbar, d.Background, d.BorderColor, d.TextColor, d.OpacityPercent, d.Corners,
        d.Tabs.Count, string.Join(",", d.Tabs.Select(t => t.Color)), d.Pages is null ? "" : string.Join(",", d.Pages),
        d.VirtualDesktops is null ? "" : string.Join(",", d.VirtualDesktops), d.RunningWindows, d.CombineWindows, DockManager.HasClock(d));

    /// <summary>A change made here: saved and shown on the dock; <paramref name="rebuild"/>: rows appear or go with it.</summary>
    private void Apply(DockSettings dock, bool rebuild = false)
    {
        if (rebuild)
        {
            _manager.Changed(dock);
            RefreshSoon();
        }
        else Quietly(dock, () => _manager.Changed(dock));
    }

    /// <summary><paramref name="change"/> made here, with nothing to make again for it.</summary>
    private void Quietly(DockSettings dock, Action change)
    {
        _quiet = true;
        try { change(); }
        finally { _quiet = false; }
        _builtKey = Key(dock);
        _map?.RefreshSoon();
    }

    // ------------------------------------------------------------ the cards

    private void FillCards()
    {
        var focused = _cards.IsKeyboardFocusWithin;
        _cards.Children.Clear();
        ToggleButton? chosen = null;
        foreach (var dock in _manager.Config.Docks)
        {
            var where = Where(dock);
            var card = new ToggleButton
            {
                IsChecked = dock.Id == _selected, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 8, 14, 8), MinWidth = 140,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = dock.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 },
                        new TextBlock { Text = where, Opacity = 0.75 },
                    },
                },
            };
            System.Windows.Automation.AutomationProperties.SetName(card, $"{dock.Name}, {where}");
            var id = dock.Id;
            // Checked rather than Click: screen readers and other accessibility tools toggle it without a click.
            card.Checked += (_, _) => Select(id);
            card.Unchecked += (_, _) =>
            {
                if (_selected == id) card.IsChecked = true; // a click on the chosen one keeps it chosen
            };
            if (dock.Id == _selected) chosen = card;
            _cards.Children.Add(card);
        }
        var add = new Button { Content = "+  " + Loc.Get("DockAdd"), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Stretch };
        add.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = add, Placement = PlacementMode.Bottom };
            DockPlaces.Fill(menu, _manager);
            menu.Items.Add(new Separator());
            var deskbar = new MenuItem { Header = Loc.Get("DockAddDeskbar"), ToolTip = Loc.Get("DockAddDeskbarTip") };
            deskbar.Click += (_, _) => _manager.AddDeskbar();
            menu.Items.Add(deskbar);
            menu.IsOpen = true;
        };
        _cards.Children.Add(add);
        if (focused) (chosen as UIElement ?? add).Focus(); // the keyboard stays where it was
    }

    /// <summary>Where a dock is, in a few words: "Bottom · Main screen".</summary>
    private static string Where(DockSettings dock)
    {
        var place = dock.Floating ? Loc.Get("DockCardFloating") : Loc.Get(dock.Edge switch
        {
            DockEdge.Top => "DockEdgeTop", DockEdge.Left => "DockEdgeLeft", DockEdge.Right => "DockEdgeRight", _ => "DockEdgeBottom",
        });
        return $"{place} · {ScreenName(dock.Monitor)}";
    }

    private static string ScreenName(string? device)
    {
        if (device is null) return Loc.Get("DockScreenPrimary");
        var screens = DisplaySetup.Current().Monitors;
        var index = screens.ToList().FindIndex(s => string.Equals(s.Device, device, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? DockPlaces.ScreenName(screens[index], index + 1) : Loc.Format("DockScreenN", "?");
    }

    // ------------------------------------------------------------ the dock's settings

    private FrameworkElement Options(DockSettings dock)
    {
        var body = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
        var remove = new Button { Content = Loc.Get("DockRemove"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(Window.GetWindow(this)!, Loc.Format("DockConfirmRemove", dock.Name), Loc.Get("DocksHeading"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                _manager.RemoveDock(dock);
        };
        DockPanel.SetDock(remove, System.Windows.Controls.Dock.Right);
        top.Children.Add(remove);
        var name = new TextBox { Text = dock.Name, Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
        top.Children.Add(Row("DockName", name));
        body.Children.Add(top);
        if (!_manager.ShowsNow(dock))
            body.Children.Add(new TextBlock { Text = Loc.Get("DockHiddenNow"), Style = (Style)FindResource("Hint") });

        var tabs = new TabControl { Margin = new Thickness(0, 6, 0, 0) };
        tabs.Items.Add(new TabItem { Header = Loc.Get("DockTabPlace"), Content = InTab(PlaceTab(dock)) });
        tabs.Items.Add(new TabItem { Header = Loc.Get("DockTabBehavior"), Content = InTab(BehaviorTab(dock)) });
        tabs.Items.Add(new TabItem { Header = Loc.Get("DockTabLook"), Content = InTab(LookTab(dock)) });
        tabs.SelectedIndex = Math.Clamp(_optionsTab, 0, tabs.Items.Count - 1);
        tabs.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, tabs)) _optionsTab = tabs.SelectedIndex; // not a list inside it
        };
        body.Children.Add(tabs);
        var section = Section("docks.options", Loc.Format("DockOptionsOf", dock.Name), body, big: true);

        // The name as it's typed: on the card and the titles at once, saved a moment after.
        var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        void Rename()
        {
            soon.Stop();
            var typed = name.Text.Trim();
            if (typed.Length == 0 || typed == dock.Name || !_manager.Config.Docks.Contains(dock)) return;
            dock.Name = typed;
            Apply(dock);
            FillCards();
            if (section.Tag is TextBlock options) options.Text = Loc.Format("DockOptionsOf", dock.Name);
            if (_editor.Content is FrameworkElement { Tag: TextBlock editor }) editor.Text = Loc.Format("DockEditorOf", dock.Name);
        }
        soon.Tick += (_, _) => Rename();
        name.TextChanged += (_, _) =>
        {
            soon.Stop();
            soon.Start();
        };
        name.LostFocus += (_, _) =>
        {
            Rename();
            name.Text = dock.Name; // not left empty
        };
        return section;
    }

    private static FrameworkElement InTab(FrameworkElement content)
    {
        content.Margin = new Thickness(4, 8, 0, 4);
        return content;
    }

    /// <summary>Where it goes: the screen, the edge (or floating), where along it, how long; and whether it can be dragged.</summary>
    private FrameworkElement PlaceTab(DockSettings dock)
    {
        var where = new StackPanel();
        var screens = DisplaySetup.Current().Monitors;
        var screenChoices = new List<(string, object?)> { (Loc.Get("DockScreenPrimary"), null) };
        for (var i = 0; i < screens.Count; i++)
            if (!screens[i].IsPrimary) screenChoices.Add((DockPlaces.ScreenName(screens[i], i + 1), screens[i].Device));
        if (dock.Monitor is { } missing && !screenChoices.Any(c => Equals(c.Item2, missing)))
            screenChoices.Add((Loc.Format("DockScreenN", "?"), missing)); // not connected now: kept
        where.Children.Add(Row("DockScreen", Combo(screenChoices, dock.Monitor, v =>
        {
            dock.Monitor = (string?)v;
            Apply(dock, rebuild: true); // its card says where it is
        })));

        where.Children.Add(Row("DockEdgeRow", Combo(new (string, object?)[]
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
            Apply(dock, rebuild: true);
        })));

        // Only docks on an edge have a length and a position on it (one that fills it, no position).
        if (!dock.Floating && !dock.FullEdge)
        {
            var places = new List<(string, object?)>
            {
                (Loc.Get("DockAlignStart"), DockAlign.Start), (Loc.Get("DockAlignCenter"), DockAlign.Center), (Loc.Get("DockAlignEnd"), DockAlign.End),
            };
            if (dock.Along is not null) places.Add((Loc.Get("DockAlignDragged"), dock.Along));
            where.Children.Add(Row("DockAlign", Combo(places, dock.Along is { } at ? at : dock.Align, v =>
            {
                if (v is DockAlign chosen) (dock.Align, dock.Along) = (chosen, null);
                else dock.Along = v as double?;
                Apply(dock);
            })));
        }
        if (!dock.Floating)
        {
            var lengths = new List<(string, object?)> { (Loc.Get("DockLengthItems"), null) };
            lengths.AddRange(new[] { 25, 50, 75 }.Select(p => (Loc.Format("DockLengthPercent", p), (object?)p)));
            lengths.Add((Loc.Get("DockLengthFull"), 100));
            lengths.Add((Loc.Get("DockLengthTaskbar"), "taskbar"));
            where.Children.Add(Row("DockLength", Combo(lengths, dock.FullEdge ? "taskbar" : dock.LengthPercent, v =>
            {
                dock.FullEdge = v is string;
                if (!dock.FullEdge) dock.LengthPercent = v as int?;
                Apply(dock, rebuild: true); // the position goes with a dock filling the edge
            })));
        }

        var moving = WithHint(Check("DockMovable", dock.Movable, on =>
        {
            dock.Movable = on;
            Apply(dock);
        }), "DockMovableHint");

        return new StackPanel
        {
            Children =
            {
                Section("dock.place.where", Loc.Get("DockGroupWhere"), where, big: false),
                Section("dock.place.moving", Loc.Get("DockMoving"), moving, big: false),
            },
        };
    }

    /// <summary>How it behaves: with windows and full-screen programs, Windows' taskbar, and where it shows.</summary>
    private FrameworkElement BehaviorTab(DockSettings dock)
    {
        var windows = new StackPanel();
        windows.Children.Add(Row("DockMode", Combo(new (string, object?)[]
        {
            (Loc.Get("DockModeFloat"), DockMode.Float), (Loc.Get("DockModeReserve"), DockMode.Reserve),
            (Loc.Get("DockModeAutoHide"), DockMode.AutoHide), (Loc.Get("DockModeBelow"), DockMode.Below),
        }, dock.Mode, v =>
        {
            dock.Mode = (DockMode)v!;
            Apply(dock, rebuild: true); // below windows, a full-screen program doesn't matter
        })));
        if (dock.Mode != DockMode.Below)
            windows.Children.Add(Row("DockFullScreen", Combo(new (string, object?)[]
            {
                (Loc.Get("DockFullScreenOver"), true), (Loc.Get("DockFullScreenBehind"), false),
            }, dock.StaysOverFullScreen, v =>
            {
                dock.OverFullScreen = (bool)v!;
                Apply(dock);
            })));

        var taskbar = WithHint(Check("DockHideTaskbar", dock.HideTaskbar, on =>
        {
            dock.HideTaskbar = on;
            Apply(dock);
        }), "DockHideTaskbarHint");

        var panel = new StackPanel
        {
            Children =
            {
                Section("dock.behavior.windows", Loc.Get("DockGroupWindows"), windows, big: false),
                Section("dock.behavior.taskbar", Loc.Get("DockTaskbar"), taskbar, big: false),
            },
        };

        // Like gardens: only on some desktop pages, or some virtual desktops (only when there's a choice).
        var shows = new StackPanel();
        if (DesktopPages.Names.Count > 1)
            shows.Children.Add(Row("DockPages", Choices(
                DesktopPages.Names.Select((n, i) => (n, i)).ToList(), dock.Pages,
                chosen => Quietly(dock, () => _manager.SetShowOn(dock, chosen, dock.VirtualDesktops)))));
        if (VirtualDesktops.List() is { Count: > 1 } desktops)
            shows.Children.Add(Row("DockVirtualDesktops", Choices(
                desktops.Select(d => (d.Name, d.Id)).ToList(), dock.VirtualDesktops,
                chosen => Quietly(dock, () => _manager.SetShowOn(dock, dock.Pages, chosen)))));
        if (shows.Children.Count > 0) panel.Children.Add(Section("dock.behavior.shows", Loc.Get("DockGroupShows"), shows, big: false));
        return panel;
    }

    /// <summary>How it looks: sizes and names, colors, shape.</summary>
    private FrameworkElement LookTab(DockSettings dock)
    {
        var size = new StackPanel();
        size.Children.Add(Row("DockIconSize", SizeChoice(_manager, dock)));
        size.Children.Add(Row("DockZoom", Combo(new (string, object?)[]
        {
            (Loc.Get("DockZoomOff"), 100), ("125 %", 125), ("150 %", 150), ("200 %", 200),
        }, dock.ZoomPercent, v =>
        {
            dock.ZoomPercent = (int)v!;
            Apply(dock);
        })));
        size.Children.Add(Row("DockLabels", Check("DockShowLabels", dock.ShowLabels, on =>
        {
            dock.ShowLabels = on;
            Apply(dock);
        })));
        if (!DockLayout.IsHorizontal(dock.Edge)) // names beside the icons: a dock upright, a row each
            size.Children.Add(Row("DockLabelsBesideRow", Check("DockLabelsBeside", dock.LabelsBeside, on =>
            {
                dock.LabelsBeside = on;
                Apply(dock);
            })));

        // Colors, as for gardens: a palette, or any color picked from the screen or typed.
        var colors = new StackPanel();
        colors.Children.Add(Row("DockBackground", ColorChoice(dock.Background, new[] { ("DockColorAuto", (string?)"auto") }, v =>
        {
            dock.Background = v ?? "auto";
            Apply(dock);
        })));
        colors.Children.Add(Row("DockBorder", ColorChoice(dock.BorderColor, new[] { ("DockBorderAuto", (string?)"auto"), ("DockBorderNone", "none") }, v =>
        {
            dock.BorderColor = v ?? "auto";
            Apply(dock);
        })));
        colors.Children.Add(Row("DockText", ColorChoice(dock.TextColor, new[] { ("DockTextAuto", (string?)"auto") }, v =>
        {
            dock.TextColor = v ?? "auto";
            Apply(dock);
        })));
        if (dock.Tabs.Count > 1)
        {
            var tabColors = new StackPanel();
            for (var i = 0; i < dock.Tabs.Count; i++)
            {
                var index = i;
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var tabName = new TextBlock { Text = DockManager.TabName(dock, i), Width = 120, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                DockPanel.SetDock(tabName, System.Windows.Controls.Dock.Left);
                line.Children.Add(tabName);
                line.Children.Add(ColorChoice(dock.Tabs[i].Color, new[] { ("DockTabColorSame", (string?)null) },
                    v => Quietly(dock, () => _manager.SetTabColor(dock, index, v))));
                tabColors.Children.Add(line);
            }
            colors.Children.Add(Row("DockTabColors", tabColors));
        }

        var shape = new StackPanel();
        shape.Children.Add(Row("DockOpacity", Combo(new[] { 100, 90, 75, 50, 25 }.Select(p => ($"{p} %", (object?)p)), dock.OpacityPercent, v =>
        {
            dock.OpacityPercent = (int)v!;
            Apply(dock);
        })));
        shape.Children.Add(Row("DockCorners", Combo(new (string, object?)[]
        {
            (Loc.Get("DockCornersSquare"), 0), (Loc.Get("DockCornersSoft"), 4), (Loc.Get("DockCornersRound"), 10), (Loc.Get("DockCornersPill"), 999),
        }, dock.Corners, v =>
        {
            dock.Corners = (int)v!;
            Apply(dock);
        })));

        return new StackPanel
        {
            Children =
            {
                Section("dock.look.size", Loc.Get("DockGroupSize"), size, big: false),
                Section("dock.look.colors", Loc.Get("DockGroupColors"), colors, big: false),
                Section("dock.look.shape", Loc.Get("DockGroupShape"), shape, big: false),
            },
        };
    }

    // ------------------------------------------------------------ what's on the dock

    private FrameworkElement Editor(DockSettings dock)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = Loc.Get("DockItemsHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        body.Children.Add(ItemLists(dock));

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
        var add = new Button
        {
            Margin = new Thickness(0, 0, 8, 4),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = Loc.Get("DockAddTo") },
                    new TextBlock { Text = "\uE70D", FontFamily = new System.Windows.Media.FontFamily(IconFont), FontSize = 10, Margin = new Thickness(8, 1, 0, 0) },
                },
            },
        };
        System.Windows.Automation.AutomationProperties.SetName(add, Loc.Get("DockAddTo"));
        add.Click += (_, _) => AddMenu(dock, add).IsOpen = true;
        var tab = new Button { Content = Loc.Get("DockNewTab"), Margin = new Thickness(0, 0, 8, 4) };
        tab.Click += (_, _) => _manager.AddTab(dock);
        var arrange = new Button { Content = Loc.Get("DockArrangeOnDock"), Margin = new Thickness(0, 0, 8, 4), IsEnabled = _manager.ShowsNow(dock) };
        arrange.Click += (_, _) => _manager.Arrange(dock);
        buttons.Children.Add(add);
        buttons.Children.Add(tab);
        buttons.Children.Add(arrange);
        body.Children.Add(buttons);

        _editorSettings = new ContentControl { Content = EditorSettings(dock) };
        body.Children.Add(_editorSettings);
        return Section("docks.editor", Loc.Format("DockEditorOf", dock.Name), body, big: true);
    }

    /// <summary>The open windows it shows, and its clock.</summary>
    private FrameworkElement EditorSettings(DockSettings dock)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var running = new StackPanel();
        running.Children.Add(WithHint(Combo(DockManager.RunningChoices.Select(c => (Loc.Get(c.Key), (object?)c.Which)).ToArray(), dock.RunningWindows, v =>
        {
            dock.RunningWindows = (DockWindows)v!;
            Apply(dock, rebuild: true); // one button per app only matters with some
        }), "DockRunningHint"));
        if (dock.RunningWindows != DockWindows.None)
        {
            var combine = Check("DockCombine", dock.CombineWindows, on =>
            {
                dock.CombineWindows = on;
                Apply(dock);
            });
            combine.Margin = new Thickness(0, 6, 0, 0);
            running.Children.Add(combine);
        }
        panel.Children.Add(Row("DockRunning", running));
        panel.Children.Add(Row("DockClock", Check("DockClockShown", DockManager.HasClock(dock), on => Quietly(dock, () => _manager.SetClock(dock, on)))));
        return panel;
    }

    /// <summary>The dock's items (each tab's, if it has several), to drag into another order.</summary>
    private FrameworkElement ItemLists(DockSettings dock)
    {
        var lists = new StackPanel();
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
        lists.Loaded += (_, _) =>
        {
            _manager.DockChanged += Fill;
            Fill(dock);
        };
        lists.Unloaded += (_, _) => _manager.DockChanged -= Fill;
        return lists;
    }

    /// <summary>What can go on the dock: programs and files, an action, a separator, the start button, taskbar buttons, widgets.</summary>
    private ContextMenu AddMenu(DockSettings dock, FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        void Add(ItemsControl into, string key, Action click)
        {
            var entry = new MenuItem { Header = Loc.Get(key) };
            entry.Click += (_, _) => click();
            into.Items.Add(entry);
        }
        Add(menu, "DockMenuAdd", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, DereferenceLinks = false, Title = Loc.Get("DockMenuAdd") };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) _manager.AddItems(dock, dialog.FileNames);
        });
        Add(menu, "DockMenuAddAction", () =>
        {
            if (ActionEditor.Edit() is { } action) _manager.AddAction(dock, action);
        });
        Add(menu, "DockAddSeparator", () => _manager.AddSeparator(dock));
        if (!dock.Items.Any(i => i.Kind == DockItemKind.Start)) Add(menu, "DockAddStart", () => _manager.AddStart(dock));
        var missing = DockManager.TaskbarButtons.Select(b => (Kind: b.Kind, Name: b.Name))
            .Append((Kind: DockItemKind.NotificationArea, Name: "DockNotificationArea"))
            .Where(b => !dock.Items.Any(i => i.Kind == b.Kind)).ToList();
        if (missing.Count > 0)
        {
            var buttons = new MenuItem { Header = Loc.Get("DockAddTaskbarButton") };
            foreach (var button in missing) Add(buttons, button.Name, () => _manager.AddTaskbarButton(dock, button.Kind));
            menu.Items.Add(buttons);
        }
        var widgets = new MenuItem { Header = Loc.Get("DockAddWidget") };
        foreach (var kind in Widget.Kinds)
        {
            var entry = new MenuItem { Header = Widget.KindName(kind) };
            entry.Click += (_, _) => _manager.AddWidget(dock, kind);
            widgets.Items.Add(entry);
        }
        menu.Items.Add(widgets);
        return menu;
    }
}
