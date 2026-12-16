using System.Windows;
using System.Windows.Controls;

namespace Huma.Core;

/// <summary>
/// A yes/no question in HUMA's theme. Unlike a Windows message box it comes to the front when asked
/// from a window that never takes the focus (a dock), so the answer isn't left behind other windows.
/// </summary>
public sealed class ConfirmDialog : Window
{
    private ConfirmDialog(string title, string message, IReadOnlyList<string>? list = null)
    {
        Title = title.TrimEnd('…');
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        var panel = new StackPanel { Margin = new Thickness(18, 16, 18, 14) };
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuForeground");
        panel.Children.Add(text);
        if (list is { Count: > 0 })
        {
            // All of it, scrolled: nothing is left out of what's agreed to.
            Width = 620;
            panel.Children.Add(new TextBox
            {
                Text = string.Join(Environment.NewLine, list), IsReadOnly = true, MaxHeight = 260, Margin = new Thickness(0, 12, 0, 0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            });
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = Loc.Get("HumaOK"), MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        var cancel = new Button { Content = Loc.Get("HumaCancel"), MinWidth = 80, IsCancel = true };
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            Activate();
            cancel.Focus(); // a slip of Enter doesn't delete anything
        };
    }

    /// <summary>Asks; true if the answer was OK.</summary>
    public static bool Ask(string title, string message) => new ConfirmDialog(title, message).ShowDialog() == true;

    /// <summary>Asks, with a list of what it's about under the question.</summary>
    public static bool Ask(string title, string message, IReadOnlyList<string> list) => new ConfirmDialog(title, message, list).ShowDialog() == true;
}
