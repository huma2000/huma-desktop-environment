using System.Windows;
using System.Windows.Controls;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// Deleting a tab that holds items: they go with it, they move to another tab (chosen here), or the
/// tab isn't deleted. Comes to the front (docks never take the focus) and starts on "don't delete".
/// </summary>
internal sealed class DeleteTabDialog : Window
{
    private readonly RadioButton _discard, _move;
    private readonly ComboBox _target = new() { MinWidth = 180, Margin = new Thickness(8, 0, 0, 0) };

    private DeleteTabDialog(DockSettings dock, int index)
    {
        Title = Loc.Get("DockDeleteTab");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        var panel = new StackPanel { Margin = new Thickness(18, 16, 18, 14) };
        panel.Children.Add(Text(Loc.Format("DockDeleteTabQuestion", DockManager.TabName(dock, index), dock.Tabs[index].Items.Count)));

        _move = new RadioButton { Content = Loc.Get("DockDeleteTabMove"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < dock.Tabs.Count; i++)
        {
            if (i == index) continue;
            var entry = new ComboBoxItem { Content = DockManager.TabName(dock, i), Tag = i };
            _target.Items.Add(entry);
            if (i == DockManager.MergeTarget(index)) _target.SelectedItem = entry;
        }
        _target.SelectionChanged += (_, _) => _move.IsChecked = true;
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { _move, _target } });
        _discard = new RadioButton { Content = Loc.Get("DockDeleteTabDiscard"), Margin = new Thickness(0, 10, 0, 0) };
        panel.Children.Add(_discard);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var delete = new Button { Content = Loc.Get("DockDeleteTabConfirm"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        delete.Click += (_, _) => DialogResult = true;
        var keep = new Button { Content = Loc.Get("DockDeleteTabKeep"), MinWidth = 90, IsCancel = true, IsDefault = true };
        buttons.Children.Add(delete);
        buttons.Children.Add(keep);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            Activate();
            keep.Focus();
        };
    }

    private static TextBlock Text(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        return block;
    }

    /// <summary>What to do: null if the tab stays; otherwise where its items go (null inside: with the tab).</summary>
    public static (int? MoveTo, bool Delete) Ask(DockSettings dock, int index)
    {
        var dialog = new DeleteTabDialog(dock, index);
        if (dialog.ShowDialog() != true) return (null, false);
        return dialog._discard.IsChecked == true ? (null, true) : ((dialog._target.SelectedItem as ComboBoxItem)?.Tag as int?, true);
    }
}
