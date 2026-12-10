using Jardines.Services;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Jardines.CommandPalette;

/// <summary>
/// The words the extension shows. Jardines sends them in its own language when it answers; until
/// then (or if it isn't running) these English ones are used.
/// </summary>
internal static class Texts
{
    public static readonly IconInfo AppIcon = IconHelpers.FromRelativePath(@"Assets\Square44x44Logo.png");

    private static readonly Dictionary<string, string> English = new()
    {
        ["Title"] = "Search your gardens",
        ["Subtitle"] = "Jardines: everything in your gardens, tabs, pages and portals",
        ["Placeholder"] = "Type to find something in your gardens",
        ["Open"] = "Open",
        ["Reveal"] = "Show in its garden",
        ["QuickLook"] = "Quick look",
        ["OpenLocation"] = "Open file location",
        ["CopyPath"] = "Copy path",
        ["Fallback"] = "Found in your gardens for \"{0}\"",
        ["NoResults"] = "Nothing in your gardens matches",
        ["NotRunning"] = "Jardines isn't running",
        ["StartJardines"] = "Start Jardines",
        ["HumaTitle"] = "HUMA Desktop Environment",
        ["HumaSubtitle"] = "Actions, settings, docks, widgets, radial menus and desktops",
        ["HumaPlaceholder"] = "Type to find something HDE can do",
        ["HumaNoResults"] = "Nothing in HDE matches",
        ["HumaFallback"] = "HDE",
        ["HumaRun"] = "Run",
        ["HumaNotRunning"] = "HUMA Desktop Environment isn't running",
        ["HumaStart"] = "Start HUMA Desktop Environment",
    };

    private static Dictionary<string, string>? _fromJardines;

    public static void Use(Dictionary<string, string>? texts)
    {
        if (texts is not { Count: > 0 }) return;
        // Jardines' words and HUMA's come separately (each from its own pipe): kept together.
        var all = _fromJardines is null ? new Dictionary<string, string>() : new Dictionary<string, string>(_fromJardines);
        foreach (var (key, text) in texts) all[key] = text;
        _fromJardines = all;
    }

    public static string Get(string key) =>
        _fromJardines?.GetValueOrDefault(key) is { Length: > 0 } text ? text : English.GetValueOrDefault(key, key);

    /// <summary>Asks Jardines for its words once (quietly: the English ones stay if it isn't running).</summary>
    public static async Task LoadAsync()
    {
        if (_fromJardines is not null) return;
        var hello = await SearchProtocol.AskAsync(new SearchRequest { Op = "hello" }, TimeSpan.FromSeconds(1));
        Use(hello?.Texts);
    }

    /// <summary>Asks HUMA for its words (for HUMA's page) once, quietly.</summary>
    public static async Task LoadHumaAsync()
    {
        if (_fromJardines?.ContainsKey("HumaTitle") == true) return;
        var hello = await Huma.Core.HumaProtocol.AskAsync(new Huma.Core.HumaRequest { Op = "hello" }, TimeSpan.FromSeconds(1));
        Use(hello?.Texts);
    }
}
