using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Huma;

/// <summary>A module in a list: its icon, its name in bold, then what it does.</summary>
internal static class ModuleLabel
{
    public static FrameworkElement Make(ModuleCatalog.Entry entry)
    {
        // "Name: what it does" in HDE's strings.
        var text = Loc.Get(entry.DescriptionKey);
        var colon = text.IndexOf(':');
        var label = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (colon <= 0) label.Text = text;
        else
        {
            label.Inlines.Add(new Run(text[..colon]) { FontWeight = FontWeights.SemiBold });
            label.Inlines.Add(new Run(" — " + text[(colon + 1)..].TrimStart()));
        }
        var icon = HumaIcons.View(entry.Id, 24);
        icon.Margin = new Thickness(2, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        return new DockPanel { Children = { icon, label } };
    }
}
