using System.Resources;
using System.Runtime.CompilerServices;
using MagicSets.Services;
using MagicSets.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicSets.MagicSetsModule))]

namespace MagicSets;

/// <summary>
/// Magic sets: several apps opened together, each window in its place, size, screen and desktop,
/// saved from the windows open now (with PowerToys Workspaces offered as actions too), and the apps
/// open at sign-out reopened at the next sign-in, if wanted. Turned off, none of it is loaded: no
/// actions, no watching PowerToys' file.
/// </summary>
public sealed class MagicSetsModule : IHumaModule
{
    public string Id => "magicsets";

    public void Start(HumaContext context)
    {
        AppSets.Start(context.Ui); // each set an action and a shortcut; PowerToys' workspaces too
        LastSession.Start(context.Ui); // the apps open at the last sign-out, if wanted
    }

    /// <summary>Signing out: the open apps saved, to reopen at the next sign-in (if wanted).</summary>
    public void OnSessionEnding() => LastSession.Save();

    /// <summary>In HDE's welcome: what app sets are, and whether the last session's apps reopen at sign-in.</summary>
    public WelcomePart? Welcome()
    {
        var plans = DesktopPlans.Current;
        var (reopenBlock, reopen) = WelcomeKit.Check(Loc.Get("SetsReopen"), plans.ReopenLastSession, Loc.Get("SetsReopenHint"));
        return new WelcomePart(
            [WelcomeKit.Step(Loc.Get("SetsTitle"), () => WelcomeKit.Page(Loc.Get("SetsWelcome"), reopenBlock))],
            () =>
            {
                if (plans.ReopenLastSession == (reopen.IsChecked == true)) return;
                plans.ReopenLastSession = reopen.IsChecked == true;
                if (!plans.ReopenLastSession) plans.LastSession = null;
                DesktopPlans.Save();
            });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        yield return new SettingsPage(MagicSetsPage.PageId, Loc.Get("SetsTitle"), () => new MagicSetsPage());
    }

    public void Stop()
    {
        LastSession.Stop();
        AppSets.Stop();
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class MagicSetsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicSets.Resources.Strings", typeof(MagicSetsStrings).Assembly));
#pragma warning restore CA2255
}
