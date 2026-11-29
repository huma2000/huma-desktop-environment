using System.Windows;
using System.Windows.Controls;

namespace Jardines.Views;

/// <summary>Minimal one-line text prompt.</summary>
public sealed class InputDialog : Window
{
    private readonly TextBox _box;

    private InputDialog(string title, string message, string initial)
    {
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;

        // Follows Jardines' light/dark theme (brushes from the application resources).
        SetResourceReference(BackgroundProperty, "Jardines.DialogBackground");
        SetResourceReference(ForegroundProperty, "Jardines.MenuForeground");

        var panel = new StackPanel { Margin = new Thickness(14) };
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Jardines.MenuForeground");
        panel.Children.Add(text);
        _box = new TextBox { Text = initial, Padding = new Thickness(4) };
        _box.SetResourceReference(BackgroundProperty, "Jardines.InputBackground");
        _box.SetResourceReference(ForegroundProperty, "Jardines.MenuForeground");
        _box.SetResourceReference(TextBox.CaretBrushProperty, "Jardines.MenuForeground");
        _box.SetResourceReference(BorderBrushProperty, "Jardines.MenuBorder");
        panel.Children.Add(_box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = Services.Loc.Get("OK"), MinWidth = 80, Padding = new Thickness(8, 2, 8, 2), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = Services.Loc.Get("Cancel"), MinWidth = 80, Padding = new Thickness(8, 2, 8, 2), IsCancel = true });
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            Activate();
            _box.Focus();
            _box.SelectAll();
        };
    }

    public static string? Prompt(string title, string message, string initial = "")
    {
        var dlg = new InputDialog(title, message, initial);
        return dlg.ShowDialog() == true ? dlg._box.Text : null;
    }
}
