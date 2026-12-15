using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Placing.Services;

namespace Placing.Views;

/// <summary>
/// The layouts to choose a window's place from (Windows 11's snap layouts): halves, thirds, two
/// thirds and a third, quarters, top and bottom, the whole screen and the middle. Each layout is
/// drawn as its parts; clicking a part puts the window there. Opened on the window's maximize
/// button (never taking the focus from it) or by a key (then Esc closes it too).
/// </summary>
internal sealed class LayoutPicker : Window
{
    private readonly IntPtr _target;
    private IntPtr _hwnd;

    /// <summary>The layouts: columns' shares, rows' shares, and each part (column, row, spans, placement).</summary>
    private static readonly (double[] Cols, double[] Rows, (int C, int R, int CS, int RS, Placement P)[] Parts)[] Layouts =
    [
        ([1, 1], [1], [(0, 0, 1, 1, Placement.LeftHalf), (1, 0, 1, 1, Placement.RightHalf)]),
        ([1, 1, 1], [1], [(0, 0, 1, 1, Placement.LeftThird), (1, 0, 1, 1, Placement.CenterThird), (2, 0, 1, 1, Placement.RightThird)]),
        ([2, 1], [1], [(0, 0, 1, 1, Placement.LeftTwoThirds), (1, 0, 1, 1, Placement.RightThird)]),
        ([1, 2], [1], [(0, 0, 1, 1, Placement.LeftThird), (1, 0, 1, 1, Placement.RightTwoThirds)]),
        ([1, 1], [1, 1], [(0, 0, 1, 1, Placement.TopLeft), (1, 0, 1, 1, Placement.TopRight), (0, 1, 1, 1, Placement.BottomLeft), (1, 1, 1, 1, Placement.BottomRight)]),
        ([1], [1, 1], [(0, 0, 1, 1, Placement.TopHalf), (0, 1, 1, 1, Placement.BottomHalf)]),
        ([1, 2, 1], [1, 2, 1], [(1, 1, 1, 1, Placement.Center)]),
        ([1], [1], [(0, 0, 1, 1, Placement.Maximize)]),
    ];

    public LayoutPicker(IntPtr target, bool keyboard)
    {
        _target = target;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = keyboard;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "HUMA layouts";
        SetResourceReference(FontFamilyProperty, "Huma.FontFamily");

        var tiles = new WrapPanel { Width = 4 * 112 };
        foreach (var layout in Layouts) tiles.Children.Add(Tile(layout));
        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = tiles, Margin = new Thickness(8) };
        frame.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        frame.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        frame.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerPopup");
        frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.3 };
        Content = frame;
        System.Windows.Automation.AutomationProperties.SetName(this, Loc.Get("PlacingPickerTitle"));

        if (keyboard)
        {
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            Deactivated += (_, _) => { if (IsVisible) Close(); };
        }
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            if (keyboard) return;
            var ex = GetWindowLongPtr(_hwnd, -20).ToInt64();
            SetWindowLongPtr(_hwnd, -20, new IntPtr(ex | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */));
        };
    }

    private FrameworkElement Tile((double[] Cols, double[] Rows, (int C, int R, int CS, int RS, Placement P)[] Parts) layout)
    {
        var grid = new Grid { Width = 96, Height = 60, Margin = new Thickness(8) };
        foreach (var c in layout.Cols) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c, GridUnitType.Star) });
        foreach (var r in layout.Rows) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r, GridUnitType.Star) });
        foreach (var (c, r, cs, rs, placement) in layout.Parts)
        {
            var part = new Button { Margin = new Thickness(2), Cursor = Cursors.Hand, Focusable = true, Template = PartTemplate() };
            part.SetResourceReference(BackgroundProperty, "Huma.MenuSeparator");
            part.SetResourceReference(BorderBrushProperty, "Huma.MenuDisabled");
            var name = Loc.Get("PlacingPlace" + placement);
            part.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(part, name);
            part.MouseEnter += (_, _) => part.SetResourceReference(BackgroundProperty, "Huma.Accent");
            part.MouseLeave += (_, _) => part.SetResourceReference(BackgroundProperty, "Huma.MenuSeparator");
            part.Click += (_, _) => Choose(placement);
            Grid.SetColumn(part, c);
            Grid.SetRow(part, r);
            Grid.SetColumnSpan(part, cs);
            Grid.SetRowSpan(part, rs);
            grid.Children.Add(part);
        }
        // The middle: the screen around the part, drawn faintly.
        if (layout.Parts.Length == 1 && layout.Parts[0].P == Placement.Center)
        {
            var screen = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), IsHitTestVisible = false };
            screen.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuDisabled");
            Grid.SetColumnSpan(screen, 3);
            Grid.SetRowSpan(screen, 3);
            grid.Children.Insert(0, screen);
        }
        return grid;
    }

    private static ControlTemplate PartTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private void Choose(Placement placement)
    {
        Close();
        if (!IsWindow(_target)) return;
        WindowPlacer.Place(_target, placement);
        WindowApps.Activate(_target);
    }

    /// <summary>Shown with its top middle at (x, y) (screen pixels), kept inside that screen's work area.</summary>
    public void ShowAt(int x, int y)
    {
        Show();
        GetWindowRect(_hwnd, out var r);
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        var work = Screens.At(x, y).Work;
        var left = Math.Clamp(x - width / 2, work.Left, Math.Max(work.Left, work.Right - width));
        var top = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height));
        SetWindowPos(_hwnd, new IntPtr(-1), left, top, 0, 0, 0x0001 /* NOSIZE */ | (ShowActivated ? 0u : 0x0010 /* NOACTIVATE */));
        if (ShowActivated) Activate();
    }

    /// <summary>The picker's rectangle on the screen (pixels).</summary>
    public Huma.Core.Native.WindowFrames.RECT Bounds
    {
        get
        {
            GetWindowRect(_hwnd, out var r);
            return r;
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Huma.Core.Native.WindowFrames.RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
}
