using System.Text.Json;

namespace Huma.Tests;

/// <summary>Other apps' title bars: what's written down so a watchdog can put them back.</summary>
public class TitleBarRecordTests
{
    private const long WS_CAPTION = 0x00C00000;

    [Fact]
    public void Only_the_caption_is_put_back_and_the_rest_of_the_style_stays()
    {
        const long resizable = 0x00040000 | 0x00080000 | 0x00020000 | 0x00010000; // THICKFRAME SYSMENU MINIMIZEBOX MAXIMIZEBOX
        Assert.Equal(resizable | WS_CAPTION, TitleBarRecord.WithCaption(resizable));
        Assert.Equal(resizable | WS_CAPTION, TitleBarRecord.WithCaption(resizable | WS_CAPTION));
        Assert.Equal(resizable | WS_CAPTION, TitleBarRecord.WithCaption(resizable | 0x00800000)); // only WS_BORDER left
    }

    [Fact]
    public void A_reused_handle_is_not_the_same_window()
    {
        var entry = new TitleBarRecord.Entry(0x1234, 500, "Notepad", CaptionOff: true);
        Assert.True(TitleBarRecord.SameWindow(entry, 500, "Notepad"));
        Assert.False(TitleBarRecord.SameWindow(entry, 501, "Notepad"));
        Assert.False(TitleBarRecord.SameWindow(entry, 500, "CabinetWClass"));
    }

    [Fact]
    public void Entries_survive_the_file()
    {
        var entries = new List<TitleBarRecord.Entry> { new(0x1234, 500, "Notepad", true), new(0x5678, 9, "Other", false) };
        var back = JsonSerializer.Deserialize<List<TitleBarRecord.Entry>>(JsonSerializer.Serialize(entries))!;
        Assert.Equal(entries, back);
    }

    [Fact]
    public void The_tabs_setting_is_kept_with_the_theme()
    {
        var spec = new ThemeSpec { TintAppTitleBars = true, AppTabs = true };
        var copy = spec.Copy();
        Assert.True(copy.AppTabs);
        Assert.True(copy.TintAppTitleBars);
        Assert.False(new ThemeSpec().AppTabs);
    }
}
