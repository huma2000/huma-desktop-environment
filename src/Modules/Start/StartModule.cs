using System.Resources;
using System.Runtime.CompilerServices;
using Start.Services;
using Start.Views;

[assembly: Huma.Core.HumaModule(typeof(Start.StartModule))]

namespace Start;

/// <summary>
/// HUMA's Start menu: the installed apps, search, power and account. It opens from the Windows key
/// (a setting away from Windows' own Start), a dock's start button, or a command.
/// </summary>
public sealed class StartModule : IHumaModule
{
    private StartMenu? _menu;

    public string Id => "start";

    public void Start(HumaContext context)
    {
        _menu = new StartMenu(new StartStore(), context.Ui);
        _menu.Start();
        var menu = _menu;
        HumaShortcuts.Register(new HumaShortcut("start.open", () => Loc.Get("StartPageTitle"), () => Loc.Get("StartShortcutTitle"),
            () => menu.Settings.Hotkey,
            keys =>
            {
                menu.Settings.Hotkey = keys;
                menu.Apply();
            },
            () => menu.HotkeyWorks, menu.PauseHotkey));
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_menu is { } menu)
            yield return new SettingsPage(StartPanel.PageId, Loc.Get("StartPageTitle"), () => new StartPanel(menu));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister("start.");
        _menu?.Dispose();
        _menu = null;
    }
}

/// <summary>Registers the module's interface text with HUMA's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class StartStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Start.Resources.Strings", typeof(StartStrings).Assembly));
#pragma warning restore CA2255
}
