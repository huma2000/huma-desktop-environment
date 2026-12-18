using System.Resources;
using System.Runtime.CompilerServices;
using QuickSettings.Views;

[assembly: Huma.Core.HumaModule(typeof(QuickSettings.QuickSettingsModule))]

namespace QuickSettings;

/// <summary>
/// HDE's quick settings (v0.34): volume, the sound output, brightness, Wi-Fi and the battery in one
/// panel. Explorer's Win+A panel when HDE is the shell, and an action for docks, the magic wheel and
/// Start beside Explorer too (brightness of external screens, the sound output). Turned off, the
/// panel, its brightness and Wi-Fi code are never loaded.
/// </summary>
public sealed class QuickSettingsModule : IHumaModule
{
    public string Id => "quicksettings";

    public void Start(HumaContext context) =>
        HumaActions.Register(ShellPanels.QuickSettingsCommand, () => Loc.Get("QsTitle"), QuickSettingsPanel.Toggle);

    /// <summary>In HDE's welcome: what the panel is and where it opens from, with a button to open it.</summary>
    public WelcomePart? Welcome()
    {
        var open = new System.Windows.Controls.Button { Content = Loc.Get("QsWelcomeTry"), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Padding = new System.Windows.Thickness(12, 4, 12, 4), Margin = new System.Windows.Thickness(0, 4, 0, 0) };
        open.Click += (_, _) => QuickSettingsPanel.Toggle();
        return new WelcomePart([WelcomeKit.Step(Loc.Get("QsTitle"), () => WelcomeKit.Page(Loc.Get("QsWelcome"), open))], () => { });
    }

    public IEnumerable<SettingsPage> SettingsPages() => [];

    public void Stop()
    {
        HumaActions.Unregister(ShellPanels.QuickSettingsCommand);
        QuickSettingsPanel.CloseNow();
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class QuickSettingsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("QuickSettings.Resources.Strings", typeof(QuickSettingsStrings).Assembly));
#pragma warning restore CA2255
}
