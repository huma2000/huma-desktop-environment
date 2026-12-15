using System.Resources;
using System.Runtime.CompilerServices;
using Desktops.Services;
using Desktops.Views;

[assembly: Huma.Core.HumaModule(typeof(Desktops.DesktopsModule))]

namespace Desktops;

/// <summary>
/// Desktops and app sets (v0.35): naming the desktops, apps that always open on one desktop, and
/// sets of apps opened together in their places (with PowerToys Workspaces offered as actions).
/// Windows' desktops beside Explorer, HDE's own as the shell. Turned off, none of it is loaded:
/// no window hook, no actions, no watching PowerToys' file.
/// </summary>
public sealed class DesktopsModule : IHumaModule
{
    public string Id => "desktops";

    public void Start(HumaContext context)
    {
        AppDesktopRules.Start(context.Ui); // the window hook only while there are rules
        AppSets.Start(context.Ui); // each set an action and a shortcut; PowerToys' workspaces too
        LastSession.Start(context.Ui); // the apps open at the last sign-out, if wanted
    }

    /// <summary>Signing out: the open apps saved, to reopen at the next sign-in (if wanted).</summary>
    public void OnSessionEnding() => LastSession.Save();

    public IEnumerable<SettingsPage> SettingsPages()
    {
        yield return new SettingsPage(DesktopsPage.PageId, Loc.Get("DesktopsTitle"), () => new DesktopsPage());
    }

    public void Stop()
    {
        LastSession.Stop();
        AppSets.Stop();
        AppDesktopRules.Stop();
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class DesktopsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Desktops.Resources.Strings", typeof(DesktopsStrings).Assembly));
#pragma warning restore CA2255
}
