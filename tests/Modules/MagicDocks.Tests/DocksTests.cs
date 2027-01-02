using static Huma.Core.Native.NativeMethods;
using System.Runtime.CompilerServices;
using MagicDocks.Models;
using MagicDocks.Services;

namespace MagicDocks.Tests;

internal static class TestSetup
{
    /// <summary>The tests never write into the user's %APPDATA%\HUMA.</summary>
    [ModuleInitializer]
    internal static void Prepare()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests");
        HumaPaths.DataFolder = folder;
        Log.LogPath = Path.Combine(folder, "docks-tests.log");
    }
}

/// <summary>v0.21: docks: where they go, what they keep, their texts.</summary>
public class DocksTests
{
    /// <summary>A 1920×1080 screen whose taskbar takes the bottom 48 pixels.</summary>
    private static readonly MonitorInfo Screen = new(@"\\.\DISPLAY1",
        new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 },
        new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1032 }, 1.0, true);

    [Fact]
    public void A_dock_sits_on_its_edge_above_the_taskbar_as_long_as_its_items()
    {
        var dock = new DockSettings { Edge = DockEdge.Bottom, Align = DockAlign.Center };
        var r = DockLayout.Place(Screen, dock, contentLength: 400, thickness: 60);
        Assert.Equal((760, 972, 1160, 1032), (r.Left, r.Top, r.Right, r.Bottom));

        dock.Edge = DockEdge.Left;
        dock.Align = DockAlign.Start;
        r = DockLayout.Place(Screen, dock, 400, 60);
        Assert.Equal((0, 0, 60, 400), (r.Left, r.Top, r.Right, r.Bottom));

        dock.Edge = DockEdge.Right;
        dock.Align = DockAlign.End;
        r = DockLayout.Place(Screen, dock, 400, 60);
        Assert.Equal((1860, 632, 1920, 1032), (r.Left, r.Top, r.Right, r.Bottom));
    }

    [Fact]
    public void A_dock_takes_its_share_of_the_edge_unless_its_items_need_more()
    {
        var dock = new DockSettings { Edge = DockEdge.Top, Align = DockAlign.Start, LengthPercent = 50 };
        Assert.Equal(960, DockLayout.Place(Screen, dock, 400, 60).Width);
        Assert.Equal(1200, DockLayout.Place(Screen, dock, 1200, 60).Width); // the items win
        Assert.Equal(1920, DockLayout.Place(Screen, dock, 5000, 60).Width); // never past the edge

        dock.LengthPercent = 100;
        var r = DockLayout.Place(Screen, dock, 400, 60);
        Assert.Equal((0, 1920), (r.Left, r.Right));
    }

    [Fact]
    public void Items_past_the_edge_are_squeezed_to_fit_and_no_further()
    {
        Assert.Equal(1, DockLayout.Squeeze(need: 900, items: 800, room: 1000)); // fits
        // 100 of tabs and padding keep their size; the items get the other 900 of the 1000.
        Assert.Equal(0.5, DockLayout.Squeeze(need: 1900, items: 1800, room: 1000), 6);
        Assert.Equal(DockLayout.SmallestSqueeze, DockLayout.Squeeze(need: 20000, items: 19900, room: 1000));
        Assert.Equal(1, DockLayout.Squeeze(need: 2000, items: 0, room: 1000));
    }

    [Fact]
    public void A_reserving_dock_asks_for_its_whole_edge_and_keeps_its_depth()
    {
        var band = DockLayout.Band(Screen.Bounds, DockEdge.Left, 60);
        Assert.Equal((0, 0, 60, 1080), (band.Left, band.Top, band.Right, band.Bottom));
        band = DockLayout.Band(Screen.Bounds, DockEdge.Bottom, 60);
        Assert.Equal((0, 1020, 1920, 1080), (band.Left, band.Top, band.Right, band.Bottom));

        // Windows moved the bottom band up off the taskbar, and shrank it: 60 pixels deep again.
        var moved = new RECT { Left = 0, Top = 1020, Right = 1920, Bottom = 1032 };
        var fitted = DockLayout.Fit(moved, DockEdge.Bottom, 60);
        Assert.Equal((972, 1032), (fitted.Top, fitted.Bottom));

        // The dock goes inside its band, centered along it.
        var dock = new DockSettings { Edge = DockEdge.Bottom };
        var r = DockLayout.Place(fitted, dock, 400, 60);
        Assert.Equal((760, 972, 1160, 1032), (r.Left, r.Top, r.Right, r.Bottom));
    }

    [Fact]
    public void A_hidden_dock_is_a_strip_at_its_edge_that_stays_on_its_screen()
    {
        var shown = new RECT { Left = 760, Top = 972, Right = 1160, Bottom = 1032 };
        var hidden = DockLayout.Hidden(shown, DockEdge.Bottom, 3);
        Assert.Equal((1029, 1032), (hidden.Top, hidden.Bottom)); // a 3-pixel strip at the edge
        Assert.Equal((760, 1160), (hidden.Left, hidden.Right));

        hidden = DockLayout.Hidden(new RECT { Left = 0, Top = 100, Right = 60, Bottom = 500 }, DockEdge.Left, 3);
        Assert.Equal((0, 3), (hidden.Left, hidden.Right)); // never onto a screen to the left
    }

    [Fact]
    public void Docks_are_kept_and_a_damaged_file_starts_empty()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DocksStore(folder);
            Assert.Empty(store.Load().Docks); // nothing yet: no docks, nothing on screen

            var config = new DocksConfig();
            config.Docks.Add(new DockSettings
            {
                Name = "Work", Edge = DockEdge.Left, LengthPercent = 75, Mode = DockMode.Below, IconSize = 48,
                Items =
                {
                    new DockItem { Action = new HumaAction { Kind = HumaActionKind.Open, Target = @"C:\Work\notes.txt" } },
                    new DockItem { Kind = DockItemKind.Separator },
                    new DockItem { Action = new HumaAction { Kind = HumaActionKind.Command, Target = "gardens.Search" } },
                },
            });
            store.Save(config);
            Assert.Contains("\"Below\"", File.ReadAllText(store.FilePath)); // readable names, not numbers

            var loaded = Assert.Single(store.Load().Docks);
            Assert.Equal(("Work", DockEdge.Left, 75, DockMode.Below, 48), (loaded.Name, loaded.Edge, loaded.LengthPercent, loaded.Mode, loaded.IconSize));
            Assert.Equal(new[] { DockItemKind.Action, DockItemKind.Separator, DockItemKind.Action }, loaded.Items.Select(i => i.Kind));
            Assert.Equal(config.Docks[0].Items[2].Action, loaded.Items[2].Action);

            File.WriteAllText(store.FilePath, "{ not json");
            Assert.Empty(store.Load().Docks);
            Assert.Single(Directory.GetFiles(folder, "docks.broken *.json")); // kept aside, not lost
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Dropped_files_go_where_they_were_dropped()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var manager = new DockManager(new DocksStore(folder));
            var dock = new DockSettings();
            manager.Config.Docks.Add(dock);
            manager.AddItems(dock, new[] { @"C:\a.txt", @"C:\c.txt" });
            manager.AddItems(dock, new[] { @"C:\b.txt", " " }, index: 1);
            Assert.Equal(new[] { @"C:\a.txt", @"C:\b.txt", @"C:\c.txt" }, dock.Items.Select(i => i.Action!.Target));
            manager.RemoveItem(dock, dock.Items[0]);
            Assert.Equal(@"C:\b.txt", new DocksStore(folder).Load().Docks[0].Items[0].Action!.Target); // saved at once
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Following_the_theme_drops_a_docks_own_colors_and_corners()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var manager = new DockManager(new DocksStore(folder));
            var dock = new DockSettings { Background = "#112233", BorderColor = "none", TextColor = "#FFFFFF", Corners = 0 };
            dock.Tabs[0].Color = "#445566";
            manager.Config.Docks.Add(dock);
            manager.FollowTheme();
            Assert.Equal(("auto", "auto", "auto"), (dock.Background, dock.BorderColor, dock.TextColor));
            Assert.Equal((int)Math.Round(Theme.Corners.Surface), dock.Corners);
            Assert.Null(dock.Tabs[0].Color);
            Assert.Equal("auto", new DocksStore(folder).Load().Docks[0].Background); // saved at once
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Deletes a test folder at the end.</summary>
    private sealed class Cleanup(string folder) : IDisposable
    {
        public void Dispose()
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    private static DockItem OpenItem(string path) => new() { Action = new HumaAction { Kind = HumaActionKind.Open, Target = path } };

    private static string[] Names(DockSettings dock) => dock.Tabs.Select(t => t.Name).ToArray();

    [Fact]
    public void Tabs_hold_their_own_items_and_a_deleted_tab_gives_them_to_its_neighbour()
    {
        Huma.Core.Loc.SetLanguage("en"); // a tab without a name has one in the PC's language
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var manager = new DockManager(new DocksStore(folder));
            var dock = new DockSettings();
            manager.Config.Docks.Add(dock);
            dock.Tabs[0].Name = "Apps";
            manager.AddItems(dock, new[] { @"C:\app.exe" });

            manager.AddTab(dock); // new and shown at once
            Assert.Equal(1, dock.ActiveTab);
            Assert.Empty(dock.Items);
            manager.RenameTab(dock, 1, "  Games ");
            manager.AddItems(dock, new[] { @"C:\game.exe" });
            Assert.Equal(new[] { "Apps", "Games" }, Names(dock));
            dock.Tabs.Add(new DockTab());
            Assert.Equal("Tab 3", DockManager.TabName(dock, 2)); // no name of its own
            dock.Tabs.RemoveAt(2);

            manager.SwitchTab(dock, 0);
            Assert.Equal(@"C:\app.exe", Assert.Single(dock.Items).Action!.Target);

            manager.DeleteTab(dock, 0, moveTo: 1); // the first tab's items moved to the other one
            Assert.Equal(new[] { "Games" }, Names(dock));
            Assert.Equal(new[] { @"C:\game.exe", @"C:\app.exe" }, dock.Items.Select(i => i.Action!.Target));
            manager.DeleteTab(dock, 0, moveTo: null); // the last tab stays
            Assert.Single(dock.Tabs);

            var saved = Assert.Single(new DocksStore(folder).Load().Docks);
            Assert.Equal(("Games", 2), (saved.Tabs[0].Name, saved.Items.Count));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_deleted_tab_s_items_go_with_it_or_to_the_tab_chosen()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var _ = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var dock = new DockSettings { Tabs = { new DockTab { Name = "B" }, new DockTab { Name = "C" } } };
        dock.Tabs[0].Name = "A";
        dock.Tabs[1].Items.Add(OpenItem("b.txt"));
        manager.Config.Docks.Add(dock);

        manager.DeleteTab(dock, 1, moveTo: 2); // B's items to C (not the one next to it)
        Assert.Equal(new[] { "A", "C" }, Names(dock));
        Assert.Equal(("C", "b.txt"), (dock.Tabs[dock.ActiveTab].Name, dock.Items.Single().Action!.Target));

        manager.DeleteTab(dock, 1, moveTo: null); // C's items go with it
        Assert.Equal(new[] { "A" }, Names(dock));
        Assert.Empty(dock.Tabs.SelectMany(t => t.Items));
    }

    [Fact]
    public void A_dock_takes_its_tab_s_color_and_text_reads_on_it()
    {
        var theme = System.Windows.Media.Color.FromRgb(0x2B, 0x2B, 0x2B);
        var dock = new DockSettings { Background = "#1E3A5F", Tabs = { new DockTab { Color = "#F4B6B6" } } };
        Assert.Equal(DockLook.Color("#1E3A5F"), DockLook.Body(dock, 0, theme)); // the first tab has no color: the dock's
        Assert.Equal(DockLook.Color("#F4B6B6"), DockLook.Body(dock, 1, theme));
        dock.Background = "auto";
        Assert.Equal(theme, DockLook.Body(dock, 0, theme));

        Assert.True(DockLook.Luminance(DockLook.Text("auto", DockLook.Color("#F4B6B6")!.Value)) < 0.2); // dark on pink
        Assert.True(DockLook.Luminance(DockLook.Text("auto", theme)) > 0.8); // light on graphite
        Assert.Equal(DockLook.Color("#FF0000"), DockLook.Text("#FF0000", theme)); // chosen
        Assert.Null(DockLook.Border("none", theme));
        Assert.Equal(theme, DockLook.Border("auto", theme));
        Assert.All(DockLook.Palette, c => Assert.NotNull(DockLook.Color(c.Value)));
    }

    [Fact]
    public void A_tab_dragged_to_another_dock_moves_there_with_its_items()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var cleanup = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var left = new DockSettings { Tabs = { new DockTab { Name = "Work", Items = { OpenItem(@"C:\w.txt") } } } };
        left.Tabs[0].Name = "Apps";
        var right = new DockSettings();
        right.Tabs[0].Name = "Games";
        manager.Config.Docks.AddRange(new[] { left, right });

        manager.MoveTab(left, 1, right, at: 0);
        Assert.Equal(new[] { "Apps" }, Names(left));
        Assert.Equal(new[] { "Work", "Games" }, Names(right));
        Assert.Equal((0, @"C:\w.txt"), (right.ActiveTab, right.Items[0].Action!.Target)); // shown where it went

        manager.MoveTab(right, 0, right, at: -1); // along the same dock: reordered
        Assert.Equal(new[] { "Games", "Work" }, Names(right));
        Assert.Equal(1, right.ActiveTab);

        manager.MoveTab(left, 0, right); // its only tab: the dock keeps an empty one
        Assert.Equal(new[] { "" }, Names(left));
        Assert.Equal(new[] { "Games", "Work", "Apps" }, Names(right));
    }

    [Fact]
    public void A_dock_always_has_a_tab_to_show()
    {
        var dock = new DockSettings { Tabs = new List<DockTab>(), ActiveTab = 5 };
        Assert.Empty(dock.Items);
        Assert.Equal((1, 0), (dock.Tabs.Count, dock.ActiveTab));
    }

    [Fact]
    public void A_folder_shows_newest_first_as_a_stack_and_folders_first_as_a_grid()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var cleanup = new Cleanup(folder);
        Directory.CreateDirectory(Path.Combine(folder, "Zeta"));
        void Make(string name, int daysAgo)
        {
            var path = Path.Combine(folder, name);
            System.IO.File.WriteAllText(path, "");
            System.IO.File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysAgo));
        }
        Make("b.txt", 1);
        Make("a.txt", 5);
        Make("new.txt", 0);
        Make("hidden.txt", 0);
        System.IO.File.SetAttributes(Path.Combine(folder, "hidden.txt"), FileAttributes.Hidden);
        Directory.SetLastWriteTimeUtc(Path.Combine(folder, "Zeta"), DateTime.UtcNow.AddDays(-3));

        var (stack, more) = Views.FolderPopup.List(folder, DockFolderView.Stack);
        Assert.Equal(new[] { "new.txt", "b.txt", "Zeta", "a.txt" }, stack!.Select(Path.GetFileName));
        Assert.Equal(0, more);
        var (grid, _) = Views.FolderPopup.List(folder, DockFolderView.Grid);
        Assert.Equal(new[] { "Zeta", "a.txt", "b.txt", "new.txt" }, grid!.Select(Path.GetFileName));

        for (var i = 0; i < Views.FolderPopup.MaxShown + 5; i++) Make($"many{i:000}.txt", 10);
        (grid, more) = Views.FolderPopup.List(folder, DockFolderView.Grid);
        Assert.Equal((Views.FolderPopup.MaxShown, 9), (grid!.Count, more)); // the rest is in File Explorer

        Assert.Null(Views.FolderPopup.List(Path.Combine(folder, "gone"), DockFolderView.Grid).Entries);
    }

    [Fact]
    public void Edited_actions_and_folder_views_are_kept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var cleanup = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var dock = new DockSettings();
        manager.Config.Docks.Add(dock);
        manager.AddItems(dock, new[] { @"C:\Users" });
        manager.SetFolderView(dock, dock.Items[0], DockFolderView.Grid);
        manager.AddAction(dock, new HumaAction { Kind = HumaActionKind.Keys, Target = "Win+D", Title = "Desktop" });
        manager.UpdateAction(dock, dock.Items[1], new HumaAction { Kind = HumaActionKind.Run, Target = "cmd.exe", Arguments = "/k" });

        var saved = new DocksStore(folder).Load().Docks[0];
        Assert.Equal(DockFolderView.Grid, saved.Items[0].FolderView);
        Assert.Equal(new HumaAction { Kind = HumaActionKind.Run, Target = "cmd.exe", Arguments = "/k" }, saved.Items[1].Action);
        Assert.Contains("\"Grid\"", System.IO.File.ReadAllText(new DocksStore(folder).FilePath));
    }

    [Fact]
    public void Icons_grow_most_under_the_pointer_and_not_at_all_far_from_it()
    {
        Assert.Equal(1.5, DockLook.ZoomAt(0, 40, 150), 3);
        Assert.Equal(1.0, DockLook.ZoomAt(100, 40, 150), 3); // two and a half icons away
        Assert.Equal(1.0, DockLook.ZoomAt(0, 40, 100), 3);   // zoom off
        var near = DockLook.ZoomAt(20, 40, 200);
        var farther = DockLook.ZoomAt(60, 40, 200);
        Assert.True(2.0 > near && near > farther && farther > 1.0);
    }

    [Fact]
    public void Dock_colors_are_automatic_or_read_from_their_setting()
    {
        Assert.Null(DockLook.Color("auto"));
        Assert.Null(DockLook.Color("not a color"));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x1E, 0x3A, 0x5F), DockLook.Color("#1E3A5F"));
        Assert.All(DockLook.Colors.Skip(1), c => Assert.NotNull(DockLook.Color(c.Value)));
    }

    [Fact]
    public void Items_are_dragged_along_a_dock_or_onto_another()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var cleanup = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var one = new DockSettings();
        var two = new DockSettings();
        manager.Config.Docks.AddRange(new[] { one, two });
        manager.AddItems(one, new[] { @"C:\a", @"C:\b", @"C:\c" });

        manager.MoveItem(one, 0, one, at: 3); // a to the end
        Assert.Equal(new[] { @"C:\b", @"C:\c", @"C:\a" }, one.Items.Select(i => i.Action!.Target));
        manager.MoveItem(one, 2, one, at: 0); // and back to the start
        Assert.Equal(new[] { @"C:\a", @"C:\b", @"C:\c" }, one.Items.Select(i => i.Action!.Target));

        manager.MoveItem(one, 1, two);
        Assert.Equal(new[] { @"C:\a", @"C:\c" }, one.Items.Select(i => i.Action!.Target));
        Assert.Equal(@"C:\b", Assert.Single(two.Items).Action!.Target);
    }

    [Fact]
    public void Files_dropped_on_a_program_open_with_it()
    {
        var editor = new DockItem { Action = new HumaAction { Kind = HumaActionKind.Run, Target = @"C:\Tools\edit.exe", Arguments = "--new-window" } };
        var document = new DockItem { Action = new HumaAction { Kind = HumaActionKind.Open, Target = @"C:\notes.txt" } };
        var shortcut = new DockItem { Action = new HumaAction { Kind = HumaActionKind.Open, Target = @"C:\Desktop\Paint.lnk" } };
        Assert.True(DockManager.OpensFiles(editor));
        Assert.True(DockManager.OpensFiles(shortcut));
        Assert.False(DockManager.OpensFiles(document)); // dropping on it adds the files to the dock instead
        Assert.False(DockManager.OpensFiles(new DockItem { Kind = DockItemKind.Separator }));

        // What the drop does, among what the source allows; never a move (the source would delete the files).
        const System.Windows.DragDropEffects copy = System.Windows.DragDropEffects.Copy, link = System.Windows.DragDropEffects.Link, move = System.Windows.DragDropEffects.Move;
        Assert.Equal(link, MagicDocks.Views.DockWindow.FileEffect(copy | move | link, openWith: false)); // File Explorer
        Assert.Equal(copy, MagicDocks.Views.DockWindow.FileEffect(copy, openWith: false)); // a browser, many programs
        Assert.Equal(copy, MagicDocks.Views.DockWindow.FileEffect(copy | link, openWith: true));
        Assert.Equal(System.Windows.DragDropEffects.None, MagicDocks.Views.DockWindow.FileEffect(move, openWith: false));

        var run = DockManager.OpenWith(editor, new[] { @"C:\a b.txt", @"C:\c.txt" });
        Assert.Equal((HumaActionKind.Run, @"C:\Tools\edit.exe", "--new-window \"C:\\a b.txt\" \"C:\\c.txt\""), (run.Kind, run.Target, run.Arguments));
        // A drive's root: its backslash doubled, so it doesn't escape the closing quote.
        Assert.Equal(@"""D:\\""", DockManager.Quote(@"D:\"));
        Assert.Equal(@"""C:\a b""", DockManager.Quote(@"C:\a b"));
    }

    [Fact]
    public void A_dock_shows_on_its_pages_and_is_never_lost()
    {
        Assert.True(DesktopPages.Shows(null, current: 1, count: 3));
        Assert.True(DesktopPages.Shows(new[] { 0, 2 }, current: 1, count: 0)); // no gardens module: no pages
        Assert.True(DesktopPages.Shows(new[] { 0, 2 }, current: 2, count: 3));
        Assert.False(DesktopPages.Shows(new[] { 0, 2 }, current: 1, count: 3));
        Assert.True(DesktopPages.Shows(new[] { 5 }, current: 1, count: 3)); // its page is gone

        // A page deleted: its docks go to the page before it (the next one for the first), like gardens.
        Assert.Equal(new[] { 0, 1 }, DesktopPages.AfterDelete(new() { 1, 2 }, deleted: 1));
        Assert.Equal(new[] { 0 }, DesktopPages.AfterDelete(new() { 0 }, deleted: 0));
        Assert.Equal(new[] { 0, 2 }, DesktopPages.AfterDelete(new() { 0, 3 }, deleted: 2));
        Assert.Null(DesktopPages.AfterDelete(null, deleted: 0));
    }

    [Fact]
    public void Docks_follow_the_pages_the_gardens_publish()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var _ = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var dock = new DockSettings();
        manager.Config.Docks.Add(dock);
        var changes = 0;
        void Count() => changes++;
        DesktopPages.Changed += Count;
        try
        {
            manager.SetShowOn(dock, new() { 2, 0, 2 }, new());
            Assert.Equal(new[] { 0, 2 }, dock.Pages);
            Assert.Null(dock.VirtualDesktops); // none ticked: all of them
            Assert.Equal(new[] { 0, 2 }, new DocksStore(folder).Load().Docks[0].Pages); // saved

            Assert.True(manager.ShowsNow(dock)); // no pages published yet
            DesktopPages.Publish(new[] { "Work", "Play", "Page 3" }, 1);
            Assert.False(manager.ShowsNow(dock));
            DesktopPages.Publish(new[] { "Work", "Play", "Page 3" }, 1);
            Assert.Equal(1, changes); // nothing new: nobody told
            DesktopPages.Publish(new[] { "Work", "Play", "Page 3" }, 2);
            Assert.True(manager.ShowsNow(dock));
            DesktopPages.Clear(); // the gardens module stopped
            DesktopPages.Publish(new[] { "Work", "Play" }, 1);
            Assert.False(manager.ShowsNow(dock));
        }
        finally
        {
            DesktopPages.Changed -= Count;
            DesktopPages.Clear();
        }
    }

    [Fact]
    public void The_start_button_opens_Windows_Start_and_comes_first()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var _ = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var dock = new DockSettings();
        manager.Config.Docks.Add(dock);
        manager.AddItems(dock, new[] { @"C:\Windows\notepad.exe" });
        manager.AddStart(dock);
        Assert.Equal(DockItemKind.Start, dock.Items[0].Kind);
        Assert.Equal(DockItemKind.Start, new DocksStore(folder).Load().Docks[0].Items[0].Kind); // kept

        var start = DockManager.StartAction();
        Assert.Equal(new ushort[] { 0x5B }, HumaActions.ParseKeys(start.Target)); // the Windows key
        Assert.False(DockManager.OpensFiles(dock.Items[0]));
    }

    [Fact]
    public void Taskbar_buttons_go_where_the_taskbar_has_them_and_press_its_keys()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        using var _ = new Cleanup(folder);
        var manager = new DockManager(new DocksStore(folder));
        var dock = new DockSettings();
        manager.Config.Docks.Add(dock);
        manager.AddItems(dock, new[] { @"C:\Windows\notepad.exe" });
        manager.AddStart(dock);
        manager.AddTaskbarButton(dock, DockItemKind.ShowDesktop);
        manager.AddTaskbarButton(dock, DockItemKind.TaskView);
        manager.AddTaskbarButton(dock, DockItemKind.Search);
        Assert.Equal(new[] { DockItemKind.Start, DockItemKind.Search, DockItemKind.TaskView, DockItemKind.Action, DockItemKind.ShowDesktop },
            dock.Items.Select(i => i.Kind));
        Assert.Equal(dock.Items.Select(i => i.Kind), new DocksStore(folder).Load().Docks[0].Items.Select(i => i.Kind)); // kept

        foreach (var button in DockManager.TaskbarButtons)
        {
            var action = DockManager.BuiltInAction(button.Kind)!;
            Assert.Equal(HumaActionKind.Keys, action.Kind);
            Assert.NotNull(HumaActions.ParseKeys(action.Target));
        }
        Assert.Null(DockManager.BuiltInAction(DockItemKind.Action));
    }

    [Fact]
    public void Every_text_is_there_in_English_and_Spanish()
    {
        var english = new System.Resources.ResourceManager("MagicDocks.Resources.Strings", typeof(DockSettings).Assembly);
        foreach (var culture in new[] { "en", "es" })
        {
            var set = english.GetResourceSet(new System.Globalization.CultureInfo(culture), true, true)!;
            Assert.Equal(culture == "es" ? "Cajones mágicos" : "Magic docks", set.GetString("DockPageTitle"));
            Assert.False(string.IsNullOrWhiteSpace(set.GetString("DockModeBelow")));
        }
        Assert.Equal("Dock 2", string.Format(english.GetString("DockDefaultName", new System.Globalization.CultureInfo("en"))!, 2));
        Assert.Equal("Cajón 2", string.Format(english.GetString("DockDefaultName", new System.Globalization.CultureInfo("es"))!, 2));
    }
}

