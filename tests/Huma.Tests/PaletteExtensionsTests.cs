using System.Text.Json;
using Huma.Core;
using Xunit;

namespace Huma.Tests;

public class PaletteExtensionsTests
{
    [Fact]
    public void Requests_and_answers_are_lines_of_json_both_sides_read()
    {
        var request = new BridgeRequest { Seq = 7, Op = "fallback", Text = "awake", Dark = true };
        var json = JsonSerializer.Serialize(request, BridgeProtocolJson.Default.BridgeRequest);
        Assert.DoesNotContain('\n', json);
        Assert.Contains("\"op\":\"fallback\"", json);
        Assert.DoesNotContain("\"id\"", json); // nothing written for what isn't set

        var answer = """{"seq":7,"ok":true,"items":[{"id":"Ext!App!X|cmd","title":"Awake","subtitle":"","extension":"PowerToys","glyph":"","page":false}],"link":null}""";
        var read = JsonSerializer.Deserialize(answer, BridgeProtocolJson.Default.BridgeResponse)!;
        Assert.Equal(7, read.Seq);
        Assert.True(read.Ok);
        var item = Assert.Single(read.Items!);
        Assert.Equal(("Awake", "PowerToys", "", false), (item.Title, item.Extension, item.Glyph, item.Page));
        Assert.Null(read.Link);
    }

    [Fact]
    public async Task Without_the_bridge_nothing_is_asked()
    {
        // The tests' folder has no PaletteBridge\: nothing is started, nothing found.
        Assert.False(File.Exists(PaletteExtensions.BridgePath));
        Assert.False(PaletteExtensions.Available);
        Assert.Empty(await PaletteExtensions.ListAsync(dark: true));
        Assert.Empty(await PaletteExtensions.FallbacksAsync("awake", dark: true));
        Assert.False(await PaletteExtensions.RunAsync(new BridgeItem { Id = "x" }, null));
    }
}
