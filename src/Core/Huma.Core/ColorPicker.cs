using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Huma.Core;

/// <summary>Hue, saturation and value, the picker's terms, to and from colours.</summary>
public static class ColorMath
{
    /// <summary>Hue 0–360, saturation and value 0–1.</summary>
    public static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    public static Color FromHsv(double h, double s, double v, byte alpha = 255)
    {
        h = (h % 360 + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (int)(h / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static byte B(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
        return Color.FromArgb(alpha, B(r + m), B(g + m), B(b + m));
    }
}

/// <summary>
/// Any colour: a hue and its shades to point at, the opacity, the value typed (#RRGGBB or
/// #AARRGGBB), a colour taken from anywhere on screen, the colours used lately, the theme's and a
/// basic set. Every colour HUMA asks for (the theme's, docks', gardens', tabs') is chosen here.
/// </summary>
public sealed class ColorPicker : Window
{
    private const double Square = 220, Bar = 20;
    private const int MostRecent = 16;

    /// <summary>A small set to start from (with Haiku's own among them).</summary>
    internal static readonly string[] Basic =
    {
        "#000000", "#404040", "#808080", "#C0C0C0", "#D8D8D8", "#FFFFFF", "#FFCB00", "#FF9900",
        "#E81123", "#C2185B", "#8E24AA", "#3F51B5", "#336698", "#1E88E5", "#00ACC1", "#00897B",
        "#43A047", "#7CB342", "#C0CA33", "#FDD835", "#795548", "#5D4037", "#2B2B2B", "#1B528C",
    };

    private static string RecentPath => System.IO.Path.Combine(HumaPaths.DataFolder, "recent-colors.json");

    private readonly bool _alpha;
    private readonly Action<Color>? _preview;
    private readonly Color _before;
    private double _h, _s, _v;
    private byte _a;
    private bool _typing;

    private readonly Border _plane = new() { Width = Square, Height = Square };
    private readonly Ellipse _planeMark = new() { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Canvas _planeCanvas = new() { Width = Square, Height = Square, ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Canvas _hueCanvas = new() { Width = Bar, Height = Square, Background = Brushes.Transparent };
    private readonly Border _hueMark = new() { Width = Bar + 4, Height = 5, BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), Background = Brushes.Transparent, IsHitTestVisible = false };
    private readonly Canvas _alphaCanvas = new() { Width = Bar, Height = Square, Background = Brushes.Transparent };
    private readonly Rectangle _alphaFill = new() { Width = Bar, Height = Square };
    private readonly Border _alphaMark = new() { Width = Bar + 4, Height = 5, BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), Background = Brushes.Transparent, IsHitTestVisible = false };
    private readonly Border _newSwatch = new() { Height = 34 };
    private readonly TextBox _hex = new() { Width = 120 };
    private readonly TextBlock _opacity = new() { VerticalAlignment = VerticalAlignment.Center };

    public Color Chosen => ColorMath.FromHsv(_h, _s, _v, _a);

    private ColorPicker(Color initial, bool alpha, Action<Color>? preview)
    {
        _alpha = alpha;
        _preview = preview;
        _before = alpha ? initial : Color.FromRgb(initial.R, initial.G, initial.B);
        (_h, _s, _v) = ColorMath.ToHsv(_before);
        _a = _before.A;

        Title = Loc.Get("ColorPickerTitle");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        // The shades of the hue: white to the hue across, to black down.
        _plane.Child = new Grid
        {
            Children =
            {
                new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) },
                new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) },
                _planeCanvas,
            },
        };
        _planeCanvas.Children.Add(_planeMark);
        Drag(_planeCanvas, p =>
        {
            _s = Math.Clamp(p.X / Square, 0, 1);
            _v = 1 - Math.Clamp(p.Y / Square, 0, 1);
        });

        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(ColorMath.FromHsv(i * 60, 1, 1), i / 6.0));
        _hueCanvas.Children.Add(new Rectangle { Width = Bar, Height = Square, Fill = rainbow });
        _hueCanvas.Children.Add(_hueMark);
        Drag(_hueCanvas, p => _h = Math.Clamp(p.Y / Square, 0, 0.9999) * 360);

        _alphaCanvas.Children.Add(new Rectangle { Width = Bar, Height = Square, Fill = Checkers() });
        _alphaCanvas.Children.Add(_alphaFill);
        _alphaCanvas.Children.Add(_alphaMark);
        Drag(_alphaCanvas, p => _a = (byte)Math.Round((1 - Math.Clamp(p.Y / Square, 0, 1)) * 255));

        var picker = new StackPanel { Orientation = Orientation.Horizontal, Children = { Framed(_plane), Framed(_hueCanvas, 10) } };
        if (alpha) picker.Children.Add(Framed(_alphaCanvas, 8));

        // Before and now, side by side (over a checkerboard: see-through shows).
        var beforeSwatch = new Border { Height = 34, Background = Solid(_before), Cursor = Cursors.Hand, ToolTip = Loc.Get("ColorPickerBefore") };
        beforeSwatch.MouseLeftButtonUp += (_, _) => Set(_before);
        var compare = new Grid { Width = 170, Background = Checkers() };
        compare.ColumnDefinitions.Add(new ColumnDefinition());
        compare.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(beforeSwatch, 1);
        compare.Children.Add(_newSwatch);
        compare.Children.Add(beforeSwatch);

        _hex.TextChanged += (_, _) =>
        {
            if (_typing) return;
            if (ThemeSpec.Parse(_hex.Text) is { } typed)
            {
                _typing = true;
                Set(alpha ? typed : Color.FromRgb(typed.R, typed.G, typed.B));
                _typing = false;
            }
        };
        var fromScreen = new Button { Content = Loc.Get("HumaColorPick"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3) };
        fromScreen.Click += (_, _) =>
        {
            Visibility = Visibility.Hidden; // not in the way of what's taken
            Eyedropper.Pick(picked =>
            {
                Visibility = Visibility.Visible;
                Activate();
                if (ThemeSpec.Parse(picked) is { } c) Set(Color.FromArgb(_a, c.R, c.G, c.B));
            });
        };

        var side = new StackPanel { Margin = new Thickness(16, 0, 0, 0), Width = 196 };
        side.Children.Add(Small(Loc.Get("ColorPickerNew") + "  /  " + Loc.Get("ColorPickerBefore")));
        side.Children.Add(Framed(compare));
        side.Children.Add(Small("#RRGGBB" + (alpha ? " / #AARRGGBB" : ""), 10));
        side.Children.Add(_hex);
        if (alpha) side.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { Small(Loc.Get("ColorPickerOpacity") + " ", 0), _opacity } });
        side.Children.Add(fromScreen);
        var recent = Recent();
        if (recent.Count > 0)
        {
            side.Children.Add(Small(Loc.Get("ColorPickerRecent"), 12));
            side.Children.Add(Swatches(recent));
        }
        side.Children.Add(Small(Loc.Get("ColorPickerTheme"), 12));
        side.Children.Add(Swatches(new[] { ThemeColor.Accent, ThemeColor.Surface, ThemeColor.Menu, ThemeColor.Text, ThemeColor.Highlight, ThemeColor.TitleTab, ThemeColor.BevelShadow, ThemeColor.Attention }
            .Select(t => ThemeSpec.Format(Theme.Color(t))).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
        side.Children.Add(Small(Loc.Get("ColorPickerBasic"), 12));
        side.Children.Add(Swatches(Basic));

        var ok = new Button { Content = Loc.Get("HumaOK"), MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            Remember(Text(Chosen));
            DialogResult = true;
        };
        var cancel = new Button { Content = Loc.Get("HumaCancel"), MinWidth = 80, IsCancel = true };
        cancel.Click += (_, _) => _preview?.Invoke(_before);

        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { picker, side } });
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, cancel } });
        Content = body;
        Show(updateText: true);
        Loaded += (_, _) =>
        {
            Activate();
            _hex.Focus();
            _hex.SelectAll();
        };
    }

    /// <summary>
    /// Asks for a colour, starting from <paramref name="current"/> ("#RRGGBB", "#AARRGGBB", or
    /// anything else: then from the theme's accent). The answer as text, or null if cancelled.
    /// <paramref name="preview"/> sees each colour as it's chosen (and the one before, if cancelled).
    /// </summary>
    public static string? Ask(string? current, bool alpha = false, Action<Color>? preview = null)
    {
        var start = ThemeSpec.Parse(current) ?? Theme.Color(ThemeColor.Accent);
        var picker = new ColorPicker(start, alpha, preview);
        return picker.ShowDialog() == true ? Text(picker.Chosen) : null;
    }

    private static string Text(Color c) => ThemeSpec.Format(c);

    private void Set(Color c)
    {
        (_h, _s, _v) = ColorMath.ToHsv(c);
        _a = _alpha ? c.A : (byte)255;
        Show(updateText: !_typing);
    }

    private void Show(bool updateText)
    {
        var now = Chosen;
        _plane.Background = Solid(ColorMath.FromHsv(_h, 1, 1));
        Canvas.SetLeft(_planeMark, _s * Square - 6);
        Canvas.SetTop(_planeMark, (1 - _v) * Square - 6);
        _planeMark.Stroke = _v > 0.6 && _s < 0.4 ? Brushes.Black : Brushes.White;
        Canvas.SetLeft(_hueMark, -2);
        Canvas.SetTop(_hueMark, _h / 360 * Square - 2.5);
        var opaque = Color.FromRgb(now.R, now.G, now.B);
        _alphaFill.Fill = new LinearGradientBrush(opaque, Color.FromArgb(0, now.R, now.G, now.B), 90);
        Canvas.SetLeft(_alphaMark, -2);
        Canvas.SetTop(_alphaMark, (1 - _a / 255.0) * Square - 2.5);
        _newSwatch.Background = Solid(now);
        _opacity.Text = $"{Math.Round(_a / 255.0 * 100)} %";
        if (updateText)
        {
            _typing = true;
            _hex.Text = Text(now);
            _typing = false;
        }
        _preview?.Invoke(now);
    }

    /// <summary>Pointing and dragging on a picker's area sets what it stands for.</summary>
    private void Drag(Canvas area, Action<Point> set)
    {
        void At(MouseEventArgs e)
        {
            set(e.GetPosition(area));
            Show(updateText: true);
        }
        area.MouseLeftButtonDown += (_, e) =>
        {
            area.CaptureMouse();
            At(e);
        };
        area.MouseMove += (_, e) =>
        {
            if (area.IsMouseCaptured) At(e);
        };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();
        area.Cursor = Cursors.Cross;
    }

    private WrapPanel Swatches(IReadOnlyList<string> colors)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var text in colors)
        {
            if (ThemeSpec.Parse(text) is not { } c) continue;
            var swatch = new Border
            {
                Width = 20, Height = 20, Margin = new Thickness(0, 0, 4, 4), Background = Solid(c), Cursor = Cursors.Hand,
                BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), ToolTip = text,
            };
            swatch.MouseLeftButtonUp += (_, _) => Set(_alpha ? c : Color.FromRgb(c.R, c.G, c.B));
            panel.Children.Add(swatch);
        }
        return panel;
    }

    private static TextBlock Small(string text, double top = 0)
    {
        var t = new TextBlock { Text = text, Opacity = 0.75, Margin = new Thickness(0, top, 0, 3) };
        return t;
    }

    private static Border Framed(FrameworkElement inside, double left = 0) =>
        new() { Child = inside, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Grey and white squares, under what's see-through.</summary>
    private static DrawingBrush Checkers()
    {
        var brush = new DrawingBrush(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 2, 2))),
                new GeometryDrawing(Brushes.LightGray, null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 1, 1)), new RectangleGeometry(new Rect(1, 1, 1, 1)) } }),
            },
        })
        { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 12, 12), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    // ------------------------------------------------------------ colours used lately

    internal static List<string> Recent()
    {
        try
        {
            return File.Exists(RecentPath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RecentPath)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <summary>A chosen colour goes first among the recent ones (once).</summary>
    internal static List<string> WithRecent(IEnumerable<string> recent, string color) =>
        new[] { color }.Concat(recent.Where(r => !r.Equals(color, StringComparison.OrdinalIgnoreCase))).Take(MostRecent).ToList();

    private static void Remember(string color)
    {
        try
        {
            Directory.CreateDirectory(HumaPaths.DataFolder);
            File.WriteAllText(RecentPath, JsonSerializer.Serialize(WithRecent(Recent(), color)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("The recent colours couldn't be kept", ex);
        }
    }
}