/// <summary>v0.22: open windows on docks, grouped by app as on the taskbar.</summary>
public class RunningWindowsTests
{
    private static readonly Guid Here = Guid.NewGuid(), There = Guid.NewGuid();

    private static TrackedWindow Win(int handle, string? appId, string program = @"C:\Apps\app.exe", Guid? desktop = null, bool minimized = false) =>
        new((IntPtr)handle, $"window {handle}", handle, program, IntPtr.Zero, desktop ?? Here, minimized, appId);

    [Fact]
    public void Windows_group_by_their_app_id_or_else_their_program()
    {
        Assert.Equal("Microsoft.WindowsTerminal", Win(1, "Microsoft.WindowsTerminal").Group);
        Assert.Equal(@"c:\apps\app.exe", Win(2, null, @"C:\Apps\App.exe").Group);
        Assert.Equal("process:7", new TrackedWindow((IntPtr)7, "", 7, null, IntPtr.Zero, null, false).Group);
    }

    [Fact]
    public void A_window_group_is_one_button_whatever_its_apps_with_its_tab_in_front_first()
    {
        var apps = new RunningApps();
        var a1 = Win(1, "A"); var b = Win(2, "B"); var c = Win(3, "C"); var a2 = Win(4, "A");
        // Windows 2, 3 and 4 are grouped (tabs in that order), with 3 in front.
        var view = new WindowGroupView("g1", "Work", new[] { (IntPtr)2, (IntPtr)3, (IntPtr)4 }, (IntPtr)3);
        WindowGroupInfo.Lookup = h => h is 2 or 3 or 4 ? view : null;
        try
        {
            var groups = apps.Groups(new[] { a1, b, c, a2 }, _ => true);
            Assert.Equal(2, groups.Count);
            Assert.Equal(new[] { a1 }, groups[0].Windows); // A's other window isn't in the group
            Assert.Equal(WindowGroupInfo.KeyPrefix + "g1", groups[1].Group);
            Assert.Equal(new[] { c, b, a2 }, groups[1].Windows);
            Assert.Equal("Work", groups[1].WindowGroup?.Name);
            // Not combining apps' windows still leaves a window group as one button.
            Assert.Equal(2, RunningApps.Separate(groups).Count);
            // A pinned app doesn't take a window out of its group.
            var (pinned, rest) = RunningApps.Split(groups, new AppKey?[] { new(AppId: "B", Program: null) });
            Assert.Null(pinned[0]);
            Assert.Equal(2, rest.Count);
        }
        finally
        {
            WindowGroupInfo.Lookup = null;
        }
    }

