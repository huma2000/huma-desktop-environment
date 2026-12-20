using System.Resources;
using System.Runtime.CompilerServices;
using MagicDocks.Models;
using MagicDocks.Services;
using MagicDocks.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicDocks.MagicDocksModule))]

namespace MagicDocks;

/// <summary>
/// HUMA's docks: bars of programs, files and actions on any edge of any screen. A new install starts
/// with one laid out as a taskbar (see <see cref="DockManager.FirstDock"/>); the user adds the rest (Settings → Docks).
/// </summary>
public sealed class MagicDocksModule : IHumaModule
{
    private DockManager? _manager;

    public string Id => "magicdocks";

    public int? RunWithoutUi(string[] args)
    {
        if (!args.Contains(TaskbarHider.WatchdogArgument)) return null;
        TaskbarHider.RunWatchdog(args);
        return 0;
    }

    public void AfterExit() => TaskbarHider.Recover();

    public void Uninstall() => TaskbarHider.Recover();

    private DocksStore? _store;

    /// <summary>The settings read while HDE gets ready.</summary>
    public void Prepare() => (_store = new DocksStore()).ReadAhead();

    public void Start(HumaContext context)
    {
        TaskbarHider.Recover(); // HUMA ended before without giving it back (and its watchdog couldn't)
        _manager = new DockManager(_store ??= new DocksStore());
        if (HumaPaths.FirstStart) _manager.AddFirstDock();
        _manager.Start();
        var manager = _manager;
        HumaShortcuts.Register(new HumaShortcut("magicdocks.bringForward", () => Loc.Get("DocksHeading"), () => Loc.Get("DockBringForward"),
            () => manager.Config.BringForwardKeys, manager.SetBringForwardKeys, () => manager.BringForwardWorks, manager.FollowBringForward));
    }

    /// <summary>In HDE's welcome: the first dock's place, size, whether it hides by itself, and whether it takes the place of Windows' taskbar.</summary>
    public WelcomePart? Welcome() =>
        _manager is { Config.Docks: [var dock] } manager ? FirstDockPage.Part(manager, dock) : null;

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_manager is { } manager)
            yield return new SettingsPage(DocksPanel.PageId, Loc.Get("DockPageTitle"), () => new DocksPanel(manager));
    }

    public void FollowTheme() => _manager?.FollowTheme();

    public void Stop()
    {
        HumaShortcuts.Unregister("magicdocks.");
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
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicDocks.Resources.Strings", typeof(DocksStrings).Assembly));
#pragma warning restore CA2255
}
