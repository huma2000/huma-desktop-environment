using System.Windows.Input;
using Gardens.Models;
using Gardens.Services;

namespace Gardens.Tests;

/// <summary>Shortcuts and rules as the text stored in the config.</summary>
public class ShortcutTextTests
{
    [Theory]
    [InlineData("Win+Alt+Space", Gestures.Mods.Win | Gestures.Mods.Alt, Key.Space)]
    [InlineData("win+alt+space", Gestures.Mods.Win | Gestures.Mods.Alt, Key.Space)]
    [InlineData(" Ctrl + Shift + F12 ", Gestures.Mods.Ctrl | Gestures.Mods.Shift, Key.F12)]
    [InlineData("Control+Windows+PageDown", Gestures.Mods.Ctrl | Gestures.Mods.Win, Key.PageDown)]
    [InlineData("Alt+Enter", Gestures.Mods.Alt, Key.Enter)]
    [InlineData("Escape", Gestures.Mods.None, Key.Escape)]
    [InlineData("Esc", Gestures.Mods.None, Key.Escape)]
    [InlineData("Down", Gestures.Mods.None, Key.Down)]
    [InlineData("Ctrl+5", Gestures.Mods.Ctrl, Key.D5)]
    public void Keys_are_read_from_text(string text, Gestures.Mods mods, Key key)
    {
        Assert.True(Gestures.TryParseKey(text, out var m, out var k));
        Assert.Equal(mods, m);
        Assert.Equal(key, k);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt")]      // modifiers but no key
    [InlineData("Hyper+Q")]
    [InlineData("Ctrl+NotAKey")]
    public void Nonsense_is_rejected(string? text) => Assert.False(Gestures.TryParseKey(text, out _, out _));

    [Fact]
    public void Modifier_sets_round_trip_in_a_fixed_order()
    {
        Assert.Equal("Ctrl+Win+Alt+Shift", Gestures.FormatModifiers(Gestures.ParseModifiers("shift+alt+win+ctrl")));
        Assert.Equal("", Gestures.FormatModifiers(Gestures.ParseModifiers("")));
        Assert.Equal(Gestures.Mods.Ctrl, Gestures.ParseModifiers("Ctrl+Q")); // a key in the text is ignored
    }

    [Fact]
    public void Virtual_keys_and_RegisterHotKey_flags()
    {
        Assert.Equal(0x1Bu, Gestures.VirtualKey("Escape"));
        Assert.Equal(0x20u, Gestures.VirtualKey("Win+Alt+Space"));
        Assert.Equal(0u, Gestures.VirtualKey(""));
        Assert.Equal(0x1u | 0x8u, Gestures.HotkeyModifiers(Gestures.Mods.Alt | Gestures.Mods.Win));
        Assert.Equal(0x2u | 0x4u, Gestures.HotkeyModifiers(Gestures.Mods.Ctrl | Gestures.Mods.Shift));
    }

    [Fact]
    public void An_empty_hold_these_keys_setting_means_off() => Assert.False(Gestures.HeldAll(""));

    [Fact]
    public void Every_global_shortcut_can_be_read_and_written()
    {
        var s = new ShortcutSettings();
        foreach (var name in Hotkeys.Global)
        {
            Hotkeys.Set(s, name, "Ctrl+Alt+F" + (Array.IndexOf(Hotkeys.Global, name) + 1));
        }
        var values = Hotkeys.Global.Select(n => Hotkeys.Get(s, n)).ToList();
        Assert.Equal(Hotkeys.Global.Length, values.Distinct().Count()); // each name maps to its own setting
        Assert.Equal("Ctrl+Alt+F1", s.Peek);
        Assert.Equal("Ctrl+Alt+F7", s.OpenSettings);
    }

    [Fact]
    public void Mouse_gestures_are_described_in_words()
    {
        Assert.Equal("Ctrl + double-click with the Left button",
            MouseGestures.Describe(new MouseGestureSetting { Button = MouseButtonChoice.Left, Modifiers = "Ctrl" }, drag: false));
        Assert.Equal("drag with the Right button", MouseGestures.Describe(new MouseGestureSetting { Button = MouseButtonChoice.Right }, drag: true));
        Assert.Equal("off", MouseGestures.Describe(new MouseGestureSetting { Enabled = false }, drag: false));
    }

    // ------------------------------------------------------------ rules typed as text

    [Fact]
    public void Typed_extensions_get_their_dot_and_are_lower_case()
    {
        Assert.Equal(new[] { ".pdf", ".docx", ".txt" }, GardenOptions.ParseRules("PDF, .docx;txt"));
    }

    [Fact]
    public void The_folder_keyword_is_stored_in_english_whatever_the_language()
    {
        Assert.Equal(new[] { "folder", ".pdf" }, GardenOptions.ParseRules("folder .pdf"));
        Loc.SetLanguage("es");
        try
        {
            Assert.Equal(new[] { "folder" }, GardenOptions.ParseRules("Carpeta"));
            Assert.Equal("carpeta, .pdf", GardenOptions.FormatRules(new[] { "folder", ".pdf" }));
        }
        finally
        {
            Loc.SetLanguage("en");
        }
    }

    [Fact]
    public void Typed_rules_drop_duplicates_and_blanks() =>
        Assert.Equal(new[] { ".pdf" }, GardenOptions.ParseRules(" .pdf ,, PDF ; "));
}
