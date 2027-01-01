using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// The Magic docks page in HUMA's settings, in three tabs: the docks (what applies to all of them,
/// then one dock at a time: its settings and what's on it), widgets on the desktop, and the
/// notification area. Every change shows at once.
/// </summary>
internal sealed partial class DocksPanel : Grid
{
    public const string PageId = "magicdocks";
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private readonly DockManager _manager;
    private readonly TabControl _pages = new();

    /// <summary>The dock being edited, kept while HDE runs (the page is made again each time the settings open).</summary>
    private static string? _selected;

    /// <summary>A dock's menu asked for its settings, or the notification area's for the icons', with the page already made.</summary>
    private static event Action<string?>? Asked;

    /// <summary>The settings, on <paramref name="dock"/>'s.</summary>
    public static void Open(DockSettings dock)
    {
        _selected = dock.Id;
        _wantedPage = 0;
        HumaSettings.Open(PageId);
        Asked?.Invoke(dock.Id);
    }

    /// <summary>The settings, on the notification area's tab.</summary>
    public static void OpenTray() => OpenPage(2);

    /// <summary>The settings, on the tab of widgets on the desktop.</summary>
    public static void OpenWidgets() => OpenPage(1);

    private static void OpenPage(int page)
    {
        _wantedPage = page;
        HumaSettings.Open(PageId);
        Asked?.Invoke(null);
    }

    private static int? _wantedPage;

    public DocksPanel(DockManager manager)
    {
        _manager = manager;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        _pages.Items.Add(new TabItem { Header = Loc.Get("DockTabDocks"), Content = Scrolled(DocksTab()) });
        _pages.Items.Add(new TabItem { Header = Loc.Get("DockDesktopWidgets"), Content = Scrolled(_widgets) });
        _pages.Items.Add(new TabItem { Header = Loc.Get("DockNotificationArea"), Content = Scrolled(_tray) });
        Children.Add(_pages);
        GoToWanted();

        Loaded += (_, _) =>
        {
            _manager.DocksChanged += OnDocksChanged;
            _manager.DockChanged += OnDockChanged;
            _manager.TrayChanged += FillTray;
            Asked += OnAsked;
            OnDocksChanged();
            _trayShown = null;
            FillTray();
        };
        Unloaded += (_, _) =>
        {
            _manager.DocksChanged -= OnDocksChanged;
            _manager.DockChanged -= OnDockChanged;
            _manager.TrayChanged -= FillTray;
            Asked -= OnAsked;
        };
    }

    /// <summary>
    /// Asked for a dock with the page already made: <see cref="_selected"/> names it already (set for a
    /// page made now), so it's shown whatever was showing.
    /// </summary>
    private void OnAsked(string? dock)
    {
        GoToWanted();
        if (dock is null) return;
        _selected = dock;
        Build();
    }

    private void GoToWanted()
    {
        if (_wantedPage is { } page) _pages.SelectedIndex = page;
        _wantedPage = null;
    }

    private void OnDocksChanged()
    {
        FillDocks();
        FillWidgets();
    }

    private static ScrollViewer Scrolled(FrameworkElement content)
    {
        content.Margin = new Thickness(24, 8, 24, 20);
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
    }

    // ------------------------------------------------------------ the notification area