    [Fact]
    public void Not_combined_each_window_gets_its_own_button_in_the_same_order()
    {
        var apps = new RunningApps();
        var a1 = Win(1, "A"); var b = Win(2, "B"); var a2 = Win(3, "A");
        var separate = RunningApps.Separate(apps.Groups(new[] { a1, b, a2 }, _ => true));
        Assert.Equal(new[] { a1, a2, b }, separate.Select(g => g.First));
        Assert.Equal(3, separate.Select(g => g.Group).Distinct().Count());
        Assert.Equal("B", separate[2].Group); // a lone window keeps its group
    }

    [Fact]
    public void Groups_keep_their_place_while_any_window_of_theirs_is_open()
    {
        var apps = new RunningApps();
        var a1 = Win(1, "A"); var b = Win(2, "B"); var a2 = Win(3, "A");
        var groups = apps.Groups(new[] { a1, b, a2 }, _ => true);
        Assert.Equal(new[] { "A", "B" }, groups.Select(g => g.Group));
        Assert.Equal(new[] { a1, a2 }, groups[0].Windows);

        // A's first window closes: A stays first; a new app goes at the end.
        var c = Win(4, "C");
        groups = apps.Groups(new[] { c, b, a2 }, _ => true);
        Assert.Equal(new[] { "A", "B", "C" }, groups.Select(g => g.Group));

        // A closes, then opens again: now it's last.
        apps.Groups(new[] { b, c }, _ => true);
        groups = apps.Groups(new[] { Win(5, "A"), b, c }, _ => true);
        Assert.Equal(new[] { "B", "C", "A" }, groups.Select(g => g.Group));

        // Windows a dock doesn't show leave their group out, if that empties it.
        groups = apps.Groups(new[] { Win(5, "A"), b, c }, w => w.Group != "C");
        Assert.Equal(new[] { "B", "A" }, groups.Select(g => g.Group));
    }

