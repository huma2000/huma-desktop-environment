using Jardines.Models;
using Drawing = System.Drawing;

namespace Jardines.Services;

/// <summary>The colored labels items can have (v0.19): their colors and names.</summary>
public static class ItemLabels
{
    /// <summary>Every label (without None), in menu order: translation key and color.</summary>
    public static readonly (string Key, ItemLabel Value, string Hex)[] All =
    {
        ("LabelRed", ItemLabel.Red, "#E5484D"),
        ("LabelOrange", ItemLabel.Orange, "#F76B15"),
        ("LabelYellow", ItemLabel.Yellow, "#F5C518"),
        ("LabelGreen", ItemLabel.Green, "#30A46C"),
        ("LabelBlue", ItemLabel.Blue, "#3E8EF7"),
        ("LabelPurple", ItemLabel.Purple, "#8E4EC6"),
        ("LabelGray", ItemLabel.Gray, "#8B8D98"),
    };

    public static string? Hex(ItemLabel label) => All.FirstOrDefault(l => l.Value == label).Hex;

    /// <summary>The label's name in the interface language ("Red"); "" for none.</summary>
    public static string Name(ItemLabel label) => All.FirstOrDefault(l => l.Value == label).Key is { } key ? Loc.Get(key) : "";

    public static Drawing.Color DrawingColor(ItemLabel label, int alpha) =>
        Hex(label) is { } hex ? Drawing.Color.FromArgb(alpha, Drawing.ColorTranslator.FromHtml(hex)) : Drawing.Color.Transparent;

    /// <summary>A label from its English name ("red", as the right-click menu entry passes it), any case.</summary>
    public static ItemLabel? Parse(string? text) =>
        Enum.TryParse<ItemLabel>(text, ignoreCase: true, out var label) && Enum.IsDefined(label) && !int.TryParse(text, out _) ? label : null;

    /// <summary>
    /// Whether the label's name matches typed search text (as a name would: starting with it), in the
    /// interface language or in English.
    /// </summary>
    public static bool Matches(ItemLabel label, string query)
    {
        if (label == ItemLabel.None || query.Length == 0) return false;
        return Name(label).StartsWith(query, StringComparison.CurrentCultureIgnoreCase)
               || label.ToString().StartsWith(query, StringComparison.OrdinalIgnoreCase);
    }
}
