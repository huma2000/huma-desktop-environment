using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Huma.Core;

/// <summary>
/// HDE's own icons: the mark, one for each module and one for each of HDE's settings pages. Drawn
/// (sharp at any size), a white figure on a tile of the module's own colour, so they read on every
/// theme; a theme with square corners gets square tiles. Frozen: any thread can show them.
/// </summary>
public static class HumaIcons
{
    /// <summary>HDE itself (its mark, from Themes/Logo.xaml).</summary>
    public const string Hde = "huma";

    /// <summary>A piece of a figure, on a 48 by 48 tile: filled, or a line <paramref name="Line"/> thick.</summary>
    private sealed record Piece(string Path, double Opacity = 1, double Line = 0);

    private sealed record Figure(string From, string To, params Piece[] Pieces);

    private static readonly Dictionary<string, Figure> Figures = new(StringComparer.OrdinalIgnoreCase)
    {
        // A sprout in its bed.
        ["gardens"] = new("#41BD80", "#1E8757",
            new("M24,36 V21", Line: 3), new("M24,28 C16,28 11.5,23.5 11.5,15.5 C19.5,15.5 24,20 24,28 Z"),
            new("M24,23.5 C24,15.5 28.5,11 36.5,11 C36.5,19 32,23.5 24,23.5 Z", 0.8), new("M13,37 H35", Line: 3)),
        // The start button's tiles, one of them a spark.
        ["magicstart"] = new("#4C8DF6", "#2259CF",
            new(Box(11, 12, 11, 11)), new(Box(11, 26, 11, 11)), new(Box(25, 26, 11, 11)), new(Spark(31, 17, 8.5))),
        // Two screens, one behind the other.
        ["magicdesktops"] = new("#8A6BF3", "#5537CC",
            new(Box(18, 10, 21, 15), 0.5), new(Box(9, 17, 22, 15)), new("M20,32 V36 M15,37 H25", Line: 2.6)),
        // Apps in a pile, opened at once.
        ["magicsets"] = new("#F8A948", "#DB7310",
            new("M24,10 L38,17.5 L24,25 L10,17.5 Z"), new("M11,24.5 L24,31.5 L37,24.5", 0.8, 3), new("M11,31 L24,38 L37,31", 0.55, 3)),
        // A screen with a dock on its edge.
        ["magicdocks"] = new("#22C3B0", "#0B857C",
            new("M13,11 H35 A3,3 0 0 1 38,14 V34 A3,3 0 0 1 35,37 H13 A3,3 0 0 1 10,34 V14 A3,3 0 0 1 13,11 Z", Line: 2.6),
            new(Box(14.5, 27, 5, 5, 1.2)), new(Box(21.5, 27, 5, 5, 1.2)), new(Box(28.5, 27, 5, 5, 1.2))),
        // A ring of slices around the pointer, one of them chosen.
        ["magicwheel"] = new("#F26BA5", "#C72E72",
            new(Arc(0), 1, 7), new(Arc(1), 0.6, 7), new(Arc(2), 0.6, 7), new(Arc(3), 0.6, 7), new(Arc(4), 0.6, 7), new(Arc(5), 0.6, 7), new(Dot(24, 24, 3.2))),
        // Two sliders.
        ["quicksettings"] = new("#7688A1", "#435268",
            new("M12,18 H36", 0.55, 3), new(Dot(30, 18, 4.8)), new("M12,30 H36", 0.55, 3), new(Dot(18, 30, 4.8))),
        // A half and two quarters.
        ["magicsnap"] = new("#33C1E3", "#0B86AC",
            new(Box(10.5, 12, 12.5, 24)), new(Box(25.5, 12, 12, 10.5), 0.65), new(Box(25.5, 25.5, 12, 10.5), 0.65)),
        // A wand.
        ["spells"] = new("#B56BF8", "#7A22D1",
            new("M12.5,35.5 L26,22", Line: 4.2), new(Spark(31.5, 16.5, 9)), new(Spark(16, 16, 5), 0.8), new(Spark(34, 33, 4.5), 0.8)),
        // Windows as tabs of one.
        ["magictabs"] = new("#EFBE2B", "#C08405",
            new("M10,21 V14.5 A2.5,2.5 0 0 1 12.5,12 H18 A2.5,2.5 0 0 1 20.5,14.5 V19 H35.5 A2.5,2.5 0 0 1 38,21.5 V33.5 A2.5,2.5 0 0 1 35.5,36 H12.5 A2.5,2.5 0 0 1 10,33.5 Z"),
            new(Box(22, 12, 7, 5.5, 1.8), 0.6), new(Box(31, 12, 7, 5.5, 1.8), 0.6)),
        // A dungeon's arched door, and its keyhole.
        ["magicdungeons"] = new("#C46A3E", "#86361A",
            new("M14,37 V23 A10,10 0 0 1 34,23 V37 Z", Line: 2.6), new("M24,17 V37", 0.55, 2), new(Dot(24, 26, 3)), new("M22.6,27 L21.8,32.5 H26.2 L25.4,27 Z")),
        // The screen itself, waiting for orders.
        ["shell"] = new("#56657B", "#1F2A3A",
            new("M13,11 H35 A3,3 0 0 1 38,14 V28 A3,3 0 0 1 35,31 H13 A3,3 0 0 1 10,28 V14 A3,3 0 0 1 13,11 Z", Line: 2.6),
            new("M17,17 L21,21 L17,25 M24,25 H30", Line: 2.6), new("M24,31 V36 M17,37 H31", Line: 2.6)),

        // HDE's own settings pages.
        ["appearance"] = new("#FB7F93", "#D92C55",
            new("M24,12 A12,12 0 0 1 24,36 A12,12 0 0 1 24,12 Z", Line: 2.6), new("M24,12 A12,12 0 0 1 24,36 Z")),
        ["shortcuts"] = new("#8791A0", "#4A5361",
            new("M12,14 H36 A3,3 0 0 1 39,17 V31 A3,3 0 0 1 36,34 H12 A3,3 0 0 1 9,31 V17 A3,3 0 0 1 12,14 Z", Line: 2.6),
            new(Box(14, 19, 3.5, 3.5, 0.8)), new(Box(22.2, 19, 3.5, 3.5, 0.8)), new(Box(30.5, 19, 3.5, 3.5, 0.8)), new("M17,28.5 H31", Line: 2.8)),
        ["modules"] = new("#3FA7F0", "#1667B5",
            new(Box(11, 12, 11, 11), 0.75), new(Box(11, 26, 11, 11), 0.75), new(Box(25, 26, 11, 11), 0.75), new("M30.5,12 V23 M25,17.5 H36", Line: 3.2)),
    };

