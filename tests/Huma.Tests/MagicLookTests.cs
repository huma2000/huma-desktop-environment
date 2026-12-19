using System.Globalization;
using System.Resources;

namespace Huma.Tests;

/// <summary>Magic look is HDE's own: its settings are in huma.json and its text in HDE's.</summary>
public class MagicLookTests
{
    [Fact]
    public void Its_settings_are_hdes_own_and_kept()
    {
        Assert.Equal((MagicLookWith.Hde, "Space"), (new HostSettings().MagicLook.With, new HostSettings().MagicLook.Key));
        var kept = System.Text.Json.JsonSerializer.Deserialize<HostSettings>(System.Text.Json.JsonSerializer.Serialize(
            new HostSettings { MagicLook = new MagicLookSettings { With = MagicLookWith.PowerToysPeek, Key = "Ctrl+Q" } }))!;
        Assert.Equal((MagicLookWith.PowerToysPeek, "Ctrl+Q"), (kept.MagicLook.With, kept.MagicLook.Key));
        Assert.Equal(MagicLookWith.Hde, new MagicLookSettings { With = (MagicLookWith)9 }.Normalize().With);
    }

    [Fact]
    public void Its_text_is_in_both_languages()
    {
        var strings = new ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly);
        foreach (var key in new[] { "Title", "Hint", "With", "Own", "Peek", "PeekMissing", "PeekHint", "PeekKeysWithSpace", "Key", "Items", "Blocked", "FontSample", "CouldNotOpen" })
        {
            var english = strings.GetString("MagicLook" + key, CultureInfo.InvariantCulture);
            var spanish = strings.GetString("MagicLook" + key, new CultureInfo("es"));
            Assert.False(string.IsNullOrEmpty(english), key);
            Assert.NotEqual(english, spanish);
        }
        Assert.Equal("Vista mágica", strings.GetString("MagicLookTitle", new CultureInfo("es")));
    }
}
