using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Huma.Core;

/// <summary>
/// PowerToys' Command Palette and HUMA's extension for it (the "Jardines" package, which has the
/// gardens' page and HUMA's page): whether they're installed, and opening the palette on a page.
/// Read from Windows' list of packages and PowerToys' own settings file; nothing is changed or
/// cached (cheap reads, and PowerToys can come and go while HUMA runs).
/// </summary>
public static class CommandPalette
{
    /// <summary>The Command Palette's Windows package (installed with PowerToys).</summary>
    public const string Package = "Microsoft.CommandPalette";

    /// <summary>The extension's Windows package (src/Modules/Jardines/Jardines.CommandPalette).</summary>
    public const string ExtensionPackage = "Jardines.CommandPalette";

    /// <summary>The extension's ID in its package manifest (part of the palette's ID for it).</summary>
    public const string ExtensionId = "Jardines";

    /// <summary>The extension's pages: the gardens' search, and HUMA's (commands, settings, docks, widgets…).</summary>
    public const string GardensPage = "Jardines.Search", HumaPage = "Huma.Search";

    private const string PackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    /// <summary>The full name of a Windows package installed for this user ("Name_Version_Arch__Hash"), or null.</summary>
    public static string? InstalledPackage(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PackagesKey);
            return key?.GetSubKeyNames().Where(n => n.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase)).OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The package family name in a package's full name ("Name_Version_Arch_Resource_Hash" → "Name_Hash").</summary>
    public static string? FamilyName(string? fullName)
    {
        if (fullName is null) return null;
        var parts = fullName.Split('_');
        return parts.Length == 5 ? parts[0] + "_" + parts[4] : null;
    }

    /// <summary>PowerToys' own settings folder (which tools are on, and each tool's options).</summary>
    public static string PowerToysSettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

    /// <summary>
    /// Whether a PowerToys tool is turned on, from the "enabled" list in its general settings
    /// ("Peek", "CmdPal"…). A tool missing from the list, or a file that can't be read, counts as on:
    /// PowerToys turns its tools on by default.
    /// </summary>
    public static bool ToolEnabled(string? settingsJson, string tool)
    {
        if (string.IsNullOrWhiteSpace(settingsJson)) return true;
        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            return !(doc.RootElement.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.Object
                     && enabled.TryGetProperty(tool, out var on) && on.ValueKind == JsonValueKind.False);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    public static bool ToolEnabled(string tool)
    {
        string? json;
        try
        {
            var path = Path.Combine(PowerToysSettingsFolder, "settings.json");
            json = File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch
        {
            json = null;
        }
        return ToolEnabled(json, tool);
    }

    /// <summary>The Command Palette is installed for this user and turned on in PowerToys.</summary>
    public static bool Available => InstalledPackage(Package) is not null && ToolEnabled("CmdPal");

    /// <summary>HUMA's extension is installed for this user.</summary>
    public static bool ExtensionInstalled => InstalledPackage(ExtensionPackage) is not null;

    /// <summary>The palette and the extension are both there: HUMA's pages can be opened.</summary>
    public static bool Ready => Available && ExtensionInstalled;

    /// <summary>
    /// The link that opens the palette on one of the extension's pages (<paramref name="page"/>),
    /// with <paramref name="text"/> typed. The palette knows an extension as "&lt;app user model ID&gt;!&lt;extension ID&gt;".
    /// </summary>
    public static string Link(string extensionFamilyName, string page, string? text)
    {
        var provider = Uri.EscapeDataString($"{extensionFamilyName}!App!{ExtensionId}");
        var link = $"x-cmdpal://commands/{provider}/{Uri.EscapeDataString(page)}";
        return string.IsNullOrEmpty(text) ? link : link + "?query=" + Uri.EscapeDataString(text);
    }

    /// <summary>Opens the palette on one of the extension's pages. False if it or the extension isn't installed.</summary>
    public static bool TryOpen(string page, string? text)
    {
        if (!Available || FamilyName(InstalledPackage(ExtensionPackage)) is not { } family) return false;
        try
        {
            Launch.Open(Link(family, page, text));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Command Palette failed", ex);
            return false;
        }
    }
}
