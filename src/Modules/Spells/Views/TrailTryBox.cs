using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Spells.Models;

namespace Spells.Views;

/// <summary>
/// A box to try a trail style in: drawing in it with the left button shows the trail as a spell
/// would. On the Spells page and in HDE's welcome.
/// </summary>
internal sealed class TrailTryBox : Border
{
    private readonly TrailPainter _painter = new();
    private readonly TextBlock _hint = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6, IsHitTestVisible = false };

    public TrailTryBox(TrailStyle look)
    {
        _painter.Look = look;
        _hint.Text = Loc.Get("SpellsTrailTry");
        var area = new Grid { ClipToBounds = true };
        area.Children.Add(_hint);
        area.Children.Add(_painter);
        Child = area;
        Height = 140;
        MaxWidth = 560;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Margin = new Thickness(0, 4, 0, 8);
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Cursor = System.Windows.Input.Cursors.Pen;
        SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        SetResourceReference(BorderBrushProperty, "Huma.InputBorder");
        System.Windows.Automation.AutomationProperties.SetName(this, _hint.Text);
        Loaded += (_, _) => { if (TryFindResource("Huma.Accent") is SolidColorBrush accent) _painter.Accent = accent.Color; };
        MouseLeftButtonDown += (_, e) =>
        {
            CaptureMouse();
            _hint.Visibility = Visibility.Collapsed;
            _painter.Reset();
            _painter.Add(e.GetPosition(area));
        };
        MouseMove += (_, e) => { if (IsMouseCaptured) _painter.Add(e.GetPosition(area)); };
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
    }

    /// <summary>Another style: what was drawn goes, the hint comes back.</summary>
    public TrailStyle Look
    {
        get => _painter.Look;
        set
        {
            _painter.Look = value;
            _painter.Reset();
            _hint.Visibility = Visibility.Visible;
        }
    }
}
