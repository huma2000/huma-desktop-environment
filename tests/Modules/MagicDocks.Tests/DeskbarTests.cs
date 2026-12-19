using System.Text.Json;
using MagicDocks.Models;
using MagicDocks.Services;
using Huma.Core.Widgets;

namespace MagicDocks.Tests;

/// <summary>A dock laid out as the Deskbar, and rows with names beside icons.</summary>
public class DeskbarTests
{
    [Fact]
    public void A_deskbar_is_upright_at_the_top_right_with_start_then_the_clock_then_the_open_apps_in_rows()
    {
        var dock = DockManager.Deskbar("Deskbar");
        Assert.Equal(DockEdge.Right, dock.Edge);
        Assert.Equal(DockAlign.Start, dock.Align);
        Assert.True(dock.LabelsBeside);
        Assert.NotEqual(DockWindows.None, dock.RunningWindows);
        Assert.Equal(0, dock.Corners);
        Assert.Equal(DockItemKind.Start, dock.Items[0].Kind);
        Assert.Equal(WidgetKind.Clock, dock.Items[1].Widget?.Kind);
    }

    [Fact]
    public void Names_beside_icons_are_kept()
    {
        var json = JsonSerializer.Serialize(new DockSettings { LabelsBeside = true });
        Assert.True(JsonSerializer.Deserialize<DockSettings>(json)!.LabelsBeside);
        Assert.False(new DockSettings().LabelsBeside);
    }
}