    [Fact]
    public void Clicking_an_app_brings_back_its_last_window_or_the_next_one()
    {
        var apps = new RunningApps();
        var w1 = Win(1, "A"); var w2 = Win(2, "A"); var w3 = Win(3, "A");
        var group = apps.Groups(new[] { w1, w2, w3 }, _ => true)[0];
        apps.Activated(w2.Handle);
        apps.Activated((IntPtr)99); // another app's window
        Assert.Equal(w2, apps.Next(group, (IntPtr)99)); // the one used last
        Assert.Equal(w3, apps.Next(group, w2.Handle));  // one of them in front: the next
        Assert.Equal(w1, apps.Next(group, w3.Handle));  // round again
    }

    [Fact]
    public void A_dock_shows_this_screens_or_this_desktops_windows_or_all()
    {
        var here = Win(1, "A", desktop: Here);
        var there = Win(2, "A", desktop: There);
        const string Dock = @"\.\DISPLAY1", Other = @"\.\DISPLAY2";
        Assert.True(RunningApps.Shows(DockWindows.All, there, Dock, Other, Here));
        Assert.Equal(Enum.GetValues<DockWindows>().Order(), DockManager.RunningChoices.Select(c => c.Which).Order()); // every one can be chosen
        Assert.False(RunningApps.Shows(DockWindows.None, here, Dock, Dock, Here));
        Assert.True(RunningApps.Shows(DockWindows.ThisDesktop, here, Dock, Other, Here));
        Assert.False(RunningApps.Shows(DockWindows.ThisDesktop, there, Dock, Dock, Here));
        Assert.False(RunningApps.Shows(DockWindows.ThisScreen, here, Dock, Other, Here));
        Assert.True(RunningApps.Shows(DockWindows.ThisScreen, there, Dock, Dock, Here));
        Assert.False(RunningApps.Shows(DockWindows.ThisScreenAndDesktop, there, Dock, Dock, Here));
        Assert.True(RunningApps.Shows(DockWindows.ThisScreenAndDesktop, here, Dock, Dock, Here));
        // Windows that don't say where they are are shown.
        Assert.True(RunningApps.Shows(DockWindows.ThisScreenAndDesktop, Win(3, "A") with { Desktop = null }, Dock, null, Here));
    }

