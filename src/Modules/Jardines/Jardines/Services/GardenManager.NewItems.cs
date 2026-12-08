using System.Windows.Threading;
using Jardines.Models;

namespace Jardines.Services;

/// <summary>
/// The "New on the desktop" garden (v0.19): new desktop items land there first and leave after a
/// number of days, for the garden the rules send them to, or back onto the desktop. One per page at
/// most; new items go to the current page's.
/// </summary>
public sealed partial class GardenManager
{
    /// <summary>Aged items are looked at every hour (and at start-up).</summary>
    private readonly DispatcherTimer _newItemsTimer = new() { Interval = TimeSpan.FromHours(1) };

    private void StartNewItems()
    {
        _newItemsTimer.Tick += (_, _) => AgeNewItems();
        _newItemsTimer.Start();
        AgeNewItems();
    }

    /// <summary>The "New on the desktop" garden of the current page, if it has one.</summary>
    public GardenModel? NewItemsGardenNow() =>
        Config.Gardens.FirstOrDefault(g => g.NewItemsDays is not null && g.Kind == GardenKind.Standard && g.Page == Config.CurrentPage);

    /// <summary>A new desktop item: into the "New on the desktop" garden, if there is one. False: the rules decide.</summary>
    private bool TakeNewItem(string path)
    {
        if (NewItemsGardenNow() is not { } inbox) return false;
        AddItems(inbox, new[] { path });
        Config.NewSince[path] = DateTime.Now;
        RequestSave();
        return true;
    }

    /// <summary>
    /// Makes a garden the "New on the desktop" one of its page (or an ordinary one again, with null).
    /// Another one on the same page stops being one.
    /// </summary>
    public void SetNewItemsGarden(GardenModel f, int? days)
    {
        if (f.Kind != GardenKind.Standard) return;
        if (days is not null)
            foreach (var other in Config.Gardens.Where(g => g != f && g.Page == f.Page && g.NewItemsDays is not null))
                other.NewItemsDays = null;
        f.NewItemsDays = days is { } d ? Math.Clamp(d, 1, GardenModel.MaxNewItemsDays) : null;
        AgeNewItems();
        RequestSave();
    }

    /// <summary>
    /// Items that have been new long enough leave: for where the rules send them, or back onto the
    /// desktop near their garden. Never while icons are being dragged (it waits for the next look).
    /// </summary>
    public void AgeNewItems()
    {
        if (_shuttingDown) return;
        var inboxes = Config.Gardens.Where(g => g.NewItemsDays is not null && g.Kind == GardenKind.Standard).ToList();
        var waiting = new HashSet<string>(inboxes.SelectMany(g => g.AllItems), Names);
        // Forget arrival times of items that left by other means (dragged out, deleted).
        foreach (var gone in Config.NewSince.Keys.Where(k => !waiting.Contains(k)).ToList()) Config.NewSince.Remove(gone);
        if (inboxes.Count == 0) return;
        if (IsInteracting || DateTime.UtcNow < _userMovesUntil) return;

        var now = DateTime.Now;
        var changed = false;
        foreach (var inbox in inboxes)
        {
            var leaving = new List<string>();
            foreach (var item in inbox.AllItems)
            {
                // Put in by hand, or before this was the new-items garden: counted from now.
                if (!Config.NewSince.TryGetValue(item, out var since))
                {
                    Config.NewSince[item] = now;
                    changed = true;
                    continue;
                }
                if (NewItems.HasAged(since, inbox.NewItemsDays!.Value, now)) leaving.Add(item);
            }
            if (leaving.Count == 0) continue;

            var toDesktop = new List<string>();
            foreach (var item in leaving)
            {
                Config.NewSince.Remove(item);
                if (MatchRule(item) is { } target && target.Garden != inbox)
                {
                    FollowRule(item, target);
                }
                else
                {
                    toDesktop.Add(item);
                }
            }
            if (toDesktop.Count > 0) ReleaseItems(inbox, toDesktop, at: null);
            LayoutSoon(inbox.Id);
            changed = true;
        }
        if (changed) RequestSave();
    }
}

/// <summary>The "New on the desktop" garden's arithmetic (kept apart for tests).</summary>
public static class NewItems
{
    /// <summary>An item that arrived at <paramref name="since"/> has been new for <paramref name="days"/> days by <paramref name="now"/>.</summary>
    public static bool HasAged(DateTime since, int days, DateTime now) => now - since >= TimeSpan.FromDays(days);
}
