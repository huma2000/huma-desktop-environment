using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Huma.Core;

/// <summary>
/// What a settings file made by someone else could start: every program, file or address its actions,
/// app sets and saved groups name; and every place on the network it names for anything else (a garden's
/// folder, a picture, a calendar), which HDE would connect to by itself. Shown before the file is loaded, so nobody takes in a command
/// without seeing it. Read from the JSON itself, not through the modules' classes: whatever module
/// the settings are for, and when in doubt it's listed.
/// </summary>
public static class LaunchList
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>What the JSON text names to start, each once; empty if it isn't JSON (no module could read it either).</summary>
    public static IReadOnlyList<string> Find(string json)
    {
        var found = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(json.TrimStart('\uFEFF'), Lenient);
            Look(document.RootElement, found);
        }
        catch (JsonException) { }
        return found.Distinct(StringComparer.Ordinal).ToList();
    }

    private static void Look(JsonElement element, List<string> found)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var text = Text(element);
            if (OnTheNetwork(text)) found.Add(Shown(text));
            return;
        }
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) Look(item, found);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        // A name given twice is read by its last value: every value is looked at, so neither hides the other.
        var properties = element.EnumerateObject().ToList();
        IEnumerable<JsonElement> Values(string name) =>
            properties.Where(p => Name(p).Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value);
        IEnumerable<string> Texts(string name) =>
            Values(name).Where(v => v.ValueKind == JsonValueKind.String).Select(Text).Where(t => !string.IsNullOrWhiteSpace(t));

        var kinds = Values("Kind").ToList();
        var startsNothing = kinds.Count > 0 && kinds.All(StartsNothing);
        var targets = (startsNothing ? [] : Texts("Target")).Concat(Texts("Program")).Concat(Texts("AppId")).ToList();
        var arguments = string.Join(" ", Texts("Arguments"));
        foreach (var target in targets) found.Add(Shown(arguments.Length > 0 ? target + " " + arguments : target));

        foreach (var property in properties)
            if (!Name(property).Equals("Rules", StringComparison.OrdinalIgnoreCase)) Look(property.Value, found); // rules only recognize programs' windows
    }

    /// <summary>"\\server\…" (either slash), or an address ("https:", "webcal:", "file:").</summary>
    private static bool OnTheNetwork(string text)
    {
        text = text.Trim();
        if (text.Length > 2 && text[0] is '\\' or '/' && text[1] is '\\' or '/') return true;
        var colon = text.IndexOf("://", StringComparison.Ordinal);
        return colon > 1 && text[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.');
    }

    /// <summary>The text; half a character ("\\ud800"), which can't be read as text, as a mark in its place.</summary>
    private static string Text(JsonElement value)
    {
        try { return value.GetString() ?? ""; }
        catch (InvalidOperationException) { return "\uFFFD"; }
    }

    private static string Name(JsonProperty property)
    {
        try { return property.Name; }
        catch (InvalidOperationException) { return ""; }
    }

    /// <summary>Keys and HDE's own commands: they name nothing to start.</summary>
    private static bool StartsNothing(JsonElement kind) => kind.ValueKind switch
    {
        JsonValueKind.String => Text(kind) is var name
            && (name.Equals(nameof(HumaActionKind.Keys), StringComparison.OrdinalIgnoreCase) || name.Equals(nameof(HumaActionKind.Command), StringComparison.OrdinalIgnoreCase)),
        JsonValueKind.Number => kind.TryGetInt32(out var number) && number is (int)HumaActionKind.Keys or (int)HumaActionKind.Command,
        _ => false,
    };

    /// <summary>On one line, with nothing invisible: a line break or a text-direction mark can't disguise what it is.</summary>
    internal static string Shown(string text)
    {
        var shown = new StringBuilder(text.Length);
        foreach (var c in text)
            shown.Append(char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? '�' : c);
        return shown.ToString();
    }
}
