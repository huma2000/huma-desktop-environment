using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Huma;

/// <summary>
/// Magic look's choices: HDE's own window or PowerToys Peek, and the key. On HDE's page of the
/// settings (they apply at once: the settings given are the ones in use) and in the welcome (a copy,
/// in use from Finish on).
/// </summary>
internal sealed class MagicLookPanel : StackPanel
{
    public MagicLookPanel(MagicLookSettings settings, Action changed)
    {
        Margin = new Thickness(0, 0, 0, 8);
        Children.Add(WelcomeKit.Subheading(Loc.Get("MagicLookWith")));
        var own = new RadioButton { Content = Loc.Get("MagicLookOwn"), GroupName = "MagicLookWith", Margin = new Thickness(0, 3, 0, 3) };
        var withPeek = new RadioButton { Content = Loc.Get("MagicLookPeek"), GroupName = "MagicLookWith", Margin = new Thickness(0, 3, 0, 3) };
        var note = WelcomeKit.Hint("", 20);
        var showing = false;
        void Refresh() // Peek may have been installed meanwhile (the welcome offers to)
        {
            showing = true;
            var peek = PowerToys.PeekAvailable;
            withPeek.IsEnabled = peek;
            withPeek.IsChecked = peek && settings.With == MagicLookWith.PowerToysPeek;
            own.IsChecked = withPeek.IsChecked != true;
            note.Text = PeekNote(peek);
            showing = false;
        }
        Refresh();
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        void Choose(MagicLookWith with)
        {
            if (showing || settings.With == with) return;
            settings.With = with;
            changed();
        }
        own.Checked += (_, _) => Choose(MagicLookWith.Hde);
        withPeek.Checked += (_, _) => Choose(MagicLookWith.PowerToysPeek);
        Children.Add(own);
        Children.Add(withPeek);
        Children.Add(note);

        Children.Add(WelcomeKit.Subheading(Loc.Get("MagicLookKey")));
        Children.Add(KeyRow(settings, changed));
    }

    private static string PeekNote(bool available)
    {
        if (!available) return Loc.Get("MagicLookPeekMissing");
        var keys = PowerToys.PeekShortcuts();
        return Loc.Format("MagicLookPeekHint", keys.SpaceToActivate ? Loc.Format("MagicLookPeekKeysWithSpace", keys.Shortcut) : keys.Shortcut);
    }

    /// <summary>The key, pressed to change it (any key, also alone: it only works with an item selected), and a button for none.</summary>
    private static UIElement KeyRow(MagicLookSettings settings, Action changed)
    {
        var box = new TextBox { Width = 220, IsReadOnly = true, IsReadOnlyCaretVisible = false, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.Get("MagicLookKey"));
        var clear = new Button { Content = Loc.Get("HumaShortcutsClear"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        void Show() => box.Text = string.IsNullOrWhiteSpace(settings.Key) ? Loc.Get("HumaShortcutsNoKeys") : settings.Key;
        void Set(string key)
        {
            if (settings.Key != key)
            {
                settings.Key = key;
                changed();
            }
            Show();
        }
        Show();
        box.GotKeyboardFocus += (_, _) => box.Text = Loc.Get("HumaShortcutsPress");
        box.LostKeyboardFocus += (_, _) => Show();
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) return; // keyboard navigation
            e.Handled = true;
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) Show();
            else if (Gestures.Format(key) is { } text) Set(text);
        };
        clear.Click += (_, _) => Set("");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(box);
        row.Children.Add(clear);
        return row;
    }
}
