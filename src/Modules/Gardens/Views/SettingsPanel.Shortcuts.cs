using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gardens.Models;
using Gardens.Services;

namespace Gardens.Views;

/// <summary>
/// The Shortcuts tab: every keyboard shortcut and mouse gesture Gardens reacts to, each one
/// changeable. Built in code because it is mostly the same few editors repeated.
/// </summary>
public partial class SettingsPanel
{
    /// <summary>Refreshes "in use" / "conflict" notes after any change.</summary>
    private readonly List<Action> _shortcutRefreshers = new();
    private TextBlock? _gestureWarning;

    /// <summary>Opens the settings on the Shortcuts tab.</summary>
    public static void OpenShortcuts(GardenManager manager)
    {
        Open(manager);
        if (_open is { } page) page.Tabs.SelectedItem = page.ShortcutsTab;
    }

    private ShortcutSettings S => _manager.Config.Shortcuts;

    private void BuildShortcutsPage()
    {
        ShortcutsTab.Header = Loc.Get("SettingsShortcuts");
        // General's "Search and quick look" is built in code too, and rebuilt at the same times (language, restored settings).
        PowerToysHost.Content = new PowerToysPanel(_manager);
        var p = ShortcutsPanel;
        p.Children.Clear();
        _shortcutRefreshers.Clear();

        // ---- everywhere
        p.Children.Add(Heading("ShortcutsGlobalHeading"));
        p.Children.Add(Hint("ShortcutsGlobalHint"));
        foreach (var name in Hotkeys.Global)
        {
            var n = name;
            p.Children.Add(Row(Loc.Get("Hotkey" + n), KeyRecorder(() => Hotkeys.Get(S, n), v => Hotkeys.Set(S, n, v), global: true, statusFor: n)));
        }

        // ---- while peeking
        p.Children.Add(Heading("ShortcutsPeekHeading"));
        p.Children.Add(Row(Loc.Get("ShortcutEndPeek"), KeyRecorder(() => S.EndPeek, v => S.EndPeek = v, global: false)));
        p.Children.Add(Check("ShortcutClickOutsideEndsPeek", () => S.ClickOutsideEndsPeek, v => S.ClickOutsideEndsPeek = v));

        // ---- search box
        p.Children.Add(Heading("ShortcutsSearchHeading"));
        p.Children.Add(Row(Loc.Get("ShortcutSearchOpen"), KeyRecorder(() => S.SearchOpen, v => S.SearchOpen = v, global: false)));
        p.Children.Add(Row(Loc.Get("ShortcutSearchReveal"), KeyRecorder(() => S.SearchReveal, v => S.SearchReveal = v, global: false)));
        p.Children.Add(Row(Loc.Get("ShortcutSearchClose"), KeyRecorder(() => S.SearchClose, v => S.SearchClose = v, global: false)));
        p.Children.Add(Row(Loc.Get("ShortcutSearchNext"), KeyRecorder(() => S.SearchNext, v => S.SearchNext = v, global: false)));
        p.Children.Add(Row(Loc.Get("ShortcutSearchPrevious"), KeyRecorder(() => S.SearchPrevious, v => S.SearchPrevious = v, global: false)));
        p.Children.Add(Row(Loc.Get("ShortcutSearchPreview"), KeyRecorder(() => S.SearchPreview, v => S.SearchPreview = v, global: false)));
        p.Children.Add(Check("ShortcutTypeToSearch", () => S.TypeToSearch, v => S.TypeToSearch = v));

        // ---- quick look
        p.Children.Add(Heading("ShortcutsQuickLookHeading"));
        p.Children.Add(Hint("ShortcutsQuickLookHint"));
        p.Children.Add(Row(Loc.Get("ShortcutQuickLook"), KeyRecorder(() => S.QuickLook, v => S.QuickLook = v, global: false)));

        // ---- the mouse on the desktop
        p.Children.Add(Heading("ShortcutsMouseHeading"));
        p.Children.Add(Row(Loc.Get("ShortcutQuickHide"), GestureEditor(S.QuickHide, drag: false)));
        p.Children.Add(Row(Loc.Get("ShortcutDrawGarden"), GestureEditor(S.DrawGarden, drag: true)));
        p.Children.Add(Row(Loc.Get("ShortcutDrawCancel"), KeyRecorder(() => S.DrawCancel, v => S.DrawCancel = v, global: false)));
        _gestureWarning = Warning();
        _gestureWarning.TextWrapping = TextWrapping.Wrap;
        _gestureWarning.Margin = new Thickness(0, 2, 0, 6);
        p.Children.Add(_gestureWarning);
        _shortcutRefreshers.Add(UpdateGestureWarning);
        p.Children.Add(Row(Loc.Get("ShortcutPageWheelKeys"), ModifierPicker(() => S.PageWheelModifiers, v => S.PageWheelModifiers = v)));
        p.Children.Add(Check("ShortcutInvertPageWheel", () => S.InvertPageWheel, v => S.InvertPageWheel = v));
        p.Children.Add(Row(Loc.Get("ShortcutWheelRows"), Combo(Enumerable.Range(1, 5).Select(i => ($"{i}", (object)i)), S.WheelRowsPerNotch,
            v => S.WheelRowsPerNotch = (int)v)));

        // ---- moving and dropping
        p.Children.Add(Heading("ShortcutsKeysHeading"));
        p.Children.Add(Hint("ShortcutsKeysHint"));
        p.Children.Add(Row(Loc.Get("ShortcutFreeMove"), ModifierPicker(() => S.FreeMoveModifiers, v => S.FreeMoveModifiers = v)));
        p.Children.Add(Row(Loc.Get("ShortcutDropCopy"), ModifierPicker(() => S.DropCopyModifiers, v => S.DropCopyModifiers = v)));
        p.Children.Add(Row(Loc.Get("ShortcutDropMove"), ModifierPicker(() => S.DropMoveModifiers, v => S.DropMoveModifiers = v)));
        p.Children.Add(Row(Loc.Get("ShortcutExtendedMenu"), ModifierPicker(() => S.ExtendedMenuModifiers, v => S.ExtendedMenuModifiers = v)));

        // ---- gardens
        p.Children.Add(Heading("ShortcutsGardensHeading"));
        p.Children.Add(Row(Loc.Get("ShortcutTitleDoubleClick"), Combo(new[]
        {
            (Loc.Get("ActionRollUp"), (object)TitleDoubleClickAction.RollUp), (Loc.Get("ActionRename"), TitleDoubleClickAction.Rename),
            (Loc.Get("ActionOpenSettings"), TitleDoubleClickAction.OpenSettings), (Loc.Get("ActionNothing"), TitleDoubleClickAction.Nothing),
        }, S.TitleDoubleClick, v => S.TitleDoubleClick = (TitleDoubleClickAction)v)));
        p.Children.Add(Row(Loc.Get("ShortcutTabDoubleClick"), Combo(new[]
        {
            (Loc.Get("ActionRename"), (object)TabDoubleClickAction.Rename), (Loc.Get("ActionNothing"), TabDoubleClickAction.Nothing),
        }, S.TabDoubleClick, v => S.TabDoubleClick = (TabDoubleClickAction)v)));
        p.Children.Add(Check("ShortcutHoverOpens", () => S.HoverOpensRolledUp, v => S.HoverOpensRolledUp = v));
        p.Children.Add(Row(Loc.Get("ShortcutHoverDelay"), Combo(new[] { 0, 200, 400, 700, 1000, 1500 }
            .Select(ms => (ms == 0 ? Loc.Get("HoverDelayNone") : Loc.Format("Milliseconds", ms), (object)ms)), S.HoverDelayMs, v => S.HoverDelayMs = (int)v)));
        p.Children.Add(Check("ShortcutClickOpens", () => S.ClickOpensRolledUp, v => S.ClickOpensRolledUp = v));

        var reset = new Button { Content = Loc.Get("ResetShortcuts"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 22, 0, 0) };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(OwnerWindow!, Loc.Get("ConfirmResetShortcuts"), Loc.Get("GardensName"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _manager.Config.Shortcuts = new ShortcutSettings();
            Hotkeys.Bind();
            _manager.RequestSave();
            BuildShortcutsPage();
        };
        p.Children.Add(reset);
        RefreshShortcutNotes();
    }

    private void ShortcutChanged()
    {
        _manager.RequestSave();
        RefreshShortcutNotes();
    }

    private void RefreshShortcutNotes()
    {
        foreach (var refresh in _shortcutRefreshers) refresh();
    }

    // ------------------------------------------------------------ building blocks

    private TextBlock Heading(string key) => new() { Text = Loc.Get(key), Style = (Style)FindResource("Heading") };

    private TextBlock Hint(string key) => new() { Text = Loc.Get(key), Style = (Style)FindResource("Hint") };

    private DockPanel Row(string label, UIElement control)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Label"), Width = 230, TextWrapping = TextWrapping.Wrap });
        row.Children.Add(control);
        return row;
    }

