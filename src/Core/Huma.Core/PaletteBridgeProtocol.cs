using System.Text.Json.Serialization;

namespace Huma.Core;

// Shared with the palette bridge (src/Huma.PaletteBridge links this file, so nothing here may need
// WPF): how HUMA asks the bridge for what the Command Palette's extensions offer. HUMA starts the
// bridge with its input and output redirected; each request and each answer is a line of JSON.
// The bridge answers in any order (a slow extension doesn't hold up the others): an answer carries
// its request's number.

/// <summary>What HUMA asks the bridge.</summary>
public sealed class BridgeRequest
{
    /// <summary>Numbers the request, so its answer can be told apart.</summary>
    public int Seq { get; set; }
    /// <summary>
    /// "list": every extension's commands (what the palette shows before anything is typed);
    /// "fallback": what the extensions offer for <see cref="Text"/> (the palette's fallback commands);
    /// "invoke": runs the item <see cref="Id"/> (for a fallback, as it was for <see cref="Text"/>).
    /// </summary>
    public string Op { get; set; } = "";
    public string? Text { get; set; }
    public string? Id { get; set; }
    /// <summary>HUMA's colours are dark: the extensions' icons for a dark background.</summary>
    public bool Dark { get; set; }
}

/// <summary>The bridge's answer.</summary>
public sealed class BridgeResponse
{
    public int Seq { get; set; }
    public bool Ok { get; set; }
    public List<BridgeItem>? Items { get; set; }
    /// <summary>For "invoke": a link that opens the palette on what the command leads to (a page), if it does.</summary>
    public string? Link { get; set; }
    /// <summary>For "invoke": a message the command wants shown (a toast in the palette).</summary>
    public string? Message { get; set; }
}

/// <summary>One command an extension offers.</summary>
public sealed class BridgeItem
{
    /// <summary>Its ID while the bridge runs: the extension's ID in the palette, then the command's.</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    /// <summary>The extension's name ("PowerToys", "Virtual Desktops").</summary>
    public string Extension { get; set; } = "";
    /// <summary>Its icon as a Segoe Fluent Icons glyph, if it is one.</summary>
    public string? Glyph { get; set; }
    /// <summary>Its icon as a file (a picture, or a program whose icon it is), if it is one.</summary>
    public string? IconPath { get; set; }
    /// <summary>It leads to a page (a list to choose from): opened in the palette.</summary>
    public bool Page { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BridgeRequest))]
[JsonSerializable(typeof(BridgeResponse))]
public sealed partial class BridgeProtocolJson : JsonSerializerContext;
