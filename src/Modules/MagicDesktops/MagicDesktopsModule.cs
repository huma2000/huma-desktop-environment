using System.Resources;
using System.Runtime.CompilerServices;
using MagicDesktops.Services;
using MagicDesktops.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicDesktops.MagicDesktopsModule))]

namespace MagicDesktops;

/// <summary>
/// Magic desktops: naming the desktops (and, as the shell, a picture for each) and the apps that
/// always open on one desktop, in their place and size. Windows' desktops beside Explorer, HDE's own
/// as the shell. App sets are a module of their own (Magic sets). Turned off, none of it is loaded:
/// no window hook.
/// </summary>
public sealed class MagicDesktopsModule : IHumaModule
{
    public string Id => "magicdesktops";

    public void Start(HumaContext context) => WindowRules.Start(context.Ui); // the window hook only while there are rules

    /// <summary>In HDE's welcome: a name for each desktop (when they can be named here), and whether the first dock gets the desktops' widget.</summary>
    public WelcomePart? Welcome()
    {
        var desktops = VirtualDesktops.List();
        if (desktops.Count == 0) desktops.Add(new VirtualDesktops.Desktop(Guid.Empty, Loc.Format("HumaVirtualDesktopNumber", 1)));
        var canRename = VirtualDesktopControl.CanRename;
        var boxes = new List<System.Windows.Controls.TextBox>();
        var names = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(0, 4, 0, 8) };
        for (var i = 0; i < desktops.Count; i++)
        {
            var row = new System.Windows.Controls.DockPanel { Margin = new System.Windows.Thickness(0, 2, 0, 2) };
            row.Children.Add(new System.Windows.Controls.TextBlock { Text = Loc.Format("HumaVirtualDesktopNumber", i + 1), Width = 150, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            var box = new System.Windows.Controls.TextBox { Text = desktops[i].Name, Width = 240, IsEnabled = canRename, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(box, Loc.Format("HumaVirtualDesktopNumber", i + 1));
            boxes.Add(box);
            row.Children.Add(box);
            names.Children.Add(row);
        }
        var hint = WelcomeKit.Hint(Loc.Get(OwnDesktops.Running ? "DesktopsHintHde" : canRename ? "DesktopsHintWindows" : "DesktopsHintCant"));
        var (onDock, widget) = WelcomeKit.Check(Loc.Get("DesktopsWelcomeDock"), true, Loc.Get("DesktopsWelcomeDockHint"));
        onDock.Margin = new System.Windows.Thickness(0, 18, 0, 8);
        var page = WelcomeKit.Page(Loc.Get("DesktopsWelcome"), WelcomeKit.Subheading(Loc.Get("DesktopsHeading")), names, hint, onDock);
        return new WelcomePart(
            [new WelcomeStep(Loc.Get("DesktopsTitle"), () =>
            {
                onDock.Visibility = WelcomeKit.HasDock ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
                return page;
            })],
            () =>
            {
                if (widget.IsChecked == true && WelcomeKit.HasDock) ShellPanels.AddWidgetToDock?.Invoke(Huma.Core.Widgets.WidgetKind.Desktops);
                if (!canRename) return;
                for (var i = 0; i < boxes.Count; i++)
                {
                    var name = boxes[i].Text.Trim();
                    if (name == desktops[i].Name) continue;
                    if (name == Loc.Format("HumaVirtualDesktopNumber", i + 1)) name = ""; // its usual name: not named
                    VirtualDesktopControl.Rename(i, name);
                }
            });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        yield return new SettingsPage(MagicDesktopsPage.PageId, Loc.Get("DesktopsTitle"), () => new MagicDesktopsPage());
    }

    public void Stop() => WindowRules.Stop();
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class MagicDesktopsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicDesktops.Resources.Strings", typeof(MagicDesktopsStrings).Assembly));
#pragma warning restore CA2255
}