    private readonly StackPanel _tray = new();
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
                    Content = new TextBlock { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = 10 },
                    ToolTip = Loc.Get(tip), IsEnabled = enabled, Width = 28, MinHeight = 24, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0),
                    Visibility = place == TrayPlace.Shown ? Visibility.Visible : Visibility.Hidden,
                };
                System.Windows.Automation.AutomationProperties.SetName(arrow, Loc.Get(tip));
                arrow.Click += (_, _) => _manager.MoveTrayIcon(icon, by);
                return arrow;
            }
            buttons.Children.Add(Arrow("\uE70E", "DockTrayEarlier", at > 0, -1));
            buttons.Children.Add(Arrow("\uE70D", "DockTrayLater", at < shownCount - 1, +1));
            row.Children.Add(buttons);

            row.Children.Add(new TextBlock { Text = DockManager.TrayName(icon), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            _tray.Children.Add(row);
        }
    }

    // ------------------------------------------------------------ widgets on the desktop

    private readonly StackPanel _widgets = new();

    /// <summary>Widgets on their own on the desktop: added here, each with its size, where it shows, and a way to remove it.</summary>
    private void FillWidgets()
    {
        _widgets.Children.Clear();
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

    // ------------------------------------------------------------ pieces

    /// <summary>Which sections are open (by key), kept while HDE runs.</summary>
    private static readonly Dictionary<string, bool> Opened = new();

    private static readonly ControlTemplate FlatToggle = (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToggleButton'>" +
        "<Border Background='Transparent' Padding='0,4'><ContentPresenter /></Border></ControlTemplate>");

    /// <summary>
    /// A section that folds open and closed by its title (a click, or Space with the keyboard on it).
    /// <paramref name="big"/>: a page's section (a heading), else a group within a tab.
    /// </summary>
    private FrameworkElement Section(string key, string title, FrameworkElement content, bool big, bool openAtFirst = true)
    {
        var open = Opened.TryGetValue(key, out var was) ? was : openAtFirst;
        var chevron = new TextBlock { FontFamily = new FontFamily(IconFont), FontSize = big ? 12 : 10, Width = 18, VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (big) text.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHeading");
        var header = new ToggleButton
        {
            Template = FlatToggle, IsChecked = open, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, big ? 14 : 6, 0, 2),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { chevron, text } },
        };
        System.Windows.Automation.AutomationProperties.SetName(header, title);
        content.Margin = new Thickness(18, 0, 0, big ? 4 : 2);
        void Show()
        {
            var on = header.IsChecked == true;
            chevron.Text = on ? "\uE70D" : "\uE76C";
            content.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Opened[key] = on;
        }
        header.Checked += (_, _) => Show();
        header.Unchecked += (_, _) => Show();
        Show();
        var section = new StackPanel { Children = { header, content } };
        section.Tag = text; // its title, renamed with the dock
        return section;
    }

    private static FrameworkElement Row(string labelKey, FrameworkElement control) => LabeledRow(Loc.Get(labelKey), control);

    private static FrameworkElement LabeledRow(string label, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(WidthProperty, "Huma.LabelWidth");
        DockPanel.SetDock(text, System.Windows.Controls.Dock.Left);
        row.Children.Add(text);
        row.Children.Add(control);
        if (!string.IsNullOrEmpty(label)) System.Windows.Automation.AutomationProperties.SetName(control, label);
        return row;
    }

    /// <summary>A control with a line of explanation under it.</summary>
    private static FrameworkElement WithHint(FrameworkElement control, string hintKey) => new StackPanel
    {
        Children =
        {
            control,
            new TextBlock { Text = Loc.Get(hintKey), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) },
        },
    };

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

    /// <summary>A check box; <paramref name="set"/> when ticked or not (by the mouse, the keyboard or accessibility tools).</summary>
    private static CheckBox Check(string key, bool on, Action<bool> set)
    {
        var box = new CheckBox { Content = Loc.Get(key), IsChecked = on };
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
        return box;
    }

    private static readonly object PickTag = new();

    /// <summary>
    /// A color choice: <paramref name="first"/> (automatic and the like), the palette with swatches,
    /// a color set before that isn't in it, then "Pick from the screen…" and "Enter a color…".
    /// </summary>
    private static ComboBox ColorChoice(string? current, (string Key, string? Value)[] first, Action<string?> set)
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

    /// <summary>A list of choices; <paramref name="set"/> with the value of the one chosen.</summary>
    private static ComboBox Combo(IEnumerable<(string Text, object? Value)> choices, object? current, Action<object?> set)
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
            if (box.SelectedItem is ComboBoxItem chosen) set(chosen.Tag);
        };
        return box;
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
}
