using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// The screens as they're set out, drawn small, with each dock where it is now: the chosen one in
/// the accent color. A click on a dock chooses it.
/// </summary>
internal sealed class DockScreenMap : Border
{
    private const double MostWidth = 560, MostHeight = 170;
    private readonly DockManager _manager;
    private readonly Action<string> _select;
    private readonly Func<string?> _selected;
    /// <summary>Docks place themselves a moment after a change: drawn once they have.</summary>
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public DockScreenMap(DockManager manager, Action<string> select, Func<string?> selected)
    {
        (_manager, _select, _selected) = (manager, select, selected);
        HorizontalAlignment = HorizontalAlignment.Left;
        Margin = new Thickness(0, 4, 0, 2);
        _soon.Tick += (_, _) =>
        {
            _soon.Stop();
            Refresh();
        };
        Unloaded += (_, _) => _soon.Stop();
    }

    public void RefreshSoon()
    {
        _soon.Stop();
        _soon.Start();
    }

    public void Refresh()
    {
        var screens = DisplaySetup.Current().Monitors;
        if (screens.Count == 0)
        {
            Child = null;
            return;
        }
        var left = screens.Min(s => s.Bounds.Left);
        var top = screens.Min(s => s.Bounds.Top);
        var width = Math.Max(1, screens.Max(s => s.Bounds.Right) - left);
        var height = Math.Max(1, screens.Max(s => s.Bounds.Bottom) - top);
        var scale = Math.Min(MostWidth / width, MostHeight / height);
        var canvas = new Canvas { Width = width * scale, Height = height * scale };

        for (var i = 0; i < screens.Count; i++)
        {
            var b = screens[i].Bounds;
            var screen = new Border
            {
                Width = Math.Max(8, b.Width * scale - 3), Height = Math.Max(8, b.Height * scale - 3), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
                Child = new TextBlock
                {
                    Text = DockPlaces.ScreenName(screens[i], i + 1),
                    Opacity = 0.6, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            screen.SetResourceReference(BorderBrushProperty, "Huma.InputBorder");
            screen.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
            Canvas.SetLeft(screen, (b.Left - left) * scale);
            Canvas.SetTop(screen, (b.Top - top) * scale);
            canvas.Children.Add(screen);
        }

        var chosen = _selected();
        foreach (var dock in _manager.Config.Docks)
        {
            if (_manager.FrameOf(dock) is not { } f) continue; // not showing now
            var mark = new Border
            {
                Width = Math.Max(5, f.Width * scale), Height = Math.Max(5, f.Height * scale), CornerRadius = new CornerRadius(2),
                Cursor = Cursors.Hand, ToolTip = dock.Name, Opacity = dock.Id == chosen ? 1 : 0.55,
            };
            mark.SetResourceReference(BackgroundProperty, dock.Id == chosen ? "Huma.Accent" : "Huma.MenuForeground");
            // Kept inside the drawing (a thin dock at the very edge would be drawn past it).
            Canvas.SetLeft(mark, Math.Clamp((f.Left - left) * scale, 0, Math.Max(0, canvas.Width - mark.Width)));
            Canvas.SetTop(mark, Math.Clamp((f.Top - top) * scale, 0, Math.Max(0, canvas.Height - mark.Height)));
            var id = dock.Id;
            mark.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _select(id);
            };
            canvas.Children.Add(mark);
        }
        Child = canvas;
    }
}
