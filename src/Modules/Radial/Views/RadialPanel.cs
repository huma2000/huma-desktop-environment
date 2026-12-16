using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Radial.Models;
using Radial.Services;

namespace Radial.Views;

/// <summary>
/// The radial menu's page in HUMA's settings: what opens it, how it looks, and its menus (one for
/// every program, and one for particular programs), edited as a tree: drag files in, drag slices to
/// move them, or use the buttons.
/// </summary>
internal sealed class RadialPanel : ScrollViewer
{
    public const string PageId = "radial";
    private const string ItemFormat = "HUMA.RadialItem";
    private const long MaxMenuFile = 4 * 1024 * 1024;

    private readonly RadialController _menu;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };
    private readonly ComboBox _menus = new() { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TreeView _tree = new() { Height = 280, AllowDrop = true, Margin = new Thickness(0, 6, 0, 6) };
    private readonly TextBlock _center = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly Button _programs, _delete;
    private Point _dragStart;
    private RadialItem? _dragItem;

    public RadialPanel(RadialController menu)
    {
        _menu = menu;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        var s = menu.Settings;

        Heading("RadialHeading");
        Hint("RadialHint");
        var tryIt = new Button { Content = Loc.Get("RadialTry"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 10) };
        tryIt.Click += (_, _) => _menu.OpenAtPointer();
        _panel.Children.Add(tryIt);

        _panel.Children.Add(Row("RadialButtonLabel", Choice(new[]
        {
            (Loc.Get("RadialButtonNone"), (object)RadialButton.None), (Loc.Get("RadialButtonMiddle"), RadialButton.Middle),
            (Loc.Get("RadialButtonX1"), RadialButton.X1), (Loc.Get("RadialButtonX2"), RadialButton.X2), (Loc.Get("RadialButtonRight"), RadialButton.Right),
        }, s.Button, v => s.Button = (RadialButton)v!)));
        Hint("RadialButtonHint");
        _panel.Children.Add(Row("RadialHoldLabel", Slider(s.HoldMilliseconds, 80, 800, 20, "ms", v => s.HoldMilliseconds = (int)v)));
        var keys = Choice(RadialSettings.KeyChoices.Select(k => (k, (object)k)).ToArray(), s.ClickKeys, v => s.ClickKeys = (string)v!);
        keys.MinWidth = 120;
        var clickButton = Choice(new[]
        {
            (Loc.Get("RadialButtonNone"), (object)RadialClick.None), (Loc.Get("RadialClickLeft"), RadialClick.Left), (Loc.Get("RadialClickRight"), RadialClick.Right),
            (Loc.Get("RadialClickMiddle"), RadialClick.Middle), (Loc.Get("RadialButtonX1"), RadialClick.X1), (Loc.Get("RadialButtonX2"), RadialClick.X2),
        }, s.ClickButton, v => s.ClickButton = (RadialClick)v!);
        clickButton.Margin = new Thickness(8, 0, 0, 0);
        _panel.Children.Add(Row("RadialClickLabel", new StackPanel { Orientation = Orientation.Horizontal, Children = { keys, new TextBlock { Text = "+", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, clickButton } }));
        Hint("RadialClickHint");
        _panel.Children.Add(Row("RadialGestureLabel", Choice(new[]
        {
            (Loc.Get("RadialButtonNone"), (object)RadialGesture.None), (Loc.Get("RadialGestureCircle"), RadialGesture.Circle),
            (Loc.Get("RadialGestureShake"), RadialGesture.Shake),
        }, s.Gesture, v => s.Gesture = (RadialGesture)v!)));
        Hint("RadialGestureHint");
        Check("RadialPenTouch", s.PenTouch, on => s.PenTouch = on);
        Hint("RadialPenTouchHint");
        _panel.Children.Add(Row("RadialPadLabel", Choice(new[]
        {
            (Loc.Get("RadialButtonNone"), (object)RadialPadButton.None), (Loc.Get("RadialPadView"), RadialPadButton.View),
            (Loc.Get("RadialPadLeftStick"), RadialPadButton.LeftStick), (Loc.Get("RadialPadRightStick"), RadialPadButton.RightStick),
            ("Y", RadialPadButton.Y),
        }, s.Gamepad, v => s.Gamepad = (RadialPadButton)v!)));
        Hint("RadialPadHint");
        _panel.Children.Add(Row("RadialHotkeyLabel", HotkeyBox()));
        _panel.Children.Add(_hotkeyNote);
        ShowHotkeyNote();
        Hint("RadialAdminHint");

        Heading("RadialLooksHeading");
        _panel.Children.Add(Row("RadialSizeLabel", Slider(s.Size, RadialSettings.MinSize, RadialSettings.MaxSize, 10, "", v => s.Size = (int)v)));
        _panel.Children.Add(Row("RadialRingsLabel", Slider(s.Rings, 1, 4, 1, "", v => s.Rings = (int)v)));
        Hint("RadialRingsHint");
        _panel.Children.Add(Row("RadialIconLabel", Slider(s.IconSize, 16, 48, 2, "", v => s.IconSize = (int)v)));
        _panel.Children.Add(Row("RadialOpacityLabel", Slider(s.Opacity, 40, 100, 2, "%", v => s.Opacity = (int)v)));
        Check("RadialLabels", s.Labels, on => s.Labels = on);
        Check("RadialBlur", s.Blur, on => s.Blur = on);
        Hint("RadialBlurHint");

        Heading("RadialMenusHeading");
        Hint("RadialMenusHint");
        var add = SmallButton("RadialMenuAdd", AddMenu);
        _programs = SmallButton("RadialMenuPrograms", EditPrograms);
        _delete = SmallButton("RadialMenuDelete", DeleteMenu);
        _panel.Children.Add(Row("RadialMenuLabel", _menus));
        add.Margin = new Thickness(0, 0, 0, 4);
        _panel.Children.Add(new WrapPanel { Children = { add, _programs, _delete } });
        _menus.SelectionChanged += (_, _) => ShowMenu();

        _tree.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        _tree.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        _tree.SetResourceReference(BorderBrushProperty, "Huma.InputBorder");
        _tree.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragStart = e.GetPosition(_tree);
            _dragItem = ItemAt(e.OriginalSource);
        };
        _tree.PreviewMouseMove += OnDragMove;
        _tree.DragOver += OnDragOver;
        _tree.Drop += OnDrop;
        _tree.MouseDoubleClick += (_, e) =>
        {
            if (ItemAt(e.OriginalSource) is { Kind: RadialItemKind.Action } item)
            {
                e.Handled = true;
                Edit(item);
            }
        };
        _panel.Children.Add(_tree);

        var builtIn = SmallButton("RadialAddBuiltIn", () => { });
        builtIn.Click += (_, _) => BuiltInMenu(builtIn).IsOpen = true;
        _panel.Children.Add(new WrapPanel
        {
            Children =
            {
                SmallButton("RadialAddAction", AddAction, first: true), SmallButton("RadialAddMenu", AddSubmenu), builtIn,
                SmallButton("RadialEdit", () => { if (Selected is { } i) Edit(i); }), SmallButton("RadialRemove", Remove),
                SmallButton("RadialUp", () => Move(-1)), SmallButton("RadialDown", () => Move(1)),
            },
        });
        Hint("RadialDragHint");
        var centerEdit = SmallButton("RadialCenterEdit", EditCenter, first: true);
        var centerReset = SmallButton("RadialCenterReset", () =>
        {
            CurrentMenu.Center = null;
            Changed();
        });
        _panel.Children.Add(Row("RadialCenterLabel", new StackPanel { Orientation = Orientation.Horizontal, Children = { _center, centerEdit, centerReset } }));

        Heading("RadialMoreHeading");
        Check("RadialClipboardRing", s.ClipboardRing, on => s.ClipboardRing = on);
        Hint("RadialClipboardHint");
        _panel.Children.Add(new WrapPanel
        {
            Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                SmallButton("RadialForget", () =>
                {
                    _menu.Settings.Uses.Clear();
                    _menu.Apply();
                }, first: true),
                SmallButton("RadialImport", Import), SmallButton("RadialExport", Export),
            },
        });

        FillMenus(0);
    }

    // ------------------------------------------------------------ the menus

    private RadialMenu CurrentMenu => _menus.SelectedItem is ComboBoxItem { Tag: RadialMenu m } ? m : _menu.Settings.MenuFor(null);

    private static string MenuName(RadialMenu menu) =>
        menu.Programs.Count == 0 ? Loc.Get("RadialMenuAll") : string.IsNullOrWhiteSpace(menu.Name) ? string.Join(", ", menu.Programs) : menu.Name;

    private void FillMenus(int select)
    {
        _menus.Items.Clear();
        foreach (var menu in _menu.Settings.Menus) _menus.Items.Add(new ComboBoxItem { Content = MenuName(menu), Tag = menu });
        _menus.SelectedIndex = Math.Clamp(select, 0, _menus.Items.Count - 1);
    }

    private void ShowMenu()
    {
        var menu = CurrentMenu;
        _programs.IsEnabled = _delete.IsEnabled = menu.Programs.Count > 0;
        _center.Text = menu.Center is { } center ? HumaActions.Describe(center) : Loc.Get("RadialCenterClose");
        FillTree(null);
    }

    private void AddMenu()
    {
        if (Programs("") is not { Count: > 0 } programs) return;
        _menu.Settings.Menus.Add(new RadialMenu { Programs = programs, Items = Defaults.Menu().Items });
        _menu.Apply();
        FillMenus(_menu.Settings.Menus.Count - 1);
    }

    private void EditPrograms()
    {
        var menu = CurrentMenu;
        if (menu.Programs.Count == 0 || Programs(string.Join(", ", menu.Programs)) is not { Count: > 0 } programs) return;
        menu.Programs = programs;
        _menu.Apply();
        FillMenus(_menus.SelectedIndex);
    }

    /// <summary>Asks for program file names ("notepad.exe, wordpad.exe"); null: cancelled.</summary>
    private static List<string>? Programs(string initial)
    {
        var text = InputDialog.Prompt(Loc.Get("RadialMenuPrograms"), Loc.Get("RadialProgramsPrompt"), initial);
        if (text is null) return null;
        return text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Path.GetFileName(p))
            .Select(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p : p + ".exe")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void DeleteMenu()
    {
        var menu = CurrentMenu;
        if (menu.Programs.Count == 0 || !ConfirmDialog.Ask(Loc.Get("RadialMenuDelete"), Loc.Format("RadialMenuDeleteConfirm", MenuName(menu)))) return;
        _menu.Settings.Menus.Remove(menu);
        _menu.Apply();
        FillMenus(0);
    }

    private void EditCenter()
    {
        if (ActionEditor.Edit(CurrentMenu.Center) is not { } action) return;
        CurrentMenu.Center = action;
        Changed();
    }

    // ------------------------------------------------------------ the slices

    private RadialItem? Selected => _tree.SelectedItem is TreeViewItem { Tag: RadialItem item } ? item : null;

    private void FillTree(RadialItem? select)
    {
        _tree.Items.Clear();
        foreach (var item in CurrentMenu.Items) _tree.Items.Add(Node(item, select));
    }

    private TreeViewItem Node(RadialItem item, RadialItem? select)
    {
        var slice = new SliceMaker(_menu.Settings, () => null).Make(item);
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = slice.Glyph ?? "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Width = 22,
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(new TextBlock { Text = slice.Title, VerticalAlignment = VerticalAlignment.Center });
        var node = new TreeViewItem { Header = header, Tag = item, IsExpanded = true, IsSelected = item == select };
        if (item.Kind == RadialItemKind.Menu)
            foreach (var child in item.Items ?? new()) node.Items.Add(Node(child, select));
        return node;
    }

    /// <summary>The list holding <paramref name="item"/> (the menu's, or a submenu's).</summary>
    private List<RadialItem>? ListOf(RadialItem item, List<RadialItem>? list = null)
    {
        list ??= CurrentMenu.Items;
        if (list.Contains(item)) return list;
        foreach (var sub in list.Where(i => i.Items is not null))
            if (ListOf(item, sub.Items) is { } found) return found;
        return null;
    }

    private static bool Contains(RadialItem parent, RadialItem item) =>
        parent.Items?.Any(c => c == item || Contains(c, item)) == true;

    private void Changed(RadialItem? select = null)
    {
        _menu.Apply();
        _center.Text = CurrentMenu.Center is { } center ? HumaActions.Describe(center) : Loc.Get("RadialCenterClose");
        FillTree(select);
    }

    /// <summary>Where a new slice goes: into the selected submenu, after the selected slice, or at the end.</summary>
    private void Insert(RadialItem item)
    {
        if (Selected is { Kind: RadialItemKind.Menu } menu) (menu.Items ??= new()).Add(item);
        else if (Selected is { } selected && ListOf(selected) is { } list) list.Insert(list.IndexOf(selected) + 1, item);
        else CurrentMenu.Items.Add(item);
        Changed(item);
    }

    private void AddAction()
    {
        if (ActionEditor.Edit() is { } action) Insert(new RadialItem { Kind = RadialItemKind.Action, Action = action });
    }

    private void AddSubmenu()
    {
        var name = InputDialog.Prompt(Loc.Get("RadialAddMenu"), Loc.Get("RadialMenuNamePrompt"));
        if (string.IsNullOrWhiteSpace(name)) return;
        Insert(new RadialItem { Kind = RadialItemKind.Menu, Title = name.Trim(), Items = new() });
    }

    private ContextMenu BuiltInMenu(FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        foreach (var (kind, key) in new[]
                 {
                     (RadialItemKind.Recent, "RadialRecent"), (RadialItemKind.Frequent, "RadialFrequent"),
                     (RadialItemKind.Clipboard, "RadialClipboard"), (RadialItemKind.Window, "RadialWindow"), (RadialItemKind.Desktops, "RadialDesktops"),
                 })
        {
            var entry = new MenuItem { Header = Loc.Get(key) };
            entry.Click += (_, _) => Insert(new RadialItem { Kind = kind });
            menu.Items.Add(entry);
        }
        return menu;
    }

    private void Edit(RadialItem item)
    {
        if (item.Kind == RadialItemKind.Action)
        {
            var current = item.Action is { } a ? a with { Title = item.Title ?? a.Title } : null;
            if (ActionEditor.Edit(current) is not { } action) return;
            item.Action = action;
            item.Title = null; // the action's own title, as edited
        }
        else
        {
            var title = InputDialog.Prompt(Loc.Get("RadialEdit"), Loc.Get("RadialTitlePrompt"), item.Title ?? "");
            if (title is null) return;
            item.Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        }
        Changed(item);
    }

    private void Remove()
    {
        if (Selected is not { } item || ListOf(item) is not { } list) return;
        list.Remove(item);
        Changed();
    }

    private void Move(int by)
    {
        if (Selected is not { } item || ListOf(item) is not { } list) return;
        var index = list.IndexOf(item) + by;
        if (index < 0 || index >= list.Count) return;
        list.Remove(item);
        list.Insert(index, item);
        Changed(item);
    }

    // ------------------------------------------------------------ dragging

    private static RadialItem? ItemAt(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is TreeViewItem { Tag: RadialItem item }) return item;
        return null;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragItem is not { } item) return;
        var delta = e.GetPosition(_tree) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragItem = null;
        DragDrop.DoDragDrop(_tree, new DataObject(ItemFormat, item), DragDropEffects.Move);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(ItemFormat) ? DragDropEffects.Move
            : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link | DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>On a submenu: into it. On a slice: before it. Elsewhere: at the end.</summary>
    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = ItemAt(e.OriginalSource);
        List<RadialItem> items;
        if (e.Data.GetData(ItemFormat) is RadialItem moved)
        {
            if (moved == target || (target is not null && Contains(moved, target))) return;
            ListOf(moved)?.Remove(moved);
            items = new List<RadialItem> { moved };
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            items = paths.Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => new RadialItem { Kind = RadialItemKind.Action, Action = new HumaAction { Kind = HumaActionKind.Open, Target = p } }).ToList();
        else return;

        if (target is { Kind: RadialItemKind.Menu }) (target.Items ??= new()).AddRange(items);
        else if (target is not null && ListOf(target) is { } list) list.InsertRange(list.IndexOf(target), items);
        else CurrentMenu.Items.AddRange(items);
        Changed(items[0]);
    }

    // ------------------------------------------------------------ files

    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = Loc.Get("RadialFileFilter") + " (*.humaradial)|*.humaradial|JSON (*.json)|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        List<RadialMenu>? menus = null;
        IReadOnlyList<string> starts = [];
        try
        {
            if (new FileInfo(dialog.FileName).Length <= MaxMenuFile)
            {
                var text = File.ReadAllText(dialog.FileName);
                menus = RadialStore.Import(text);
                starts = LaunchList.Find(text);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading a radial menu file failed", ex);
        }
        if (menus is null)
        {
            ConfirmDialog.Ask(Loc.Get("RadialImport"), Loc.Get("RadialImportFailed"));
            return;
        }
        if (starts.Count > 0 && !ConfirmDialog.Ask(Loc.Get("RadialImport"), Loc.Get("HumaLoadStarts"), starts)) return;
        // Each imported menu takes the place of the one for the same programs (the fallback: the fallback).
        foreach (var menu in menus)
        {
            var same = _menu.Settings.Menus.FindIndex(m => m.Programs.Order(StringComparer.OrdinalIgnoreCase)
                .SequenceEqual(menu.Programs.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase));
            if (same >= 0) _menu.Settings.Menus[same] = menu;
            else _menu.Settings.Menus.Add(menu);
        }
        _menu.Apply();
        FillMenus(0);
    }

    private void Export()
    {
        var dialog = new SaveFileDialog
        {
            Filter = Loc.Get("RadialFileFilter") + " (*.humaradial)|*.humaradial",
            FileName = Loc.Get("RadialFileName") + ".humaradial",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, RadialStore.Export(_menu.Settings.Menus)); }
        catch (Exception ex) { Log.Error("Writing a radial menu file failed", ex); }
    }

    // ------------------------------------------------------------ the shortcut

    private readonly TextBlock _hotkeyNote = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };

    private void ShowHotkeyNote()
    {
        var taken = !_menu.HotkeyWorks;
        _hotkeyNote.Text = Loc.Get(taken ? "RadialHotkeyTaken" : "RadialHotkeyHint");
        _hotkeyNote.SetResourceReference(TextBlock.ForegroundProperty, taken ? "Huma.Error" : "Huma.MenuDisabled");
    }

    private FrameworkElement HotkeyBox()
    {
        var box = new TextBox { Width = 220, IsReadOnly = true, IsReadOnlyCaretVisible = false, Text = _menu.Settings.Hotkey ?? Loc.Get("RadialHotkeyNone") };
        box.GotKeyboardFocus += (_, _) => _menu.PauseHotkey(true);
        box.LostKeyboardFocus += (_, _) =>
        {
            _menu.PauseHotkey(false);
            ShowHotkeyNote();
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return;
            e.Handled = true;
            if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
            {
                _menu.Settings.Hotkey = null;
                box.Text = Loc.Get("RadialHotkeyNone");
                return; // applied when the box lets go of the focus
            }
            if (GlobalHotkey.Format(Keyboard.Modifiers, key) is not { } text || GlobalHotkey.Parse(text) is null) return;
            _menu.Settings.Hotkey = text;
            box.Text = text;
        };
        return box;
    }

    // ------------------------------------------------------------ building blocks

    private void Heading(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Heading") });

    private void Hint(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 2, 0, 8) });

    private static Button SmallButton(string key, Action click, bool first = false)
    {
        var button = new Button { Content = Loc.Get(key), Margin = new Thickness(first ? 0 : 8, 0, 0, 4) };
        button.Click += (_, _) => click();
        return button;
    }

    private void Check(string key, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = Loc.Get(key), IsChecked = value, Margin = new Thickness(0, 6, 0, 0) };
        RoutedEventHandler changed = (_, _) =>
        {
            set(box.IsChecked == true);
            _menu.Apply();
        };
        box.Checked += changed;
        box.Unchecked += changed;
        _panel.Children.Add(box);
    }

    private DockPanel Row(string labelKey, FrameworkElement control)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        System.Windows.Automation.AutomationProperties.SetName(control, Loc.Get(labelKey));
        DockPanel.SetDock(control, Dock.Left);
        row.Children.Add(control);
        return row;
    }

    private ComboBox Choice((string Text, object Value)[] choices, object current, Action<object?> set)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (text, value) in choices) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, current));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem chosen) return;
            set(chosen.Tag);
            _menu.Apply();
        };
        return box;
    }

    private FrameworkElement Slider(double value, double min, double max, double step, string unit, Action<double> set)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, Width = 220, TickFrequency = step, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, AutoToolTipPlacement = AutoToolTipPlacement.TopLeft,
        };
        string Show(double v) => unit.Length == 0 ? v.ToString("0") : $"{v:0} {unit}";
        var shown = new TextBlock { Text = Show(value), Width = 70, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = Show(e.NewValue);
            set(e.NewValue);
            _menu.Apply();
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, shown } };
    }
}
