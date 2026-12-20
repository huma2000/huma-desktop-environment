using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Huma.Core;

/// <summary>
/// Scrolling with a finger, as everywhere in Windows: whatever scrolls in HDE's windows follows the
/// finger and glides on. WPF leaves this off unless each scrolling area asks for it; here they all
/// do, whoever made them, the moment they're touched and only in the directions they have more to
/// show in, so the finger always moves the innermost one that can move. A finger going the other way
/// still works a slider or drags an item, and a tap is still a click.
/// </summary>
public static class TouchScroll
{
    private static bool _on;

    /// <summary>Set by us, so it may change at the next touch; one set by the window's own code is left alone.</summary>
    private static readonly DependencyProperty OursProperty = DependencyProperty.RegisterAttached("Ours", typeof(bool), typeof(TouchScroll));

    /// <summary>Set on what a finger drags in any direction (a row taken to another place): nothing scrolls then.</summary>
    public static readonly DependencyProperty DragsProperty = DependencyProperty.RegisterAttached("Drags", typeof(bool), typeof(TouchScroll));

    public static void SetDrags(DependencyObject view, bool drags) => view.SetValue(DragsProperty, drags);

    /// <summary>For every window of the process, from now on. Once only.</summary>
    public static void Start()
    {
        if (_on) return;
        _on = true;
        // On its way in to what was touched, so before any of them decides whether it's theirs.
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewTouchDownEvent, new EventHandler<TouchEventArgs>((sender, e) => Prepare((ScrollViewer)sender!, e.OriginalSource as DependencyObject)), handledEventsToo: true);
        // At the end, WPF pushes the whole window along with the finger. HDE's (docks, gardens, menus) stay where they are.
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.ManipulationBoundaryFeedbackEvent, new EventHandler<ManipulationBoundaryFeedbackEventArgs>((_, e) => e.Handled = true));
    }

    private static void Prepare(ScrollViewer viewer, DependencyObject? touched)
    {
        if (!(bool)viewer.GetValue(OursProperty) && DependencyPropertyHelper.GetValueSource(viewer, ScrollViewer.PanningModeProperty).BaseValueSource != BaseValueSource.Default) return;
        viewer.SetValue(OursProperty, true);
        viewer.PanningMode = OnScrollBar(touched, viewer) ? PanningMode.None
            : For(viewer.ScrollableWidth > 0 && viewer.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled,
                viewer.ScrollableHeight > 0 && viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled);
    }

    internal static PanningMode For(bool across, bool down) => (across, down) switch
    {
        (true, true) => PanningMode.Both,
        (true, false) => PanningMode.HorizontalOnly,
        (false, true) => PanningMode.VerticalOnly,
        _ => PanningMode.None, // nothing to show: the finger is for what's around it
    };

    /// <summary>A scroll bar is moved by its own thumb, and some things are dragged (<see cref="DragsProperty"/>).</summary>
    private static bool OnScrollBar(DependencyObject? at, ScrollViewer viewer)
    {
        for (; at is not null && at != viewer; at = at is Visual or Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is ScrollBar || (bool)at.GetValue(DragsProperty)) return true;
        return false;
    }
}
