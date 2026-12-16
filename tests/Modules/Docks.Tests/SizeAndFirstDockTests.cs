using System.Text.Json;
using Docks.Models;
using Docks.Services;

namespace Docks.Tests;

/// <summary>Any icon size, the room around small icons, and the dock a new install starts with.</summary>
public class SizeAndFirstDockTests
{
    [Fact]
    public void Any_icon_size_from_8_to_128_is_kept_and_others_are_brought_into_range()
    {
        foreach (var size in new[] { 8, 13, 27, 41, 128 })
            Assert.Equal(size, JsonSerializer.Deserialize<DockSettings>(JsonSerializer.Serialize(new DockSettings { IconSize = size }))!.IconSize);
        Assert.Equal(DockSettings.MinIconSize, JsonSerializer.Deserialize<DockSettings>("""{"IconSize":0}""")!.IconSize);
        Assert.Equal(DockSettings.MaxIconSize, JsonSerializer.Deserialize<DockSettings>("""{"IconSize":9000}""")!.IconSize);
        Assert.Equal(40, new DockSettings().IconSize);
    }

    [Fact]
    public void Small_icons_have_less_room_around_and_marks_that_fit_in_it()
    {
        Assert.Equal((4, 5, 3), (DockLook.ItemPadding(40), DockLook.FramePadding(40), DockLook.MarkThickness(40))); // as always
        for (var size = DockSettings.MinIconSize; size <= DockSettings.MaxIconSize; size++)
        {
            Assert.InRange(DockLook.ItemPadding(size), 1, 4);
            Assert.InRange(DockLook.MarkThickness(size), 1, DockLook.ItemPadding(size));
        }
        Assert.True(DockLook.ItemPadding(12) < DockLook.ItemPadding(24));
    }

    [Fact]
    public void Grown_icons_need_as_much_room_as_they_grow()
    {
        Assert.Equal(40, DockLook.Growth(40, 200));
        Assert.Equal(10, DockLook.Growth(40, 125));
        Assert.Equal(0, DockLook.Growth(40, 100));
        Assert.Equal(0, DockLook.Growth(40, 50));
    }

    [Fact]
    public void Open_windows_go_after_the_items_but_before_a_notification_area_at_the_end()
    {
        static int Index(params DockItemKind[] kinds) => DockLayout.RunningIndex(kinds.Select(k => new DockItem { Kind = k }).ToList());
        Assert.Equal(0, Index());
        Assert.Equal(2, Index(DockItemKind.Start, DockItemKind.Action));
        Assert.Equal(1, Index(DockItemKind.Start, DockItemKind.NotificationArea));
        Assert.Equal(1, Index(DockItemKind.Start, DockItemKind.NotificationArea, DockItemKind.Widget, DockItemKind.ShowDesktop));
        Assert.Equal(2, Index(DockItemKind.Start, DockItemKind.Widget)); // no notification area: after everything
        Assert.Equal(3, Index(DockItemKind.NotificationArea, DockItemKind.Start, DockItemKind.Action)); // not at the end
    }

    [Fact]
    public void A_new_install_starts_with_start_the_open_programs_and_the_notification_area_once()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var manager = new DockManager(new DocksStore(folder));
            manager.AddFirstDock();
            var dock = Assert.Single(new DocksStore(folder).Load().Docks); // kept
            Assert.Equal(new[] { DockItemKind.Start, DockItemKind.NotificationArea }, dock.Items.Select(i => i.Kind));
            Assert.NotEqual(DockWindows.None, dock.RunningWindows);
            Assert.False(dock.HideTaskbar);

            // Removed by the user: it doesn't come back.
            manager.RemoveDock(manager.Config.Docks[0]);
            var again = new DockManager(new DocksStore(folder));
            again.AddFirstDock();
            Assert.Empty(again.Config.Docks);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
