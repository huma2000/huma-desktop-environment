using System.IO;
using System.Text.Json;
using System.Windows.Input;

namespace Huma.Core;

/// <summary>
/// The shortcuts PowerToys has (those of its modules that are on, the Command Palette's, and
/// Keyboard Manager's remapped shortcuts), read from its own settings files, so HUMA can say when
/// one of its shortcuts has the same keys. PowerToys takes most of its keys with a keyboard hook,
/// which Windows doesn't tell other programs about: a HUMA shortcut with the same keys would look
/// as if it worked and never be pressed. Nothing is written, and only the keys are kept.
/// </summary>
public static class PowerToysShortcuts
{
    private static readonly object Gate = new();
    private static List<(string Keys, string Module)> _found = new();
    private static long _readAt;
    private static bool _read;
    /// <summary>Read again after this long, so a change in PowerToys shows without asking on every key typed.</summary>
    private const long KeepFor = 5000;

    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>PowerToys' settings (one folder for each module); changed by tests.</summary>
    internal static string Folder { get; set; } = Path.Combine(LocalAppData, "Microsoft", "PowerToys");

    /// <summary>Where the Command Palette (a packaged app) keeps its settings; changed by tests.</summary>
    internal static string Packages { get; set; } = Path.Combine(LocalAppData, "Packages");

    /// <summary>The PowerToys module (its name) with the same keys as <paramref name="keys"/>, if any.</summary>
    public static string? Clash(string? keys)
    {
        if (HumaShortcuts.Normalize(keys) is not { } wanted) return null;
        foreach (var (k, module) in All()) if (k == wanted) return module;
        return null;
    }