    [Fact]
    public void A_pinned_item_knows_its_app_by_program_shortcut_or_app_id()
    {
        Assert.Equal(new AppKey(null, @"C:\Apps\app.exe"), DockManager.AppKeyFor(@"C:\Apps\app.exe"));
        Assert.Equal(new AppKey("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", null),
            DockManager.AppKeyFor(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"));
        // A shortcut: the app ID it sets, else the program it starts; a shortcut to a document isn't an app.
        Assert.Equal(new AppKey("Chrome.Profile2", null), DockManager.AppKeyFor(@"C:\l\chrome.lnk", _ => ("Chrome.Profile2", @"C:\c\chrome.exe")));
        Assert.Equal(new AppKey(null, @"C:\c\chrome.exe"), DockManager.AppKeyFor(@"C:\l\chrome.lnk", _ => (null, @"C:\c\chrome.exe")));
        Assert.Null(DockManager.AppKeyFor(@"C:\l\notes.lnk", _ => (null, @"C:\d\notes.txt")));
        Assert.Null(DockManager.AppKeyFor(@"C:\d\notes.txt"));
        Assert.Null(DockManager.AppKeyFor(@"C:\d"));
    }

    [Fact]
    public void Pinned_apps_take_their_windows_and_the_rest_show_after_the_items()
    {
        var apps = new RunningApps();
        var code1 = Win(1, null, @"C:\Code\Code.exe"); var code2 = Win(2, null, @"C:\Code\code.exe");
        var calc = Win(3, "Calc"); var other = Win(4, null, @"C:\Other\other.exe");
        var groups = apps.Groups(new[] { code1, calc, other, code2 }, _ => true);
        var (pinned, others) = RunningApps.Split(groups, new AppKey?[]
        {
            null,                              // a folder or a document
            new(null, @"c:\code\code.exe"),  // the program (any case)
            new("Calc", null),                 // a store app
            new("Paint", null),                // not open
        });
        Assert.Null(pinned[0]);
        Assert.Equal(new[] { code1, code2 }, pinned[1]!.Windows);
        Assert.Equal(new[] { calc }, pinned[2]!.Windows);
        Assert.Null(pinned[3]);
        Assert.Equal(new[] { other }, others.Single().Windows);

        // Pinned twice: the first item has its windows.
        (pinned, _) = RunningApps.Split(groups, new AppKey?[] { new("Calc", null), new("Calc", null) });
        Assert.NotNull(pinned[0]);
        Assert.Null(pinned[1]);

        // An item by app ID doesn't take the program's windows that give another ID.
        Assert.False(new AppKey("Chrome.Profile2", null).Matches(Win(5, "Chrome", @"C:\c\chrome.exe")));
    }

    [Fact]
    public void The_settings_are_kept_and_open_windows_are_off_by_default()
    {
        Assert.Equal(DockWindows.None, new DockSettings().RunningWindows);
        Assert.True(new DockSettings().CombineWindows);
        Assert.True(new DocksConfig().AppReports); // progress and badges: on
        var folder = Path.Combine(Path.GetTempPath(), "huma-tests", "running-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DocksStore(folder);
            store.Save(new DocksConfig { AppReports = true, Docks = { new DockSettings { RunningWindows = DockWindows.ThisScreenAndDesktop, CombineWindows = false } } });
            var loaded = store.Load();
            Assert.Equal(DockWindows.ThisScreenAndDesktop, loaded.Docks[0].RunningWindows);
            Assert.False(loaded.Docks[0].CombineWindows);
            Assert.True(loaded.AppReports);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}

/// <summary>v0.23: the notification area on docks.</summary>
public class TrayTests
{
    private static NotificationIcon Icon(string identity, long order, bool hidden = false) =>
        new() { Key = identity, Identity = identity, Order = order, Hidden = hidden };

    [Fact]
    public void Icons_go_to_the_overflow_unless_set_and_shown_ones_keep_their_order()
    {
        var icons = new[] { Icon("a", 1), Icon("b", 2), Icon("c", 3), Icon("d", 4), Icon("hidden by its program", 5, hidden: true) };
        var settings = new List<TrayIconSetting>
        {
            new() { Identity = "c", Place = TrayPlace.Shown },
            new() { Identity = "a", Place = TrayPlace.Shown },
            new() { Identity = "b", Place = TrayPlace.Hidden },
            new() { Identity = "hidden by its program", Place = TrayPlace.Shown },
        };
        Assert.Equal(new[] { "c", "a" }, TrayLayout.Arrange(icons, settings, TrayPlace.Shown).Select(i => i.Identity));
        Assert.Equal(new[] { "d" }, TrayLayout.Arrange(icons, settings, TrayPlace.Overflow).Select(i => i.Identity));
        Assert.Equal(new[] { "b" }, TrayLayout.Arrange(icons, settings, TrayPlace.Hidden).Select(i => i.Identity));
        Assert.Equal(TrayPlace.Overflow, TrayLayout.PlaceOf(settings, "never seen"));
    }

    [Fact]
    public void A_shown_icon_moves_among_the_shown_ones_and_no_further()
    {
        var settings = new List<TrayIconSetting>
        {
            new() { Identity = "hidden", Place = TrayPlace.Hidden },
            new() { Identity = "a", Place = TrayPlace.Shown },
            new() { Identity = "b", Place = TrayPlace.Shown },
        };
        var shown = new[] { "a", "b" };
        var moved = TrayLayout.Move(settings, shown, "b", -1);
        Assert.Equal(new[] { "b", "a", "hidden" }, moved.Select(s => s.Identity));
        Assert.Same(settings, TrayLayout.Move(settings, shown, "a", -1)); // first already
        Assert.Same(settings, TrayLayout.Move(settings, shown, "b", +1)); // last already
    }

    [Fact]
    public void An_icon_dragged_onto_a_dock_is_shown_where_it_was_dropped()
    {
        var settings = new List<TrayIconSetting>
        {
            new() { Identity = "a", Place = TrayPlace.Shown },
            new() { Identity = "b", Place = TrayPlace.Shown },
            new() { Identity = "o", Place = TrayPlace.Overflow },
        };
        var fromOverflow = TrayLayout.ShowAt(settings, new[] { "a", "b" }, "o", 1);
        Assert.Equal(new[] { "a", "o", "b" }, fromOverflow.Select(s => s.Identity));
        Assert.All(fromOverflow, s => Assert.Equal(TrayPlace.Shown, s.Place));

        var along = TrayLayout.ShowAt(fromOverflow, new[] { "a", "o", "b" }, "a", 2); // moved to the end
        Assert.Equal(new[] { "o", "b", "a" }, along.Select(s => s.Identity));
        var unknown = TrayLayout.ShowAt(along, new[] { "o", "b", "a" }, "new", 99); // never seen before: added, last
        Assert.Equal("new", unknown[3].Identity);
        Assert.Equal(TrayPlace.Shown, unknown[3].Place);
    }

    [Fact]
    public void Places_are_kept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DocksStore(folder);
            store.Save(new DocksConfig { TrayIcons = { new TrayIconSetting { Identity = "{x}", Place = TrayPlace.Shown, Name = "X" } } });
            var loaded = store.Load().TrayIcons.Single();
            Assert.Equal(("{x}", TrayPlace.Shown, "X"), (loaded.Identity, loaded.Place, loaded.Name));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Widgets_on_a_dock_keep_their_options()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DocksStore(folder);
            var dock = new DockSettings();
            dock.Items.Add(new DockItem
            {
                Kind = DockItemKind.Widget,
                Widget = new Huma.Core.Widgets.WidgetSettings { Kind = Huma.Core.Widgets.WidgetKind.Clock, Seconds = true, TimeZones = new() { "Tokyo Standard Time" } },
            });
            dock.Items.Add(new DockItem { Kind = DockItemKind.Separator });
            store.Save(new DocksConfig { Docks = { dock } });
            var items = store.Load().Docks.Single().Items;
            var clock = items[0].Widget!;
            Assert.Equal((DockItemKind.Widget, Huma.Core.Widgets.WidgetKind.Clock, true, true), (items[0].Kind, clock.Kind, clock.Seconds, clock.Date));
            Assert.Equal(new[] { "Tokyo Standard Time" }, clock.TimeZones);
            Assert.Null(items[1].Widget); // other items carry none
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_desktop_widget_s_place_is_kept_as_shares_of_the_work_area()
    {
        var work = new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
        var window = new RECT { Left = 910, Top = 240, Right = 1010, Bottom = 300 };
        var (x, y) = MagicDocks.Views.DesktopWidgetPlace.Share(window, work);
        Assert.Equal((0.5, 0.2449), (x, y));
        Assert.Equal((910, 240), MagicDocks.Views.DesktopWidgetPlace.At(x, y, 100, 60, work));
        // Another resolution: the same shares, still inside the screen.
        var bigger = new RECT { Left = 0, Top = 0, Right = 3440, Bottom = 1392 };
        Assert.Equal((1670, 326), MagicDocks.Views.DesktopWidgetPlace.At(x, y, 100, 60, bigger));
        // Dragged partly off the screen: kept at its edge.
        Assert.Equal((1.0, 0.0), MagicDocks.Views.DesktopWidgetPlace.Share(new RECT { Left = 1900, Top = -20, Right = 2000, Bottom = 40 }, work));
        // A second screen to the left (negative coordinates).
        var left = new RECT { Left = -1920, Top = 0, Right = 0, Bottom = 1080 };
        Assert.Equal((-1920, 1020), MagicDocks.Views.DesktopWidgetPlace.At(0, 1, 100, 60, left));
    }

    [Fact]
    public void Desktop_widgets_are_kept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "huma-docks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DocksStore(folder);
            store.Save(new DocksConfig
            {
                DesktopWidgets = { new DesktopWidget { Widget = new() { Kind = Huma.Core.Widgets.WidgetKind.Cpu }, Monitor = @"\.\DISPLAY2", X = 0.25, Y = 0.75, Size = 96, Pages = new() { 1 } } },
            });
            var loaded = store.Load().DesktopWidgets.Single();
            Assert.Equal((Huma.Core.Widgets.WidgetKind.Cpu, @"\.\DISPLAY2", 0.25, 0.75, 96), (loaded.Widget.Kind, loaded.Monitor, loaded.X, loaded.Y, loaded.Size));
            Assert.Equal(new[] { 1 }, loaded.Pages);
            Assert.Null(loaded.VirtualDesktops);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}

public class TaskbarHiderTests
{
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Fact]
    public void A_hidden_taskbar_gives_its_band_to_windows_and_takes_it_back()
    {
        var bounds = R(3440, 0, 5360, 1080);
        var bar = R(3440, 1032, 5360, 1080);
        Assert.Equal(DockEdge.Bottom, TaskbarHider.EdgeOf(bar, bounds));
        Assert.Equal(DockEdge.Left, TaskbarHider.EdgeOf(R(3440, 0, 3488, 1080), bounds));
        Assert.Equal(DockEdge.Top, TaskbarHider.EdgeOf(R(3440, 0, 5360, 48), bounds));

        // Explorer's area stops at the taskbar: widened over it; a dock reserving above it keeps its share.
        Assert.Equal(R(3440, 0, 5360, 1080), TaskbarHider.Widen(R(3440, 0, 5360, 1032), bounds, DockEdge.Bottom, 48, 0, false));
        Assert.Equal(R(3440, 0, 5360, 1022), TaskbarHider.Widen(R(3440, 0, 5360, 974), bounds, DockEdge.Bottom, 48, 58, false));
        // Already widened (or the taskbar isn't in it): left as it is.
        Assert.Equal(R(3440, 0, 5360, 1080), TaskbarHider.Widen(R(3440, 0, 5360, 1080), bounds, DockEdge.Bottom, 48, 0, false));

        Assert.Equal(R(3440, 0, 5360, 1032), TaskbarHider.Narrow(R(3440, 0, 5360, 1080), bar, DockEdge.Bottom));
        Assert.Equal(R(3440, 0, 5360, 1022), TaskbarHider.Narrow(R(3440, 0, 5360, 1022), bar, DockEdge.Bottom));
    }

    /// <summary>A dock thicker than the taskbar reserves more than the taskbar's band: the area stops before the taskbar's place, and it's still right.</summary>
    [Fact]
    public void A_dock_thicker_than_the_taskbar_doesnt_count_as_hiding_that_failed()
    {
        var bounds = R(0, 0, 2736, 1824);
        var explorers = R(0, 0, 2736, 1604);       // less the taskbar and a dock of 124
        var set = TaskbarHider.Widen(explorers, bounds, DockEdge.Bottom, 96, 124, false);
        Assert.Equal(R(0, 0, 2736, 1700), set);
        Assert.Equal(set, TaskbarHider.Widen(set, bounds, DockEdge.Bottom, 96, 124, false)); // and stays so
    }

    /// <summary>Windows' own auto-hide: the taskbar takes nothing from windows, so there's nothing to give them or take back.</summary>
    [Theory]
    [InlineData(DockEdge.Bottom)]
    [InlineData(DockEdge.Top)]
    [InlineData(DockEdge.Left)]
    [InlineData(DockEdge.Right)]
    public void A_taskbar_that_hides_by_itself_has_no_band(DockEdge edge)
    {
        var bounds = R(0, 0, 2736, 1824);
        var band = TaskbarHider.AtEdge(bounds, edge);
        foreach (var work in new[] { bounds, R(124, 124, 2612, 1700) })
        {
            Assert.Equal(work, TaskbarHider.Widen(work, bounds, edge, 96, work.Equals(bounds) ? 0 : 124, true));
            Assert.Equal(work, TaskbarHider.Narrow(work, band, edge));
        }
    }

    /// <summary>Some Windows builds keep the taskbar's band clear though it hides by itself: under the docks' (90 of 48 and 42), or in the same place (48).</summary>
    [Theory]
    [InlineData(1350, 42, 1398)]
    [InlineData(1392, 42, 1398)]
    [InlineData(1392, 0, 1440)]
    [InlineData(1398, 42, 1398)] // only the dock's: right as it is
    [InlineData(1392, 48, 1392)] // a dock as thick as the taskbar: its own
    [InlineData(1410, 0, 1410)]  // another program's bar
    public void A_taskbar_that_hides_by_itself_but_keeps_its_band_gives_it_too(int explorers, int dock, int wanted)
    {
        var bounds = R(0, 0, 3440, 1440);
        Assert.Equal(R(0, 0, 3440, wanted), TaskbarHider.Widen(R(0, 0, 3440, explorers), bounds, DockEdge.Bottom, 48, dock, true));
    }

    /// <summary>A dock grew or shrank, and Explorer left the area HDE set as it was: it follows the dock.</summary>
    [Theory]
    [InlineData(1040, 40, 42, 1038)] // its first open window
    [InlineData(1038, 42, 40, 1040)]
    [InlineData(1040, 40, 0, 1080)]  // the dock went away
    [InlineData(1010, 40, 42, 1008)] // another program's bar of 30 beyond the dock stays clear
    public void The_space_for_windows_follows_a_dock_that_changes_size(int work, int was, int kept, int wanted)
    {
        var bounds = R(3440, 0, 5360, 1080);
        Assert.Equal(R(3440, 0, 5360, wanted), TaskbarHider.Follow(R(3440, 0, 5360, work), bounds, DockEdge.Bottom, was, kept));
    }

    [Fact]
    public void Windows_never_reach_under_a_dock_that_keeps_its_space()
    {
        var bounds = R(0, 0, 1920, 1080);
        foreach (var autoHide in new[] { true, false })
        {
            Assert.Equal(R(0, 0, 1920, 1038), TaskbarHider.Widen(R(0, 0, 1920, 1040), bounds, DockEdge.Bottom, 48, 42, autoHide));
            Assert.Equal(R(42, 0, 1920, 1080), TaskbarHider.Widen(bounds, bounds, DockEdge.Left, 48, 42, autoHide));
        }
    }

    [Fact]
    public void A_reserving_dock_moves_over_the_hidden_taskbar_to_the_edge()
    {
        var band = R(4000, 974, 4400, 1032);
        Assert.Equal(R(4000, 1022, 4400, 1080), MagicDocks.Views.DockWindow.Shift(band, DockEdge.Bottom, 48));
        Assert.Equal(R(52, 0, 110, 400), MagicDocks.Views.DockWindow.Shift(R(100, 0, 158, 400), DockEdge.Left, 48));
        Assert.Equal(band, MagicDocks.Views.DockWindow.Shift(band, DockEdge.Bottom, 0));
    }
}

public class DesktopWidgetSnapshotTests
{
    [Fact]
    public void Desktop_widgets_go_into_a_snapshot_and_come_back_as_they_were()
    {
        var widgets = new List<DesktopWidget>
        {
            new() { Widget = new Huma.Core.Widgets.WidgetSettings { Kind = Huma.Core.Widgets.WidgetKind.Note, Text = "Hello" }, X = 0.25, Y = 0.75, Size = 96, Pages = new() { 1 } },
            new() { Widget = new Huma.Core.Widgets.WidgetSettings { Kind = Huma.Core.Widgets.WidgetKind.Clock }, Monitor = @"\\.\DISPLAY2" },
        };
        var node = DocksStore.ToNode(widgets)!;
        Assert.Equal("Note", node[0]!["Widget"]!["Kind"]!.GetValue<string>()); // as docks.json has them
        var back = DocksStore.WidgetsFrom(node)!;
        Assert.Equal(widgets.Select(w => (w.Id, w.Widget.Kind, w.X, w.Y, w.Size, w.Monitor)), back.Select(w => (w.Id, w.Widget.Kind, w.X, w.Y, w.Size, w.Monitor)));
        Assert.Equal("Hello", back[0].Widget.Text);
        Assert.Equal(new[] { 1 }, back[0].Pages);
        Assert.Null(DocksStore.WidgetsFrom(System.Text.Json.Nodes.JsonNode.Parse("""{"not":"a list"}""")!));
    }

    [Fact]
    public void A_middle_click_starts_the_program_again_but_never_a_host_of_other_apps_windows()
    {
        Assert.Equal(@"C:\Tools\editor.exe", Huma.Core.Native.WindowApps.StartTarget(null, @"C:\Tools\editor.exe"));
        Assert.Equal(@"C:\Tools\editor.exe", Huma.Core.Native.WindowApps.StartTarget("Not.A.Known.App", @"C:\Tools\editor.exe"));
        Assert.Null(Huma.Core.Native.WindowApps.StartTarget(null, @"C:\Windows\System32\ApplicationFrameHost.exe"));
        Assert.Null(Huma.Core.Native.WindowApps.StartTarget(null, null));
    }
}
