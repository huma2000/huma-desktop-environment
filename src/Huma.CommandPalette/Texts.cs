using Gardens.Services;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Huma.CommandPalette;

/// <summary>
/// The words the extension shows. HDE sends them in its own language when it answers; until
/// then (or if it isn't running) these English ones are used.
/// </summary>
internal static class Texts
{
    public static readonly IconInfo AppIcon = IconHelpers.FromRelativePath(@"Assets\Square44x44Logo.png");

    private static readonly Dictionary<string, string> English = new()
    {
        ["Title"] = "Search your gardens",
        ["Subtitle"] = "Gardens: everything in your gardens, tabs, pages and portals",
        ["Placeholder"] = "Type to find something in your gardens",
        ["Open"] = "Open",
        ["Reveal"] = "Show in its garden",
        ["QuickLook"] = "Quick look",
        ["OpenLocation"] = "Open file location",
        ["CopyPath"] = "Copy path",
        ["Fallback"] = "Found in your gardens for \"{0}\"",
        ["NoResults"] = "Nothing in your gardens matches",
        ["NotRunning"] = "HDE isn't running",
        ["StartGardens"] = "Start HDE",
        ["HumaTitle"] = "HUMA Desktop Environment",
        ["HumaSubtitle"] = "Actions, settings, docks, widgets, radial menus and desktops",
        ["HumaPlaceholder"] = "Type to find something HDE can do",
        ["HumaNoResults"] = "Nothing in HDE matches",
        ["HumaFallback"] = "HDE",
        ["HumaRun"] = "Run",
        ["HumaNotRunning"] = "HUMA Desktop Environment isn't running",
        ["HumaStart"] = "Start HUMA Desktop Environment",
    };

    private static Dictionary<string, string>? _fromHde;

    public static void Use(Dictionary<string, string>? texts)
    {
        if (texts is not { Count: > 0 }) return;
        // The gardens' words and HUMA's come separately (each from its own pipe): kept together.
        var all = _fromHde is null ? new Dictionary<string, string>() : new Dictionary<string, string>(_fromHde);
        foreach (var (key, text) in texts) all[key] = text;
        _fromHde = all;
    }

    public static string Get(string key) =>
        _fromHde?.GetValueOrDefault(key) is { Length: > 0 } text ? text : English.GetValueOrDefault(key, key);

    /// <summary>Asks the gardens' module for its words once (quietly: the English ones stay if it isn't running).</summary>
    public static async Task LoadAsync()
    {
        if (_fromHde is not null) return;
        var hello = await SearchProtocol.AskAsync(new SearchRequest { Op = "hello" }, TimeSpan.FromSeconds(1));
        Use(hello?.Texts);
    }

    /// <summary>Asks HUMA for its words (for HUMA's page) once, quietly.</summary>
    public static async Task LoadHumaAsync()
    {
        if (_fromHde?.ContainsKey("HumaTitle") == true) return;
        var hello = await Huma.Core.HumaProtocol.AskAsync(new Huma.Core.HumaRequest { Op = "hello" }, TimeSpan.FromSeconds(1));
        Use(hello?.Texts);
    }
}
