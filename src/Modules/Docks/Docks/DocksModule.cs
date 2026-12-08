using System.Resources;
using System.Runtime.CompilerServices;
using Docks.Services;
using Docks.Views;

[assembly: Huma.Core.HumaModule(typeof(Docks.DocksModule))]

namespace Docks;

/// <summary>
/// HUMA's docks: bars of programs, files and actions on any edge of any screen. There are none until
/// the user adds one (Settings → Docks), so turning the module on changes nothing on screen.
/// </summary>
public sealed class DocksModule : IHumaModule
{
    private DockManager? _manager;

    public string Id => "docks";

    public void Start(HumaContext context)
    {
        _manager = new DockManager(new DocksStore());
        _manager.Start();
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_manager is { } manager)
            yield return new SettingsPage(DocksPanel.PageId, Loc.Get("DockPageTitle"), () => new DocksPanel(manager));
    }

    public void Stop()
    {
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
