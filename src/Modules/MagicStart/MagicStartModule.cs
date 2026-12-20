using System.Resources;
using System.Runtime.CompilerServices;
using MagicStart.Models;
using MagicStart.Services;
using MagicStart.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicStart.MagicStartModule))]

namespace MagicStart;

/// <summary>
/// HUMA's Start menu: the installed apps, search, power and account. It opens from the Windows key
/// (a setting away from Windows' own Start), a dock's start button, or a command.
/// </summary>
public sealed class MagicStartModule : IHumaModule
{
    private StartMenu? _menu;

    public string Id => "magicstart";

    private StartStore? _store;

    /// <summary>The settings read while HDE gets ready.</summary>
    public void Prepare() => (_store = new StartStore()).ReadAhead();

    public void Start(HumaContext context)
    {
        _menu = new StartMenu(_store ??= new StartStore(), context.Ui);
        _menu.Start();
        var menu = _menu;
        HumaShortcuts.Register(new HumaShortcut("magicstart.open", () => Loc.Get("StartPageTitle"), () => Loc.Get("StartShortcutTitle"),
            () => menu.Settings.Hotkey,
            keys =>
            {
                menu.Settings.Hotkey = keys;
                menu.Apply();
            },
            () => menu.HotkeyWorks, menu.PauseHotkey));
    }

    /// <summary>In HDE's welcome: whether the Windows key opens HDE's Start, how it opens and how the apps show. Works whether the module runs yet or not.</summary>
    public WelcomePart? Welcome()
    {
        var running = _menu;
        var store = new StartStore();
        var settings = running?.Settings ?? store.Load();
        var (keyBlock, key) = WelcomeKit.Check(Loc.Get("StartWindowsKey"), settings.WindowsKey, Loc.Get("StartWindowsKeyHint"));
        var (styleBlock, style) = WelcomeKit.Choice(Loc.Get("StartStyleLabel"),
            [(Loc.Get("StartStyleAutomatic"), StartStyle.Automatic), (Loc.Get("StartStyleFull"), StartStyle.Full), (Loc.Get("StartStyleCascading"), StartStyle.Cascading)], settings.Style);
        var (placeBlock, place) = WelcomeKit.Choice(Loc.Get("StartPlaceLabel"),
            [(Loc.Get("StartPlaceCenter"), StartPlace.Center), (Loc.Get("StartPlaceLeft"), StartPlace.Left), (Loc.Get("StartPlaceRight"), StartPlace.Right)], settings.Place);
        var (viewBlock, view) = WelcomeKit.Choice(Loc.Get("StartViewLabel"),
            [(Loc.Get("StartViewList"), StartView.List), (Loc.Get("StartViewGrid"), StartView.Grid)], settings.View);
        return new WelcomePart(
            [WelcomeKit.Step(Loc.Get("StartPageTitle"), () => WelcomeKit.Page(Loc.Get("StartWelcome"), keyBlock, styleBlock, placeBlock, viewBlock))],
            () =>
            {
                settings.WindowsKey = key.IsChecked == true;
                settings.Style = WelcomeKit.Chosen(style, settings.Style);
                settings.Place = WelcomeKit.Chosen(place, settings.Place);
                settings.View = WelcomeKit.Chosen(view, settings.View);
                if (running is not null) running.Apply();
                else store.Save(settings);
            });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_menu is { } menu)
            yield return new SettingsPage(StartPanel.PageId, Loc.Get("StartPageTitle"), () => new StartPanel(menu));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister("magicstart.");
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
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicStart.Resources.Strings", typeof(StartStrings).Assembly));
#pragma warning restore CA2255
}
