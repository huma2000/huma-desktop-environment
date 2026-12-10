using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Huma;

/// <summary>
/// Every module's keyboard shortcuts that work everywhere, in one list: change one by clicking its
/// box and pressing the keys. Points out two shortcuts with the same keys, and ones another program
/// already has. Mouse gestures and the keys inside a module's own windows stay on its page.
/// </summary>
internal sealed class ShortcutsPage : ScrollViewer
{
    public const string PageId = "shortcuts";

    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };
    private readonly List<Action> _refresh = new();

    public ShortcutsPage()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        // Changed on a module's own page meanwhile: shown as it is now.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Build(); };
        Build();
    }

    private void Build()
    {
        _panel.Children.Clear();
        _refresh.Clear();
        _panel.Children.Add(new TextBlock { Text = Loc.Get("HumaShortcutsHeading"), Style = (Style)FindResource("Heading") });
        _panel.Children.Add(new TextBlock { Text = Loc.Get("HumaShortcutsHint"), Style = (Style)FindResource("Hint") });
        var all = HumaShortcuts.All;
        if (all.Count == 0)
        {
            _panel.Children.Add(new TextBlock { Text = Loc.Get("HumaShortcutsNone"), Style = (Style)FindResource("Hint") });
            return;
        }
        foreach (var group in all.GroupBy(s => s.Group()))
        {
            _panel.Children.Add(new TextBlock { Text = group.Key, Style = (Style)FindResource("Heading") });
            foreach (var shortcut in group) _panel.Children.Add(Row(shortcut));
        }
        Refresh();
    }

    private void Refresh()
    {
        foreach (var show in _refresh) show();
    }

    private DockPanel Row(HumaShortcut shortcut)
    {
        var title = shortcut.Title();
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Label") });
        var box = new TextBox { Width = 220, IsReadOnly = true, IsReadOnlyCaretVisible = false, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        var clear = new Button { Content = Loc.Get("HumaShortcutsClear"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var note = new TextBlock { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Error");
        row.Children.Add(box);
        row.Children.Add(clear);
        row.Children.Add(note);

        string? typed = null; // pressed while the box has the focus; set when it lets go
        var recording = false;
        void Show()
        {
            if (recording) return;
            var keys = shortcut.Get();
            box.Text = string.IsNullOrWhiteSpace(keys) ? Loc.Get("HumaShortcutsNoKeys") : keys;
            note.Text = string.IsNullOrWhiteSpace(keys) ? ""
                : HumaShortcuts.Clash(shortcut.Id, keys) is { } other ? Loc.Format("HumaShortcutsSame", other.Title(), other.Group())
                : !shortcut.Working() ? Loc.Get("HumaShortcutsTaken")
                : "";
        }
        _refresh.Add(Show);

        // While a box has the focus every shortcut is let go, so pressing one records it instead of running it.
        box.GotKeyboardFocus += (_, _) =>
        {
            recording = true;
            typed = null;
            HumaShortcuts.PauseAll(true);
            box.Text = Loc.Get("HumaShortcutsPress");
            note.Text = "";
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            recording = false;
            if (typed is not null) Change(shortcut, typed);
            HumaShortcuts.PauseAll(false); // each takes its own again: the ones these keys were taken from too
            Refresh();
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) return; // keyboard navigation
            e.Handled = true;
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                typed = null;
                Keyboard.ClearFocus();
                return;
            }
            if (GlobalHotkey.Format(Keyboard.Modifiers, key) is not { } text) return; // only Ctrl, Alt… so far
            if (!HumaShortcuts.AllowedEverywhere(Keyboard.Modifiers, key))
            {
                box.Text = Loc.Get("HumaShortcutsNeedsModifier");
                return;
            }
            typed = text;
            box.Text = text;
            note.Text = HumaShortcuts.Clash(shortcut.Id, text) is { } other ? Loc.Format("HumaShortcutsSame", other.Title(), other.Group()) : "";
        };
        clear.Click += (_, _) =>
        {
            Change(shortcut, null);
            // Keys it had may be free for another shortcut now: each takes its own again.
            HumaShortcuts.PauseAll(true);
            HumaShortcuts.PauseAll(false);
            Refresh();
        };
        return row;
    }

    private static void Change(HumaShortcut shortcut, string? keys)
    {
        try { shortcut.Set(keys); }
        catch (Exception ex) { Log.Error($"Changing the shortcut {shortcut.Id} failed", ex); }
    }
}
