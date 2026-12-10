using System.Resources;
using System.Runtime.CompilerServices;
using Radial.Services;
using Radial.Views;

[assembly: Huma.Core.HumaModule(typeof(Radial.RadialModule))]

namespace Radial;

/// <summary>
/// HUMA's radial menu: a ring of actions around the mouse pointer, opened by holding a mouse button,
/// a shortcut or a command. Nothing opens it until one is chosen (Settings → Radial menu), so
/// turning the module on changes nothing.
/// </summary>
public sealed class RadialModule : IHumaModule
{
    private RadialController? _menu;

    public string Id => "radial";

    public void Start(HumaContext context)
    {
        _menu = new RadialController(new RadialStore(), context.Ui);
        _menu.Start();
        var menu = _menu;
        HumaShortcuts.Register(new HumaShortcut("radial.open", () => Loc.Get("RadialPageTitle"), () => Loc.Get("RadialShortcutTitle"),
            () => menu.Settings.Hotkey,
            keys =>
            {
                menu.Settings.Hotkey = keys;
                menu.Apply();
            },
            () => string.IsNullOrWhiteSpace(menu.Settings.Hotkey) || menu.HotkeyWorks, menu.PauseHotkey));
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_menu is { } menu)
            yield return new SettingsPage(RadialPanel.PageId, Loc.Get("RadialPageTitle"), () => new RadialPanel(menu));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister("radial.");
        _menu?.Dispose();
        _menu = null;
    }
}

/// <summary>Registers the module's interface text with HUMA's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class RadialStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Radial.Resources.Strings", typeof(RadialStrings).Assembly));
#pragma warning restore CA2255
}
