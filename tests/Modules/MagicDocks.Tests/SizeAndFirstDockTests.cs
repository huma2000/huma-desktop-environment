using System.Text.Json;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Tests;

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

    /// <summary>A button added to the dock counts in its size at once, however deep the items are in it (it was cut at both ends for a second or two).</summary>
    [Fact]
    public void A_button_added_counts_in_the_docks_size_at_once()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var items = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
                System.Windows.UIElement inside = items;
                for (var i = 0; i < 3; i++) inside = new System.Windows.Controls.Border { Child = inside };
                var top = new System.Windows.Controls.DockPanel { Children = { inside } };
                var room = new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity);
                for (var buttons = 1; buttons <= 3; buttons++)
                {
                    items.Children.Add(new System.Windows.Controls.Border { Width = 48, Height = 48 });
                    Views.DockWindow.MarkUp(items, top);
                    top.Measure(room);
                    Assert.Equal(48 * buttons, top.DesiredSize.Width);
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    public void A_new_dock_goes_where_chosen_with_the_last_ones_look_and_nothing_on_it()
    {
        var last = DockManager.FirstDock("one");
        (last.IconSize, last.Mode, last.HideTaskbar, last.Background, last.OpacityPercent, last.ZoomPercent, last.Corners) = (56, DockMode.AutoHide, true, "#123456", 70, 150, 3);
        (last.Along, last.Pages, last.VirtualDesktops, last.FullEdge) = (0.2, [1], [Guid.NewGuid()], true);
        last.Tabs.Add(new DockTab { Name = "Games" });

        var dock = DockManager.Like(last, @"\\.\DISPLAY2", DockEdge.Left, floating: false);
        Assert.Equal((@"\\.\DISPLAY2", DockEdge.Left, false), (dock.Monitor, dock.Edge, dock.Floating));
        Assert.Equal((56, DockMode.AutoHide, "#123456", 70, 150, 3), (dock.IconSize, dock.Mode, dock.Background, dock.OpacityPercent, dock.ZoomPercent, dock.Corners));
        Assert.Equal((true, DockWindows.None, false), (dock.FullEdge, dock.RunningWindows, dock.HideTaskbar)); // the open apps are content too
        Assert.NotEqual(last.Id, dock.Id);
        Assert.Empty(Assert.Single(dock.Tabs).Items);
        Assert.Equal((null, null, null), (dock.Along, dock.Pages, dock.VirtualDesktops));
        Assert.Equal((2, 3), (last.Tabs.Count, last.Tabs[0].Items.Count)); // the other one is as it was

        var floating = DockManager.Like(last, null, DockEdge.Right, floating: true);
        Assert.True(floating.Floating && floating.Movable);
        Assert.Equal(DockEdge.Top, DockManager.Like(null, null, DockEdge.Top, false).Edge); // the first one
    }

    /// <summary>The welcome's page: the dock follows each choice, the taskbar waits for the end, and skipping puts it back.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_welcome_sets_the_first_docks_place_size_and_hiding(bool finish)
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests", Guid.NewGuid().ToString("N"));
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var manager = new DockManager(new DocksStore(folder));
                manager.AddFirstDock();
                var dock = manager.Config.Docks[0];
                DockSettings Kept() => Assert.Single(new DocksStore(folder).Load().Docks);
                var part = Views.FirstDockPage.Part(manager, dock);
                var page = (System.Windows.Controls.StackPanel)Assert.Single(part.Steps).Page();
                Assert.Same(page, part.Steps[0].Page());
                var blocks = page.Children.OfType<System.Windows.Controls.StackPanel>().ToList();
                var lists = blocks.SelectMany(b => b.Children.OfType<System.Windows.Controls.ComboBox>()).ToList();
                var ticks = blocks.SelectMany(b => b.Children.OfType<System.Windows.Controls.CheckBox>()).ToList();
                void Pick(int list, object value) => lists[list].SelectedItem = lists[list].Items.Cast<System.Windows.Controls.ComboBoxItem>().Single(i => Equals(i.Tag, value));
                Assert.All(lists, l => Assert.NotNull(l.SelectedItem));
                Assert.False(ticks[0].IsChecked);

                Pick(0, DockEdge.Left);
                Pick(1, DockAlign.End);
                Pick(2, 75);
                ticks[0].IsChecked = true;
                ticks[1].IsChecked = true;
                blocks.SelectMany(b => b.Children.OfType<System.Windows.Controls.StackPanel>()).SelectMany(b => b.Children.OfType<System.Windows.Controls.Slider>()).Single().Value = 56;
                Assert.Equal((DockEdge.Left, DockAlign.End, 75, DockMode.AutoHide, 56, false), (dock.Edge, dock.Align, dock.LengthPercent, dock.Mode, dock.IconSize, dock.HideTaskbar));
                Pick(2, -1);
                Assert.True(dock.FullEdge);
                Assert.False(blocks[1].IsEnabled); // no position on an edge it fills
                ticks[0].IsChecked = false;
                Assert.Equal(DockMode.Reserve, dock.Mode);
                ticks[0].IsChecked = true;

                if (finish) part.Finish();
                else part.Skipped!();
                var kept = Kept();
                Assert.Equal(finish ? (DockEdge.Left, DockAlign.End, true, DockMode.AutoHide, 56, true) : (DockEdge.Bottom, DockAlign.Center, false, DockMode.Reserve, 40, false),
                    (kept.Edge, kept.Align, kept.FullEdge, kept.Mode, kept.IconSize, kept.HideTaskbar));
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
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
            Assert.Equal(new[] { DockItemKind.Start, DockItemKind.NotificationArea, DockItemKind.Widget }, dock.Items.Select(i => i.Kind));
            Assert.NotEqual(DockWindows.None, dock.RunningWindows);
            Assert.False(dock.HideTaskbar);

            // A button put on it (quick settings', from the welcome): before the notification area, once.
            var button = new HumaAction { Kind = HumaActionKind.Command, Target = ShellPanels.QuickSettingsCommand };
            Assert.True(manager.AddButton(button));
            Assert.True(manager.AddButton(button));
            dock = Assert.Single(new DocksStore(folder).Load().Docks);
            Assert.Equal(new[] { DockItemKind.Start, DockItemKind.Action, DockItemKind.NotificationArea, DockItemKind.Widget }, dock.Items.Select(i => i.Kind));
            Assert.Equal(ShellPanels.QuickSettingsCommand, dock.Items[1].Action!.Target);

            // The desktops' widget (Magic desktops', from the welcome): right after the start button, once; the open apps stay before the notification area.
            Assert.True(manager.AddWidgetByStart(Huma.Core.Widgets.WidgetKind.Desktops));
            Assert.True(manager.AddWidgetByStart(Huma.Core.Widgets.WidgetKind.Desktops));
            dock = Assert.Single(new DocksStore(folder).Load().Docks);
            Assert.Equal(new[] { DockItemKind.Start, DockItemKind.Widget, DockItemKind.Action, DockItemKind.NotificationArea, DockItemKind.Widget }, dock.Items.Select(i => i.Kind));
            Assert.Equal(Huma.Core.Widgets.WidgetKind.Desktops, dock.Items[1].Widget!.Kind);
            Assert.Equal(3, DockLayout.RunningIndex(dock.Items));
            manager.RemoveItem(manager.Config.Docks[0], manager.Config.Docks[0].Items[1]);

            // The clock, taken off and put back with a tick: before Show desktop, from whichever tab has it.
            dock = manager.Config.Docks[0];
            Assert.True(DockManager.HasClock(dock));
            manager.SetClock(dock, false);
            Assert.False(DockManager.HasClock(Assert.Single(new DocksStore(folder).Load().Docks)));
            manager.AddTaskbarButton(dock, DockItemKind.ShowDesktop);
            manager.SetClock(dock, true);
            manager.SetClock(dock, true);
            Assert.Equal(new[] { DockItemKind.Start, DockItemKind.Action, DockItemKind.NotificationArea, DockItemKind.Widget, DockItemKind.ShowDesktop }, dock.Items.Select(i => i.Kind));
            dock.Tabs.Add(new DockTab());
            dock.ActiveTab = 1;
            manager.SetClock(dock, false);
            Assert.Equal(4, dock.Tabs[0].Items.Count);

            // Removed by the user: it doesn't come back.
            manager.RemoveDock(manager.Config.Docks[0]);
            var again = new DockManager(new DocksStore(folder));
            again.AddFirstDock();
            Assert.Empty(again.Config.Docks);
            Assert.False(again.AddButton(button)); // no dock to put it on
            Assert.False(again.AddWidgetByStart(Huma.Core.Widgets.WidgetKind.Desktops));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
