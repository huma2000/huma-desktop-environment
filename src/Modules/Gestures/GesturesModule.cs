using System.Resources;
using System.Runtime.CompilerServices;
using Gestures.Services;
using Gestures.Views;

[assembly: Huma.Core.HumaModule(typeof(Gestures.GesturesModule))]

namespace Gestures;

/// <summary>
/// HDE's gestures: three- and four-finger touchpad swipes and taps (as the shell at first:
/// beside Explorer, Windows does them), and signs drawn with the mouse while keys are held (off until
/// turned on). Each runs an action. Turned off, nothing of it is loaded: no hook, no touchpad reading.
/// </summary>
public sealed class GesturesModule : IHumaModule
{
    private GestureController? _controller;

    public string Id => "gestures";

    public void Start(HumaContext context)
    {
        GestureCommands.Register();
        _controller = new GestureController(new GestureStore(), context.Ui);
        _controller.Apply(save: false);
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_controller is { } controller)
            yield return new SettingsPage(GesturesPage.PageId, Loc.Get("GesturesPageTitle"), () => new GesturesPage(controller));
    }

    public void Stop()
    {
        _controller?.Dispose();
        _controller = null;
        GestureCommands.Unregister();
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class GesturesStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Gestures.Resources.Strings", typeof(GesturesStrings).Assembly));
#pragma warning restore CA2255
}
