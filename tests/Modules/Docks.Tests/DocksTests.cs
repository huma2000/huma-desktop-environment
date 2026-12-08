using static Huma.Core.Native.NativeMethods;
using System.Runtime.CompilerServices;
using Docks.Models;
using Docks.Services;

namespace Docks.Tests;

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
                    new DockItem { Action = new HumaAction { Kind = HumaActionKind.Command, Target = "jardines.Search" } },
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
    public void Every_text_is_there_in_English_and_Spanish()
    {
        var english = new System.Resources.ResourceManager("Docks.Resources.Strings", typeof(DockSettings).Assembly);
        foreach (var culture in new[] { "en", "es" })
        {
            var set = english.GetResourceSet(new System.Globalization.CultureInfo(culture), true, true)!;
            Assert.Equal("Docks", set.GetString("DockPageTitle"));
            Assert.False(string.IsNullOrWhiteSpace(set.GetString("DockModeBelow")));
        }
        Assert.Equal("Dock 2", string.Format(english.GetString("DockDefaultName")!, 2));
    }
}
