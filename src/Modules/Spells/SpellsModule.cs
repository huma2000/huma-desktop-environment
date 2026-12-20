using System.Resources;
using System.Runtime.CompilerServices;
using Spells.Models;
using Spells.Services;
using Spells.Views;

[assembly: Huma.Core.HumaModule(typeof(Spells.SpellsModule))]

namespace Spells;

/// <summary>
/// HDE's Spells: three- and four-finger touchpad swipes and taps (as the shell at first:
/// beside Explorer, Windows does them), and signs drawn with the mouse while keys are held (off until
/// turned on). Each runs an action. Turned off, nothing of it is loaded: no hook, no touchpad reading.
/// </summary>
public sealed class SpellsModule : IHumaModule
{
    private SpellController? _controller;

    public string Id => "spells";

    private SpellStore? _store;

    /// <summary>The settings read while HDE gets ready.</summary>
    public void Prepare() => (_store = new SpellStore()).ReadAhead();

    public void Start(HumaContext context)
    {
        SpellCommands.Register();
        _controller = new SpellController(_store ??= new SpellStore(), context.Ui);
        _controller.Apply(save: false);
    }

    /// <summary>
    /// In HDE's welcome: mouse spells on or off, what casts them, the trail's style (with a box to
    /// try it) and the touchpad. Works whether the module runs yet or not: then its file is written.
    /// </summary>
    public WelcomePart? Welcome()
    {
        var running = _controller;
        var store = new SpellStore();
        var settings = running?.Settings ?? store.Load();
        var (onBlock, on) = WelcomeKit.Check(Loc.Get("SpellsMouseOn"), true, Loc.Get("SpellsMouseHint"));
        var (triggerBlock, trigger) = WelcomeKit.Choice(Loc.Get("SpellsTrigger"),
            [(Loc.Get("SpellsTriggerKeys") + " (" + settings.MouseKeys + ")", MouseTrigger.Keys), (Loc.Get("SpellsTriggerRight"), MouseTrigger.Right), (Loc.Get("SpellsTriggerMiddle"), MouseTrigger.Middle)],
            settings.MouseTrigger);
        var (trailBlock, trail) = WelcomeKit.Choice(Loc.Get("SpellsTrailStyle"),
            Enum.GetValues<TrailStyle>().Select(t => (Loc.Get("SpellsTrail" + t), t)), settings.Trail);
        var tryBox = new TrailTryBox(settings.Trail);
        trail.SelectionChanged += (_, _) => tryBox.Look = WelcomeKit.Chosen(trail, settings.Trail);
        var (touchBlock, touch) = WelcomeKit.Choice(Loc.Get("SpellsTouchpadHeading") + " · " + Loc.Get("SpellsTouchpadWhen"),
            [(Loc.Get("SpellsTouchpadAsShell"), TouchpadUse.AsShell), (Loc.Get("SpellsTouchpadAlways"), TouchpadUse.Always), (Loc.Get("SpellsTouchpadOff"), TouchpadUse.Off)],
            settings.Touchpad);
        return new WelcomePart(
            [WelcomeKit.Step(Loc.Get("SpellsPageTitle"), () => WelcomeKit.Page(Loc.Get("SpellsWelcome"), onBlock, triggerBlock, trailBlock, tryBox, touchBlock))],
            () =>
            {
                settings.MouseOn = on.IsChecked == true;
                settings.MouseTrigger = WelcomeKit.Chosen(trigger, settings.MouseTrigger);
                settings.Trail = WelcomeKit.Chosen(trail, settings.Trail);
                settings.Touchpad = WelcomeKit.Chosen(touch, settings.Touchpad);
                if (running is not null) running.Apply();
                else store.Save(settings);
            });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_controller is { } controller)
            yield return new SettingsPage(SpellsPage.PageId, Loc.Get("SpellsPageTitle"), () => new SpellsPage(controller));
    }

    public void Stop()
    {
        _controller?.Dispose();
        _controller = null;
        SpellCommands.Unregister();
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class SpellsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Spells.Resources.Strings", typeof(SpellsStrings).Assembly));
#pragma warning restore CA2255
}
