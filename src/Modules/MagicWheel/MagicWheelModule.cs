using System.Resources;
using System.Runtime.CompilerServices;
using MagicWheel.Models;
using MagicWheel.Services;
using MagicWheel.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicWheel.MagicWheelModule))]

namespace MagicWheel;

/// <summary>
/// HUMA's magic wheel: a ring of actions around the mouse pointer, opened by holding a mouse button,
/// a shortcut or a command. Nothing opens it until one is chosen (Settings → Magic wheel), so
/// turning the module on changes nothing.
/// </summary>
public sealed class MagicWheelModule : IHumaModule
{
    private WheelController? _menu;

    public string Id => "magicwheel";

    private WheelStore? _store;

    /// <summary>The settings read while HDE gets ready.</summary>
    public void Prepare() => (_store = new WheelStore()).ReadAhead();

    public void Start(HumaContext context)
    {
        _menu = new WheelController(_store ??= new WheelStore(), context.Ui);
        _menu.Start();
        var menu = _menu;
        HumaShortcuts.Register(new HumaShortcut("magicwheel.open", () => Loc.Get("WheelPageTitle"), () => Loc.Get("WheelShortcutTitle"),
            () => menu.Settings.Hotkey,
            keys =>
            {
                menu.Settings.Hotkey = keys;
                menu.Apply();
            },
            () => string.IsNullOrWhiteSpace(menu.Settings.Hotkey) || menu.HotkeyWorks, menu.PauseHotkey));
    }

    /// <summary>In HDE's welcome: which mouse button opens the wheel. Works whether the module runs yet or not.</summary>
    public WelcomePart? Welcome()
    {
        var running = _menu;
        var store = new WheelStore();
        var settings = running?.Settings ?? store.Load();
        var (buttonBlock, button) = WelcomeKit.Choice(Loc.Get("WheelButtonLabel"),
            [(Loc.Get("WheelButtonMiddle"), WheelButton.Middle), (Loc.Get("WheelButtonX1"), WheelButton.X1), (Loc.Get("WheelButtonX2"), WheelButton.X2),
             (Loc.Get("WheelButtonRight"), WheelButton.Right), (Loc.Get("WheelButtonNone"), WheelButton.None)],
            settings.Button, Loc.Get("WheelButtonHint"));
        var (penBlock, pen) = WelcomeKit.Check(Loc.Get("WheelPenTouch"), settings.PenTouch, Loc.Get("WheelPenTouchHint"));
        return new WelcomePart(
            [WelcomeKit.Step(Loc.Get("WheelPageTitle"), () => WelcomeKit.Page(Loc.Get("WheelWelcome"), buttonBlock, penBlock))],
            () =>
            {
                settings.Button = WelcomeKit.Chosen(button, settings.Button);
                settings.PenTouch = pen.IsChecked == true;
                if (running is not null) running.Apply();
                else store.Save(settings);
            });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_menu is { } menu)
            yield return new SettingsPage(WheelPanel.PageId, Loc.Get("WheelPageTitle"), () => new WheelPanel(menu));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister("magicwheel.");
        _menu?.Dispose();
        _menu = null;
    }
}

/// <summary>Registers the module's interface text with HUMA's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class MagicWheelStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicWheel.Resources.Strings", typeof(MagicWheelStrings).Assembly));
#pragma warning restore CA2255
}
