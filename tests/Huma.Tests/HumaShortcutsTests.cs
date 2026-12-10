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
}
