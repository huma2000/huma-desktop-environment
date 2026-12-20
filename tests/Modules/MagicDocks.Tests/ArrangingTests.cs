using System.IO;
using MagicDocks.Models;
using MagicDocks.Services;
using MagicDocks.Views;

namespace MagicDocks.Tests;

/// <summary>v0.36.6: a dock's items dragged into another order, on the dock or in the settings' list.</summary>
public class ArrangingTests
{
    private static int[] Held(int held, double at, params double[] lengths) =>
        ItemMover.Best(lengths.Length, held, at, order => ItemMover.Places(order, lengths, 0));

    [Fact]
    public void The_item_held_goes_where_it_is_nearest_to()
    {
        Assert.Equal([0, 1, 2], Held(0, 4, 10, 10, 10));
        Assert.Equal([1, 0, 2], Held(0, 8, 10, 10, 10));
        Assert.Equal([1, 2, 0], Held(0, 400, 10, 10, 10));
        Assert.Equal([2, 0, 1], Held(2, -50, 10, 10, 10));
    }

    [Fact]
    public void A_wide_item_and_a_narrow_one_do_not_change_places_back_and_forth()
    {
        // A clock (100) dragged steadily over a small icon (10) and another clock: it only ever goes forwards.
        var places = Enumerable.Range(0, 140).Select(at => Array.IndexOf(Held(0, at, 100, 10, 100), 0)).ToList();
        Assert.Equal(places.Order(), places);
        Assert.Equal([0, 1, 2], places.Distinct());
    }

    [Fact]
    public void The_open_windows_and_the_gap_go_before_the_notification_area_wherever_it_is()
    {
        var at = ItemMover.Places([0, 2, 1], [10, 20, 30], 0, restAt: 1, rest: 100, gap: 50);
        Assert.Equal([0, 190, 160], at.Starts);
        Assert.Equal(10, at.Rest);
        Assert.Equal(30, ItemMover.Places([0, 1], [10, 20], 0, restAt: 2, rest: 5).Rest); // after them all
    }

    [Fact]
    public void Reordering_saves_unless_the_item_is_still_held_and_tells_the_settings()
    {
        var folder = Directory.CreateTempSubdirectory("huma-arrange").FullName;
        try
        {
            var store = new DocksStore(folder);
            using var manager = new DockManager(store);
            var dock = new DockSettings();
            DockItem a = new() { Kind = DockItemKind.Start }, b = new() { Kind = DockItemKind.Separator }, c = new() { Kind = DockItemKind.Search };
            dock.Items.AddRange([a, b, c]);
            manager.Config.Docks.Clear();
            manager.Config.Docks.Add(dock);
            var told = 0;
            manager.DockChanged += changed => told += changed == dock ? 1 : 0;
            manager.Reorder(dock, dock.Current, [c, a, b], keep: false);
            Assert.Equal([c, a, b], dock.Items);
            Assert.Equal(0, told);
            manager.Reorder(dock, dock.Current, [b, c, a]);
            Assert.Equal(1, told);
            Assert.Equal([DockItemKind.Separator, DockItemKind.Search, DockItemKind.Start], new DocksStore(folder).Load().Docks.Single().Items.Select(i => i.Kind));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
