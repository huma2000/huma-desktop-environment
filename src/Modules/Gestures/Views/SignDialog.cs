using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Gestures.Models;
using Gestures.Services;

namespace Gestures.Views;

/// <summary>Draw a sign with the mouse (left button held) to record it; its strokes are shown as arrows.</summary>
internal sealed class SignDialog : Window
{
    private readonly Canvas _pad = new() { Background = Brushes.Transparent, Height = 260, ClipToBounds = true, Cursor = Cursors.Cross };
    private readonly Polyline _line = new() { StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock _result = new() { FontSize = 22, Margin = new Thickness(0, 8, 0, 0), MinHeight = 32 };
    private readonly Button _ok;
    private StrokeRecognizer _strokes = new();
    private bool _drawing;

    private SignDialog()
    {
        Title = Loc.Get("GesturesDrawTitle");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        _line.SetResourceReference(Shape.StrokeProperty, "Huma.Accent");
        _pad.Children.Add(_line);

        var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        panel.Children.Add(new TextBlock { Text = Loc.Get("GesturesDrawHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _pad };
        frame.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuForeground");
        panel.Children.Add(frame);
        panel.Children.Add(_result);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        _ok = new Button { Content = Loc.Get("HumaOK"), MinWidth = 80, IsDefault = true, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
        _ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(_ok);
        buttons.Children.Add(new Button { Content = Loc.Get("HumaCancel"), MinWidth = 80, IsCancel = true });
        panel.Children.Add(buttons);
        Content = panel;

        _pad.MouseLeftButtonDown += (_, e) =>
        {
            _drawing = true;
            _pad.CaptureMouse();
            _line.Points.Clear();
            _strokes = new StrokeRecognizer();
            Add(e.GetPosition(_pad));
        };
        _pad.MouseMove += (_, e) => { if (_drawing) Add(e.GetPosition(_pad)); };
        _pad.MouseLeftButtonUp += (_, _) =>
        {
            if (!_drawing) return;
            _drawing = false;
            _pad.ReleaseMouseCapture();
            Strokes = _strokes.Strokes;
            var valid = GestureSettings.StrokesValid(Strokes);
            _result.Text = valid ? StrokeRecognizer.Arrows(Strokes!) : Loc.Get(string.IsNullOrEmpty(Strokes) ? "GesturesDrawTooSmall" : "GesturesDrawTooMany");
            _ok.IsEnabled = valid;
        };
    }

    public string? Strokes { get; private set; }

    private void Add(Point at)
    {
        _line.Points.Add(at);
        _strokes.Add(at.X, at.Y);
        if (GestureSettings.StrokesValid(_strokes.Strokes)) _result.Text = StrokeRecognizer.Arrows(_strokes.Strokes!);
    }

    /// <summary>The strokes of a sign the user draws; null if they cancelled.</summary>
    public static string? Record(Window? owner)
    {
        var dialog = new SignDialog { Owner = owner };
        if (owner is null) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true ? dialog.Strokes : null;
    }
}
