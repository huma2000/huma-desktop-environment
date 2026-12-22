using System.Resources;
using System.Runtime.CompilerServices;
using MagicDungeons.Services;
using MagicDungeons.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicDungeons.MagicDungeonsModule))]

namespace MagicDungeons;

/// <summary>
/// HDE's side of Magic dungeons: its settings page and its part of the welcome. Locking itself is
/// the PC's: the guard (a service, src/Huma.DungeonGuard), the launchers left in place of locked
/// programs, and Huma.exe's prompt, which all work whether this module is on or off. Turned off,
/// only the page goes. Nothing runs in the background.
/// </summary>
public sealed class MagicDungeonsModule : IHumaModule
{
    public string Id => "magicdungeons";

    public void Start(HumaContext context) { }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        yield return new SettingsPage(DungeonsPage.PageId, Loc.Get("DungeonsPageTitle"), () => new DungeonsPage(new DungeonGuard()));
    }

    /// <summary>In HDE's welcome: what it is, and that it's set up in its settings (Windows asks for an administrator there).</summary>
    public WelcomePart? Welcome() =>
        new([WelcomeKit.Step(Loc.Get("DungeonsPageTitle"), () => WelcomeKit.Page(Loc.Get("DungeonsWelcome"), WelcomeKit.Hint(Loc.Get("DungeonsIntro"))))], () => { });

    public void Stop() { }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class MagicDungeonsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicDungeons.Resources.Strings", typeof(MagicDungeonsStrings).Assembly));
#pragma warning restore CA2255
}
