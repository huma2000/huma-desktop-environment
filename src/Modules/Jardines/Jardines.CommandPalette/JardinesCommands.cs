using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Jardines.CommandPalette;

/// <summary>
/// What HUMA adds to the Command Palette: HUMA's page (everything HUMA can do: commands, settings,
/// docks' tabs and widgets, radial menus, desktops, garden pages) and the gardens' page (what's in
/// them) in its main list, and the best match of each there for whatever is typed.
/// </summary>
public sealed partial class JardinesCommands : CommandProvider
{
    private readonly ICommandItem[] _top;
    private readonly IFallbackCommandItem[] _fallbacks;

    public JardinesCommands()
    {
        Id = "Jardines";
        DisplayName = "HUMA Desktop Environment";
        Icon = Texts.AppIcon;
        var page = new SearchPage();
        var huma = new HumaPage();
        _top =
        [
            new CommandItem(huma) { Title = Texts.Get("HumaTitle"), Subtitle = Texts.Get("HumaSubtitle") },
            new CommandItem(page) { Title = Texts.Get("Title"), Subtitle = Texts.Get("Subtitle") },
        ];
        _fallbacks = [new FindInHuma(), new FindInGardens()];
    }

    public override ICommandItem[] TopLevelCommands() => _top;

    public override IFallbackCommandItem[] FallbackCommands() => _fallbacks;
}