    /// <summary>Every PowerToys shortcut found: the keys (as <see cref="HumaShortcuts.Normalize"/> writes them) and the module.</summary>
    public static IReadOnlyList<(string Keys, string Module)> All()
    {
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (!_read || now - _readAt >= KeepFor)
            {
                _found = Read();
                _readAt = now;
                _read = true;
            }
            return _found;
        }
    }

    /// <summary>Forgets what was read (tests, or after the folders change).</summary>
    internal static void Forget()
    {
        lock (Gate) _read = false;
    }

    private static List<(string, string)> Read()
    {
        var found = new List<(string, string)>();
        Dictionary<string, bool>? enabled = null;
        if (Directory.Exists(Folder))
        {
            enabled = Enabled(Text(Path.Combine(Folder, "settings.json")));
            IEnumerable<string> modules;
            try { modules = Directory.EnumerateDirectories(Folder).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { modules = Array.Empty<string>(); }
            foreach (var dir in modules)
            {
                var module = Path.GetFileName(dir);
                if (!enabled.TryGetValue(module, out var on) || !on) continue;
                foreach (var k in FromSettings(Text(Path.Combine(dir, "settings.json")))) found.Add((k, module));
                if (module == "Keyboard Manager")
                    foreach (var k in FromRemaps(Text(Path.Combine(dir, "default.json")))) found.Add((k, module));
            }
        }
        // The Command Palette: part of PowerToys (and off when PowerToys has it off), or installed on its own.
        if (enabled is null || !enabled.TryGetValue("CmdPal", out var palette) || palette)
        {
            try
            {
                if (Directory.Exists(Packages))
                    foreach (var dir in Directory.EnumerateDirectories(Packages, "Microsoft.CommandPalette_*"))
                        foreach (var k in FromSettings(Text(Path.Combine(dir, "LocalState", "settings.json")))) found.Add((k, "Command Palette"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    private static string? Text(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Which modules are on, from PowerToys' own settings.json ("enabled": { "FancyZones": true, … }).</summary>
    internal static Dictionary<string, bool> Enabled(string? json)
    {
        var on = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (Parse(json) is not { } doc) return on;
        using (doc)
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.Object)
                foreach (var p in e.EnumerateObject())
                    if (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) on[p.Name] = p.Value.GetBoolean();
        }
        return on;
    }

    /// <summary>
    /// The shortcuts in a module's settings: every { "win", "ctrl", "alt", "shift", "code" } with a key,
    /// but not the ones PowerToys keeps to go back to ("Default…"), nor those switched off by another
    /// setting (FancyZones' keys between a zone's windows, the Command Palette's dock key).
    /// </summary>
    internal static List<string> FromSettings(string? json)
    {
        var keys = new List<string>();
        if (Parse(json) is not { } doc) return keys;
        using (doc)
        {
            var root = doc.RootElement;
            var properties = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("properties", out var p) ? p : root;
            bool Off(string setting) => properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(setting, out var s)
                && (s.ValueKind == JsonValueKind.False || (s.ValueKind == JsonValueKind.Object && s.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.False));
            bool NotOn(string setting) => properties.ValueKind != JsonValueKind.Object || !properties.TryGetProperty(setting, out var s) || s.ValueKind != JsonValueKind.True;

            void Walk(JsonElement e, string name)
            {
                if (e.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in e.EnumerateArray()) Walk(item, name);
                    return;
                }
                if (e.ValueKind != JsonValueKind.Object) return;
                if (Hotkey(e) is { } k)
                {
                    if (name.StartsWith("default", StringComparison.OrdinalIgnoreCase)) return;
                    if (name.Contains("Tab_hotkey", StringComparison.OrdinalIgnoreCase) && Off("fancyzones_windowSwitching")) return;
                    if (name.Equals("DockFocusHotkey", StringComparison.OrdinalIgnoreCase) && NotOn("EnableDock")) return;
                    keys.Add(k);
                    return;
                }
                foreach (var child in e.EnumerateObject())
                    // { "hotkey": { "value": { … } } }: the name is the setting's, not "value".
                    Walk(child.Value, child.Name.Equals("value", StringComparison.OrdinalIgnoreCase) ? name : child.Name);
            }
            Walk(root, "");
        }
        return keys;
    }

    /// <summary>Keyboard Manager's shortcuts remapped everywhere (default.json): the keys pressed, "91;18;74" (Win+Alt+J).</summary>
    internal static List<string> FromRemaps(string? json)
    {
        var keys = new List<string>();
        if (Parse(json) is not { } doc) return keys;
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("remapShortcuts", out var r) || r.ValueKind != JsonValueKind.Object
                || !r.TryGetProperty("global", out var global) || global.ValueKind != JsonValueKind.Array) return keys;
            foreach (var remap in global.EnumerateArray())
            {
                if (remap.ValueKind != JsonValueKind.Object || !remap.TryGetProperty("originalKeys", out var o) || o.ValueKind != JsonValueKind.String) continue;
                bool win = false, ctrl = false, alt = false, shift = false;
                var code = 0;
                foreach (var part in (o.GetString() ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!int.TryParse(part, out var vk)) continue;
                    switch (vk)
                    {
                        case 91 or 92: win = true; break;
                        case 17 or 162 or 163: ctrl = true; break;
                        case 18 or 164 or 165: alt = true; break;
                        case 16 or 160 or 161: shift = true; break;
                        default: code = vk; break;
                    }
                }
                if (Keys(win, ctrl, alt, shift, code) is { } k) keys.Add(k);
            }
        }
        return keys;
    }

    /// <summary>A PowerToys hotkey object, written as HUMA writes keys; null when it isn't one or has no key.</summary>
    private static string? Hotkey(JsonElement e)
    {
        bool Flag(string name) => e.EnumerateObject().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.True);
        var code = e.EnumerateObject().FirstOrDefault(p => p.Name.Equals("code", StringComparison.OrdinalIgnoreCase));
        if (code.Value.ValueKind != JsonValueKind.Number || !e.EnumerateObject().Any(p => p.Name.Equals("win", StringComparison.OrdinalIgnoreCase))) return null;
        return code.Value.TryGetInt32(out var vk) ? Keys(Flag("win"), Flag("ctrl"), Flag("alt"), Flag("shift"), vk) : null;
    }

    private static string? Keys(bool win, bool ctrl, bool alt, bool shift, int vk)
    {
        if (vk <= 0 || vk > 0xFE) return null;
        var key = KeyInterop.KeyFromVirtualKey(vk);
        if (key == Key.None) return null;
        return HumaShortcuts.Normalize((ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + (win ? "Win+" : "") + key);
    }

    private static JsonDocument? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { return null; }
    }
}
