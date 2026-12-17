using System.IO;
using System.Windows;
using System.Windows.Controls;
using Gardens.Models;
using Gardens.Native;
using Gardens.Services;

namespace Gardens.Views;

/// <summary>
/// "Always put files like this here": which items (every file of this type, shortcuts to the same
/// program, this exact name…) go to which garden. Makes a rule at the top of the list, puts the
/// item there, and can sort the other matching desktop items too.
/// </summary>
public sealed class RuleFromItemDialog : Window
{
    private readonly List<(RadioButton Button, RuleFromItem.Suggestion Suggestion)> _choices = new();
    private readonly ComboBox _gardens = new() { MinWidth = 260, Margin = new Thickness(0, 4, 0, 0) };
    private readonly CheckBox _sortOthers = new() { IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };

    private RuleFromItemDialog(GardenManager manager, string path, List<RuleFromItem.Suggestion> suggestions, GardenModel? garden)
    {
        Title = Loc.Get("RuleFromItemTitle");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") }); // buttons, boxes and sliders in the theme's colors, not Windows' light ones
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");

        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(Text(Loc.Format("RuleFromItemFor", DisplayName(path)), bold: true));
        panel.Children.Add(Text(Loc.Get("RuleFromItemWhich")));
        foreach (var s in suggestions)
        {
            var button = new RadioButton { Content = s.Text, GroupName = "like", Margin = new Thickness(0, 4, 0, 0), IsChecked = _choices.Count == 0 };
            button.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
            _choices.Add((button, s));
            panel.Children.Add(button);
        }

        panel.Children.Add(Text(Loc.Get("RuleFromItemGarden"), top: 12));
        foreach (var g in manager.Config.Gardens.Where(g => g.Kind == GardenKind.Standard))
        {
            var where = manager.Config.Pages.Count > 1 ? $"  ({manager.PageName(g.Page)})" : "";
            _gardens.Items.Add(new ComboBoxItem { Content = g.Title + where, Tag = g });
        }
        _gardens.SelectedItem = _gardens.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag == garden) ?? _gardens.Items.OfType<ComboBoxItem>().FirstOrDefault();
        panel.Children.Add(_gardens);

        _sortOthers.Content = Loc.Get("RuleFromItemSortOthers");
        _sortOthers.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        panel.Children.Add(_sortOthers);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.Get("OK"), MinWidth = 80, Padding = new Thickness(8, 2, 8, 2), IsDefault = true, Margin = new Thickness(0, 0, 8, 0), IsEnabled = _gardens.Items.Count > 0 };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = Loc.Get("Cancel"), MinWidth = 80, Padding = new Thickness(8, 2, 8, 2), IsCancel = true });
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => Activate();
    }

    private static TextBlock Text(string text, bool bold = false, double top = 6)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        return block;
    }

    private static string DisplayName(string path) =>
        ShortcutTarget.IsShortcut(path) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd('\\'));

    /// <summary>
    /// Asks, then makes the rule. <paramref name="garden"/>: the garden to suggest (the one the item
    /// was right-clicked in), else the one it's in now.
    /// </summary>
    public static void Show(GardenManager manager, string path, GardenModel? garden = null)
    {
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path)) return;
        var suggestions = RuleFromItem.For(path, isFolder, ShortcutTarget.Read(path));
        if (suggestions.Count == 0) return;
        garden ??= manager.Config.Gardens.FirstOrDefault(g => g.AllItems.Contains(path, StringComparer.OrdinalIgnoreCase));

        var dialog = new RuleFromItemDialog(manager, path, suggestions, garden);
        if (dialog.ShowDialog() != true || dialog._gardens.SelectedItem is not ComboBoxItem { Tag: GardenModel target }) return;
        var chosen = dialog._choices.FirstOrDefault(c => c.Button.IsChecked == true).Suggestion ?? suggestions[0];
        chosen.Rule.Garden = target.Id;
        manager.AddRuleFromItem(chosen.Rule, path, dialog._sortOthers.IsChecked == true);
    }
}
