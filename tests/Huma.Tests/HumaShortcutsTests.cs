using Huma.Core;
using Xunit;

namespace Huma.Tests;

public class HumaShortcutsTests
{
    [Theory]
    [InlineData("Win+Alt+Space", "alt + win + SPACE")]
    [InlineData("Ctrl+Alt+5", "Alt+Control+D5")]
    [InlineData("Win+Alt+PageDown", "Alt+Win+Next")]
    public void The_same_keys_written_differently_are_the_same(string a, string b) =>
        Assert.Equal(HumaShortcuts.Normalize(a), HumaShortcuts.Normalize(b));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+S+T")]
    [InlineData("Ctrl+Nonsense")]
    public void What_isnt_a_key_combination_has_no_form(string? keys) => Assert.Null(HumaShortcuts.Normalize(keys));

    [Fact]
    public void A_clash_is_another_shortcut_with_the_same_keys()
    {
        string? a = "Win+Alt+J", b = "Alt+Win+J", c = "Ctrl+Alt+R";
        HumaShortcut Make(string id, Func<string?> get) => new(id, () => "Test", () => id, get, _ => { }, () => true, _ => { });
        HumaShortcuts.Register(Make("test.a", () => a));
        HumaShortcuts.Register(Make("test.b", () => b));
        HumaShortcuts.Register(Make("test.c", () => c));
        try
        {
            Assert.Equal("test.b", HumaShortcuts.Clash("test.a", a)?.Id);
            Assert.Equal("test.a", HumaShortcuts.Clash("test.b", b)?.Id);
            Assert.Null(HumaShortcuts.Clash("test.c", c));
            Assert.Null(HumaShortcuts.Clash("test.c", ""));
            Assert.Equal("test.c", HumaShortcuts.Clash("new", "Alt+Ctrl+R")?.Id);
        }
        finally
        {
            HumaShortcuts.Unregister("test.");
        }
        Assert.DoesNotContain(HumaShortcuts.All, s => s.Id.StartsWith("test."));
    }

    [Fact]
    public void PowerToys_shortcuts_of_modules_that_are_on_are_clashes()
    {
        var root = PowerToysShortcuts.Folder;
        var palette = Path.Combine(PowerToysShortcuts.Packages, "Microsoft.CommandPalette_8wekyb3d8bbwe", "LocalState");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "FancyZones"));
            Directory.CreateDirectory(Path.Combine(root, "AlwaysOnTop"));
            Directory.CreateDirectory(Path.Combine(root, "Keyboard Manager"));
            Directory.CreateDirectory(palette);
            File.WriteAllText(Path.Combine(root, "settings.json"),
                """{ "enabled": { "FancyZones": true, "AlwaysOnTop": false, "Keyboard Manager": true, "CmdPal": true } }""");
            File.WriteAllText(Path.Combine(root, "FancyZones", "settings.json"), """
                { "name": "FancyZones", "properties": {
                  "fancyzones_windowSwitching": { "value": true },
                  "fancyzones_editor_hotkey": { "value": { "win": true, "ctrl": false, "alt": false, "shift": true, "code": 192, "key": "" } },
                  "fancyzones_nextTab_hotkey": { "value": { "win": true, "ctrl": false, "alt": false, "shift": false, "code": 34, "key": "" } } } }
                """);
            File.WriteAllText(Path.Combine(root, "AlwaysOnTop", "settings.json"),
                """{ "properties": { "hotkey": { "value": { "win": true, "ctrl": true, "alt": false, "shift": false, "code": 84 } } } }""");
            File.WriteAllText(Path.Combine(root, "Keyboard Manager", "settings.json"), """
                { "properties": { "DefaultEditorShortcut": { "win": true, "ctrl": false, "alt": false, "shift": true, "code": 75 },
                  "EditorShortcut": { "win": true, "ctrl": false, "alt": false, "shift": true, "code": 81 } } }
                """);
            File.WriteAllText(Path.Combine(root, "Keyboard Manager", "default.json"),
                """{ "remapShortcuts": { "global": [ { "originalKeys": "17;91;72", "newRemapKeys": "65" } ], "appSpecific": [] } }""");
            File.WriteAllText(Path.Combine(palette, "settings.json"), """
                { "Hotkey": { "win": false, "ctrl": false, "alt": true, "shift": false, "code": 32 },
                  "DockFocusHotkey": { "win": true, "ctrl": false, "alt": true, "shift": false, "code": 74 }, "EnableDock": false }
                """);
            PowerToysShortcuts.Forget();

            Assert.Equal("FancyZones", PowerToysShortcuts.Clash("Win+PageDown"));
            Assert.Equal("FancyZones", PowerToysShortcuts.Clash("Shift+Win+Oem3"));
            Assert.Null(PowerToysShortcuts.Clash("Ctrl+Win+PageDown")); // HDE's next tab: not the same keys
            Assert.Null(PowerToysShortcuts.Clash("Ctrl+Win+T"));        // a module that's off
            Assert.Equal("Keyboard Manager", PowerToysShortcuts.Clash("Win+Shift+Q"));
            Assert.Null(PowerToysShortcuts.Clash("Win+Shift+K"));       // a default kept to go back to
            Assert.Equal("Keyboard Manager", PowerToysShortcuts.Clash("Ctrl+Win+H")); // a remapped shortcut
            Assert.Equal("Command Palette", PowerToysShortcuts.Clash("Alt+Space"));
            Assert.Null(PowerToysShortcuts.Clash("Win+Alt+J"));         // the palette's dock key, its dock off
            Assert.Equal("PowerToys", HumaShortcuts.Clash("new", "Win+PageDown")?.Group());

            // FancyZones' keys between a zone's windows only count while that's on.
            File.WriteAllText(Path.Combine(root, "FancyZones", "settings.json"), """
                { "properties": { "fancyzones_windowSwitching": { "value": false },
                  "fancyzones_nextTab_hotkey": { "value": { "win": true, "ctrl": false, "alt": false, "shift": false, "code": 34 } } } }
                """);
            PowerToysShortcuts.Forget();
            Assert.Null(PowerToysShortcuts.Clash("Win+PageDown"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(PowerToysShortcuts.Packages)) Directory.Delete(PowerToysShortcuts.Packages, recursive: true);
            PowerToysShortcuts.Forget();
        }
    }
}
