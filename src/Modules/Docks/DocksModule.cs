using System.Resources;
using System.Runtime.CompilerServices;
using Docks.Models;
using Docks.Services;
using Docks.Views;

[assembly: Huma.Core.HumaModule(typeof(Docks.DocksModule))]

namespace Docks;

/// <summary>
/// HUMA's docks: bars of programs, files and actions on any edge of any screen. A new install starts
/// with one laid out as a taskbar (see <see cref="DockManager.FirstDock"/>); the user adds the rest (Settings → Docks).
/// </summary>
public sealed class DocksModule : IHumaModule
{
    private DockManager? _manager;

    public string Id => "docks";

    public int? RunWithoutUi(string[] args)
    {
        if (!args.Contains(TaskbarHider.WatchdogArgument)) return null;
        TaskbarHider.RunWatchdog(args);
        return 0;
    }

    public void AfterExit() => TaskbarHider.Recover();

    public void Uninstall() => TaskbarHider.Recover();

    public void Start(HumaContext context)
    {
        TaskbarHider.Recover(); // HUMA ended before without giving it back (and its watchdog couldn't)
        _manager = new DockManager(new DocksStore());
        if (HumaPaths.FirstStart) _manager.AddFirstDock();
        _manager.Start();
        var manager = _manager;
        HumaShortcuts.Register(new HumaShortcut("docks.bringForward", () => Loc.Get("DocksHeading"), () => Loc.Get("DockBringForward"),
            () => manager.Config.BringForwardKeys, manager.SetBringForwardKeys, () => manager.BringForwardWorks, manager.FollowBringForward));
    }

    /// <summary>In HDE's welcome: where the first dock goes, and whether it takes the place of Windows' taskbar.</summary>
    public WelcomePart? Welcome()
    {
        if (_manager is not { } manager || manager.Config.Docks.Count != 1) return null;
        var dock = manager.Config.Docks[0];
        var place = new System.Windows.Controls.ComboBox { MinWidth = 220, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new System.Windows.Thickness(0, 4, 0, 14) };
        foreach (var (key, edge) in new[] { ("DockEdgeBottom", DockEdge.Bottom), ("DockEdgeTop", DockEdge.Top), ("DockEdgeLeft", DockEdge.Left), ("DockEdgeRight", DockEdge.Right) })
        {
            var item = new System.Windows.Controls.ComboBoxItem { Content = Loc.Get(key), Tag = edge };
            place.Items.Add(item);
            if (edge == dock.Edge) place.SelectedItem = item;
        }
        var hideTaskbar = new System.Windows.Controls.CheckBox { Content = Loc.Get("WelcomeDockTaskbar"), IsChecked = dock.HideTaskbar };
        return new WelcomePart(new[]
        {
            new WelcomeStep(Loc.Get("WelcomeDockHeading"), () =>
            {
                var page = new System.Windows.Controls.StackPanel();
                foreach (var p in Loc.Get("WelcomeDockText").Split("\n\n"))
                    page.Children.Add(new System.Windows.Controls.TextBlock { Text = p, TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new System.Windows.Thickness(0, 0, 0, 10) });
                foreach (var c in new System.Windows.FrameworkElement[] { place, hideTaskbar })
                    if (c.Parent is System.Windows.Controls.Panel old) old.Children.Remove(c); // made once: Back keeps the choices
                page.Children.Add(new System.Windows.Controls.TextBlock { Text = Loc.Get("DockEdge"), FontWeight = System.Windows.FontWeights.SemiBold });
                page.Children.Add(place);
                page.Children.Add(hideTaskbar);
                page.Children.Add(new System.Windows.Controls.TextBlock { Text = Loc.Get("DockHideTaskbarHint"), Opacity = 0.7, TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new System.Windows.Thickness(22, 2, 0, 0) });
                return page;
            }),
        }, () =>
        {
            if (!manager.Config.Docks.Contains(dock)) return; // removed meanwhile
            dock.Edge = (place.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as DockEdge? ?? dock.Edge;
            dock.HideTaskbar = hideTaskbar.IsChecked == true;
            manager.Changed(dock);
        });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_manager is { } manager)
            yield return new SettingsPage(DocksPanel.PageId, Loc.Get("DockPageTitle"), () => new DocksPanel(manager));
    }

    public void FollowTheme() => _manager?.FollowTheme();

    public void Stop()
    {
        HumaShortcuts.Unregister("docks.");
        _manager?.Dispose();
        _manager = null;
    }
}

/// <summary>Registers the module's interface text with HUMA's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class DocksStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Docks.Resources.Strings", typeof(DocksStrings).Assembly));
#pragma warning restore CA2255
}
