using System.Windows;
using System.Windows.Controls;

namespace Huma.Core;

/// <summary>
/// The pieces a module's welcome page is made of, so every page looks the same: paragraphs of
/// text, a labelled choice, a tick box with its hint. A page is made once and kept (Back shows it
/// as it was left), so modules make it with <see cref="Step"/>.
/// </summary>
public static class WelcomeKit
{
    /// <summary>Whether a module is ticked in the welcome now (the welcome answers while it's open), for a page that offers something of another module's.</summary>
    public static Func<string, bool>? Uses { get; set; }

    /// <summary>Whether there's a dock to put something on: the docks module running, and still ticked in the welcome.</summary>
    public static bool HasDock => ShellPanels.AddToDock is not null && Uses?.Invoke("magicdocks") != false;

    /// <summary>A welcome page made the first time it's shown and the same one after.</summary>
    public static WelcomeStep Step(string heading, Func<UIElement> make)
    {
        UIElement? made = null;
        return new WelcomeStep(heading, () => made ??= make());
    }

    /// <summary>A page: the text first (paragraphs split by blank lines), then the choices.</summary>
    public static StackPanel Page(string text, params UIElement[] parts)
    {
        var page = new StackPanel();
        foreach (var p in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            page.Children.Add(new TextBlock { Text = p, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        foreach (var part in parts) page.Children.Add(part);
        return page;
    }

    /// <summary>A question with its answers: the label above, the list under it.</summary>
    public static (StackPanel Block, ComboBox Box) Choice<T>(string label, IEnumerable<(string Text, T Value)> options, T current, string? hint = null)
    {
        var block = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        block.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        var box = new ComboBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (text, value) in options)
            box.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = EqualityComparer<T>.Default.Equals(value, current) });
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        block.Children.Add(box);
        if (hint is not null) block.Children.Add(Hint(hint, 0));
        return (block, box);
    }

    /// <summary>The answer chosen in a <see cref="Choice{T}"/> (or <paramref name="otherwise"/>).</summary>
    public static T Chosen<T>(ComboBox box, T otherwise) => box.SelectedItem is ComboBoxItem { Tag: T value } ? value : otherwise;

    /// <summary>A tick box, with a hint under it if given.</summary>
    public static (StackPanel Block, CheckBox Box) Check(string text, bool value, string? hint = null)
    {
        var block = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value };
        block.Children.Add(box);
        if (hint is not null) block.Children.Add(Hint(hint, 22));
        return (block, box);
    }

    /// <summary>A quieter line of text: what a choice means.</summary>
    public static TextBlock Hint(string text, double left = 0) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(left, 3, 0, 0) };

    /// <summary>A small heading inside a page.</summary>
    public static TextBlock Subheading(string text) =>
        new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };
}
