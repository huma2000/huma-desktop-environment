using System.Windows.Controls;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Views;

/// <summary>Where a new dock goes: the choices "Add a dock" asks with, in the settings and in a dock's menu.</summary>
internal static class DockPlaces
{
    /// <summary>The places of the only screen, or a submenu of them for each; an edge with a dock already says so.</summary>
    public static void Fill(ItemsControl menu, DockManager manager)
    {
        var screens = DisplaySetup.Current().Monitors;
        if (screens.Count <= 1)
        {
            FillScreen(menu, manager, null);
            return;
        }
        // The main screen first, by no name (as docks keep it: it stays the main one when screens change).
        var number = 0;
        var listed = screens.Select(s => (Screen: s, Number: ++number)).OrderBy(s => s.Screen.IsPrimary ? 0 : 1).ToList();
        foreach (var (screen, n) in listed)
        {
            var item = new MenuItem { Header = ScreenName(screen, n) };
            FillScreen(item, manager, screen.IsPrimary ? null : screen.Device);
            menu.Items.Add(item);
        }
    }

    /// <summary>
    /// What a screen is called: the main one by that, the others by Windows' number for them (the one
    /// Windows' display settings show, from the device's name), else by their place in the list.
    /// </summary>
    public static string ScreenName(MonitorInfo screen, int place) =>
        screen.IsPrimary ? Loc.Get("DockScreenPrimary") : Loc.Format("DockScreenN", WindowsNumber(screen.Device) ?? place);

    /// <summary>The number at the end of a screen's device name (\\.\DISPLAY2: 2).</summary>
    internal static int? WindowsNumber(string device)
    {
        var digits = new string(device.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return int.TryParse(digits, out var n) && n > 0 ? n : null;
    }

    private static void FillScreen(ItemsControl menu, DockManager manager, string? monitor)
    {
        foreach (var (key, edge) in new[] { ("DockEdgeBottom", DockEdge.Bottom), ("DockEdgeTop", DockEdge.Top), ("DockEdgeLeft", DockEdge.Left), ("DockEdgeRight", DockEdge.Right) })
        {
            var taken = manager.Config.Docks.Any(d => !d.Floating && d.Monitor == monitor && d.Edge == edge);
            var item = new MenuItem { Header = taken ? Loc.Format("DockPlaceTaken", Loc.Get(key)) : Loc.Get(key) };
            item.Click += (_, _) => manager.AddDock(monitor, edge);
            menu.Items.Add(item);
        }
        menu.Items.Add(new System.Windows.Controls.Separator());
        foreach (var (key, edge) in new[] { ("DockFloatAcross", DockEdge.Bottom), ("DockFloatUpright", DockEdge.Right) })
        {
            var item = new MenuItem { Header = Loc.Get(key) };
            item.Click += (_, _) => manager.AddDock(monitor, edge, floating: true);
            menu.Items.Add(item);
        }
    }
}
