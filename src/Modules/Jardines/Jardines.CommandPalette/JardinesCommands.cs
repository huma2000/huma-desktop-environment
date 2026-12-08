using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Jardines.CommandPalette;

/// <summary>
/// What Jardines adds to the Command Palette: the "Jardines" page (search your gardens) in its main
/// list, and a fallback result there ("Find … in your gardens") for whatever is typed.
/// </summary>
public sealed partial class JardinesCommands : CommandProvider
{
    private readonly ICommandItem[] _top;
    private readonly IFallbackCommandItem[] _fallbacks;

    public JardinesCommands()
    {
        Id = "Jardines";
        DisplayName = "Jardines";
        Icon = Texts.AppIcon;
        var page = new SearchPage();
        _top = [new CommandItem(page) { Title = Texts.Get("Title"), Subtitle = Texts.Get("Subtitle") }];
        _fallbacks = [new FindInGardens()];
    }

    public override ICommandItem[] TopLevelCommands() => _top;

    public override IFallbackCommandItem[] FallbackCommands() => _fallbacks;
}
