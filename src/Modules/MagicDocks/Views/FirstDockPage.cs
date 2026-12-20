using System.Windows;
using System.Windows.Controls;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>
/// The first dock's page in HDE's welcome: its edge and where on it, its length and icon size,
/// whether it hides by itself and whether it takes the place of Windows' taskbar. The dock on the
/// screen stays in view and follows each choice (all but the taskbar, done at the end); a welcome closed without
/// finishing leaves it as it was.
/// </summary>
internal static class FirstDockPage
{
    public static WelcomePart Part(DockManager manager, DockSettings dock)
    {
        var before = (dock.Edge, dock.Align, dock.Along, dock.FullEdge, dock.LengthPercent, dock.IconSize, dock.Mode);
        CheckBox? taskbar = null;

        void Apply()
        {
            if (manager.Config.Docks.Contains(dock)) manager.Changed(dock); // not if it was removed meanwhile
        }

        UIElement Make()
        {
            var (edgeBlock, edge) = WelcomeKit.Choice(Loc.Get("DockEdge"),
                [(Loc.Get("DockEdgeBottom"), DockEdge.Bottom), (Loc.Get("DockEdgeTop"), DockEdge.Top), (Loc.Get("DockEdgeLeft"), DockEdge.Left), (Loc.Get("DockEdgeRight"), DockEdge.Right)], dock.Edge);
            var (alignBlock, align) = WelcomeKit.Choice(Loc.Get("DockAlign"),
                [(Loc.Get("DockAlignStart"), DockAlign.Start), (Loc.Get("DockAlignCenter"), DockAlign.Center), (Loc.Get("DockAlignEnd"), DockAlign.End)], dock.Align);
            // 0: as long as its items; -1: the whole edge, as a taskbar.
            var (lengthBlock, length) = WelcomeKit.Choice(Loc.Get("DockLength"),
                [(Loc.Get("DockLengthItems"), 0), (Loc.Format("DockLengthPercent", 50), 50), (Loc.Format("DockLengthPercent", 75), 75), (Loc.Get("DockLengthTaskbar"), -1)],
                dock.FullEdge ? -1 : dock.LengthPercent ?? 0);
            var sizeBlock = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
            sizeBlock.Children.Add(WelcomeKit.Subheading(Loc.Get("DockIconSize")));
            sizeBlock.Children.Add(DocksPanel.SizeChoice(manager, dock));
            var (hideBlock, hide) = WelcomeKit.Check(Loc.Get("WelcomeDockAutoHide"), dock.Mode == DockMode.AutoHide, Loc.Get("WelcomeDockAutoHideHint"));
            (var taskbarBlock, taskbar) = WelcomeKit.Check(Loc.Get("WelcomeDockTaskbar"), dock.HideTaskbar, Loc.Get("DockHideTaskbarHint"));

            void OnLength() => (alignBlock.IsEnabled, alignBlock.Opacity) = dock.FullEdge ? (false, 0.4) : (true, 1); // one that fills its edge has no position on it
            OnLength();
            edge.SelectionChanged += (_, _) =>
            {
                dock.Edge = WelcomeKit.Chosen(edge, dock.Edge);
                Apply();
            };
            align.SelectionChanged += (_, _) =>
            {
                (dock.Align, dock.Along) = (WelcomeKit.Chosen(align, dock.Align), null);
                Apply();
            };
            length.SelectionChanged += (_, _) =>
            {
                var chosen = WelcomeKit.Chosen(length, 0);
                dock.FullEdge = chosen < 0;
                dock.LengthPercent = chosen > 0 ? chosen : null;
                OnLength();
                Apply();
            };
            RoutedEventHandler hides = (_, _) =>
            {
                dock.Mode = hide.IsChecked == true ? DockMode.AutoHide : before.Mode == DockMode.AutoHide ? DockMode.Reserve : before.Mode;
                Apply();
            };
            hide.Checked += hides;
            hide.Unchecked += hides;

            var page = WelcomeKit.Page(Loc.Get("WelcomeDockText"), edgeBlock, alignBlock, lengthBlock, sizeBlock, hideBlock, taskbarBlock);
            // One that hides by itself stays out while its page is looked at, or its size would change unseen.
            page.IsVisibleChanged += (_, _) => manager.BringForward(dock, page.IsVisible);
            return page;
        }

        return new WelcomePart([WelcomeKit.Step(Loc.Get("WelcomeDockHeading"), Make)], () =>
        {
            if (taskbar is null) return; // its page was never opened: nothing to change
            dock.HideTaskbar = taskbar.IsChecked == true;
            Apply();
        })
        {
            Skipped = () =>
            {
                if (taskbar is null) return;
                (dock.Edge, dock.Align, dock.Along, dock.FullEdge, dock.LengthPercent, dock.IconSize, dock.Mode) = before;
                Apply();
            },
        };
    }
}