    private static readonly ConcurrentDictionary<(string, bool), ImageSource> Made = new();

    /// <summary>Whether there's an icon for this module or page.</summary>
    public static bool Has(string id) => string.Equals(id, Hde, StringComparison.OrdinalIgnoreCase) || Figures.ContainsKey(id);

    /// <summary>The icon of a module or page of HDE's (one unknown: HDE's own).</summary>
    public static ImageSource Of(string id)
    {
        if (!Figures.ContainsKey(id)) id = Hde;
        return Made.GetOrAdd((id.ToLowerInvariant(), Theme.Corners.Small < 1), key => Draw(key.Item1, key.Item2));
    }

    /// <summary>The same to put somewhere, <paramref name="size"/> wide and high.</summary>
    public static Image View(string id, double size) => new() { Source = Of(id), Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>An icon with its name beside it: for lists. Its name is what's read aloud and typed to find it.</summary>
    public static FrameworkElement Labelled(string id, string text, double size = 20)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = View(id, size);
        icon.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(icon);
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        // The row's colour, which changes when it's chosen (a theme's dark row has light text).
        label.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1) });
        row.Children.Add(label);
        return row;
    }

    private static ImageSource Draw(string id, bool square)
    {
        Drawing drawing;
        if (id == Hde)
        {
            var logo = new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Logo.xaml") };
            drawing = (Drawing)logo["Huma.Logo"];
        }
        else
        {
            var figure = Figures[id];
            var group = new DrawingGroup();
            var tile = new LinearGradientBrush(Parse(figure.From), Parse(figure.To), new Point(0, 0), new Point(0.6, 1));
            var round = square ? 2 : 11;
            group.Children.Add(new GeometryDrawing(tile, null, new RectangleGeometry(new Rect(1, 1, 46, 46), round, round)));
            foreach (var piece in figure.Pieces)
            {
                var white = new SolidColorBrush(Colors.White) { Opacity = piece.Opacity };
                var line = piece.Line > 0 ? new Pen(white, piece.Line) { StartLineCap = Cap(piece), EndLineCap = Cap(piece), LineJoin = PenLineJoin.Round } : null;
                group.Children.Add(new GeometryDrawing(line is null ? white : null, line, Geometry.Parse(piece.Path)));
            }
            // The whole tile counts, not just what's drawn: every icon is the same size.
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 48, 48))));
            drawing = group;
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;

        static PenLineCap Cap(Piece piece) => piece.Line > 5 ? PenLineCap.Flat : PenLineCap.Round; // the wheel's slices end straight
    }

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A box with rounded corners.</summary>
    private static string Box(double x, double y, double w, double h, double r = 2.5) =>
        $"M{N(x + r)},{N(y)} H{N(x + w - r)} A{N(r)},{N(r)} 0 0 1 {N(x + w)},{N(y + r)} V{N(y + h - r)} A{N(r)},{N(r)} 0 0 1 {N(x + w - r)},{N(y + h)} "
        + $"H{N(x + r)} A{N(r)},{N(r)} 0 0 1 {N(x)},{N(y + h - r)} V{N(y + r)} A{N(r)},{N(r)} 0 0 1 {N(x + r)},{N(y)} Z";

    private static string Dot(double x, double y, double r) =>
        $"M{N(x - r)},{N(y)} A{N(r)},{N(r)} 0 1 1 {N(x + r)},{N(y)} A{N(r)},{N(r)} 0 1 1 {N(x - r)},{N(y)} Z";

    /// <summary>A four-pointed star.</summary>
    private static string Spark(double x, double y, double r)
    {
        double a = r * 0.1, b = r * 0.3;
        return $"M{N(x)},{N(y - r)} C{N(x + a)},{N(y - b)} {N(x + b)},{N(y - a)} {N(x + r)},{N(y)} C{N(x + b)},{N(y + a)} {N(x + a)},{N(y + b)} {N(x)},{N(y + r)} "
            + $"C{N(x - a)},{N(y + b)} {N(x - b)},{N(y + a)} {N(x - r)},{N(y)} C{N(x - b)},{N(y - a)} {N(x - a)},{N(y - b)} {N(x)},{N(y - r)} Z";
    }

    /// <summary>One of the wheel's six slices, the first straight up.</summary>
    private static string Arc(int slice)
    {
        const double radius = 11, half = 24;
        (double X, double Y) At(double degrees) => (24 + radius * Math.Sin(degrees * Math.PI / 180), 24 - radius * Math.Cos(degrees * Math.PI / 180));
        var (from, to) = (At(slice * 60 - half), At(slice * 60 + half));
        return $"M{N(from.X)},{N(from.Y)} A{N(radius)},{N(radius)} 0 0 1 {N(to.X)},{N(to.Y)}";
    }
}
