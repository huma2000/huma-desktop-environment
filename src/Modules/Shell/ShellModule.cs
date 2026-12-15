using System.Resources;
using System.Runtime.CompilerServices;

[assembly: Huma.Core.HumaModule(typeof(Shell.ShellModule))]

namespace Shell;

/// <summary>
/// HDE as the shell, in Explorer's place: loaded only when HDE was started as the shell
/// (<c>Huma.exe --shell</c>, see the host's ShellMode), never beside Explorer. Explorer's duties
/// at sign-in and while it runs (<see cref="ShellDuties"/>), and, when there's no Explorer at all:
/// Windows' notifications, HDE's own desktops, Win+arrows, AutoPlay, the wallpaper slideshow, the
/// brightness and media keys' overlays.
/// </summary>
public sealed class ShellModule : IHumaModule
{
    public string Id => "shell";

    public void Start(HumaContext context)
    {
        ShellDuties.Start(context.Ui);
        MediaKeys.Start(); // acts only while there's no Explorer taskbar
        LockKeys.Start(); // Caps Lock and Num Lock shown when pressed
    }

    public IEnumerable<SettingsPage> SettingsPages() => [];

    public void Stop()
    {
        LockKeys.Stop();
        MediaKeys.Stop();
        ShellDuties.Stop();
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class ShellStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Shell.Resources.Strings", typeof(ShellStrings).Assembly));
#pragma warning restore CA2255
}