    private CheckBox Check(string key, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = Loc.Get(key), IsChecked = get() };
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            ShortcutChanged();
        };
        return box;
    }

    private ComboBox Combo(IEnumerable<(string Text, object Tag)> items, object current, Action<object> set)
    {
        var box = new ComboBox();
        Fill(box, items);
        Select(box, current);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: { } tag })
            {
                set(tag);
                ShortcutChanged();
            }
        };
        return box;
    }

    /// <summary>Ctrl / Alt / Shift / Win check boxes for a set of keys to hold.</summary>
    private StackPanel ModifierPicker(Func<string> get, Action<string> set)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var boxes = new List<(CheckBox Box, Gestures.Mods Mod)>();
        foreach (var (label, mod) in new[] { ("Ctrl", Gestures.Mods.Ctrl), ("Alt", Gestures.Mods.Alt), ("Shift", Gestures.Mods.Shift), ("Win", Gestures.Mods.Win) })
        {
            var box = new CheckBox { Content = label, Margin = new Thickness(0, 4, 14, 4), IsChecked = Gestures.ParseModifiers(get()).HasFlag(mod) };
            boxes.Add((box, mod));
            box.Click += (_, _) =>
            {
                var mods = boxes.Where(b => b.Box.IsChecked == true).Aggregate(Gestures.Mods.None, (m, b) => m | b.Mod);
                set(Gestures.FormatModifiers(mods));
                ShortcutChanged();
            };
            panel.Children.Add(box);
        }
        return panel;
    }

    /// <summary>On/off, mouse button, click or double-click, and keys to hold.</summary>
    private StackPanel GestureEditor(MouseGestureSetting g, bool drag)
    {
        var panel = new StackPanel();
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var enabled = new CheckBox { Content = Loc.Get("GestureEnabled"), IsChecked = g.Enabled, Margin = new Thickness(0, 4, 12, 4) };
        enabled.Click += (_, _) =>
        {
            g.Enabled = enabled.IsChecked == true;
            ShortcutChanged();
        };
        line.Children.Add(enabled);

        var button = Combo(Enum.GetValues<MouseButtonChoice>().Select(b => (Loc.Get("MouseButton" + b), (object)b)), g.Button,
            v => g.Button = (MouseButtonChoice)v);
        button.MinWidth = 130;
        button.Margin = new Thickness(0, 0, 8, 0);
        line.Children.Add(button);

        if (!drag)
        {
            var click = Combo(new[] { (Loc.Get("ClickKindDouble"), (object)ClickKind.DoubleClick), (Loc.Get("ClickKindSingle"), ClickKind.Click) },
                g.Click, v => g.Click = (ClickKind)v);
            click.MinWidth = 130;
            line.Children.Add(click);
        }
        else
        {
            line.Children.Add(new TextBlock { Text = Loc.Get("GestureDragSuffix"), Margin = new Thickness(0, 0, 0, 0) });
        }
        panel.Children.Add(line);
        panel.Children.Add(ModifierPicker(() => g.Modifiers, v => g.Modifiers = v));
        return panel;
    }

    /// <summary>A box that records a key combination when typed into, with a Clear button and a status note.</summary>
    /// <param name="global">Works in every app: needs Ctrl, Alt or Win (or a function key), so it doesn't take a plain key from everyone.</param>
    /// <param name="statusFor">A global shortcut's name, to report when another app already has it.</param>
    private StackPanel KeyRecorder(Func<string> get, Action<string> set, bool global, string? statusFor = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new TextBox { Width = 200, IsReadOnly = true, IsReadOnlyCaretVisible = false };
        var clear = new Button { Content = Loc.Get("ClearButton"), Margin = new Thickness(8, 0, 0, 0) };
        var status = Warning();
        status.Margin = new Thickness(8, 0, 0, 0);
        panel.Children.Add(box);
        panel.Children.Add(clear);
        panel.Children.Add(status);

        void Show()
        {
            var value = get();
            box.Text = string.IsNullOrWhiteSpace(value) ? Loc.Get("HotkeyNone") : value;
            status.Text = statusFor is not null && !string.IsNullOrWhiteSpace(value) && !Hotkeys.IsRegistered(statusFor) ? Loc.Get("HotkeyInUse")
                : statusFor is not null && DuplicateGlobal(statusFor, value) is { } other ? Loc.Format("HotkeyDuplicate", Loc.Get("Hotkey" + other))
                : statusFor is not null && HumaShortcuts.Clash(GardensModule.CommandPrefix + statusFor, value) is { } elsewhere ? Loc.Format("HotkeyDuplicateElsewhere", elsewhere.Title(), elsewhere.Group())
                : "";
        }
        _shortcutRefreshers.Add(Show);

        // While a box has the focus the shortcuts are off, so pressing one records it instead of running it.
        box.GotKeyboardFocus += (_, _) =>
        {
            Hotkeys.Suspend(true);
            box.Text = Loc.Get("HotkeyPress");
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            Hotkeys.Suspend(false);
            RefreshShortcutNotes();
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab && Gestures.Held() == Gestures.Mods.None) return; // keyboard navigation
            e.Handled = true;
            if (Gestures.Format(key) is not { } gesture) return; // only modifiers so far
            var held = Gestures.Held();
            if (global && (held & (Gestures.Mods.Ctrl | Gestures.Mods.Alt | Gestures.Mods.Win)) == 0 && key is not (>= Key.F1 and <= Key.F24))
            {
                box.Text = Loc.Get("HotkeyNeedsModifier");
                return;
            }
            set(gesture);
            _manager.RequestSave();
            Keyboard.ClearFocus(); // registers it (see LostKeyboardFocus)
        };
        clear.Click += (_, _) =>
        {
            set("");
            Hotkeys.Bind();
            ShortcutChanged();
        };
        return panel;
    }

    /// <summary>Another global shortcut with the same keys, if any.</summary>
    private string? DuplicateGlobal(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return Hotkeys.Global.FirstOrDefault(other => other != name &&
            string.Equals(Hotkeys.Get(S, other), value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Points out mouse gestures that clash with each other or with selecting icons.</summary>
    private void UpdateGestureWarning()
    {
        if (_gestureWarning is null) return;
        var notes = new List<string>();
        var q = S.QuickHide;
        var d = S.DrawGarden;
        var none = Gestures.Mods.None;
        if (q.Enabled && d.Enabled && q.Button == d.Button && Gestures.ParseModifiers(q.Modifiers) == Gestures.ParseModifiers(d.Modifiers))
            notes.Add(Loc.Get("GestureClash"));
        if (d.Enabled && d.Button == MouseButtonChoice.Left && Gestures.ParseModifiers(d.Modifiers) == none)
            notes.Add(Loc.Get("GestureLeftDrag"));
        if (q.Enabled && q.Button == MouseButtonChoice.Left && q.Click == ClickKind.Click && Gestures.ParseModifiers(q.Modifiers) == none)
            notes.Add(Loc.Get("GestureLeftClick"));
        _gestureWarning.Text = string.Join(Environment.NewLine, notes);
        _gestureWarning.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A warning line, in the theme's error color.</summary>
    private static TextBlock Warning()
    {
        var text = new TextBlock();
        text.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHint");
        text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Error");
        return text;
    }
}
