using System.IO;
using System.Windows.Threading;
using Gardens.Models;

namespace Gardens.Services;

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

    // ------------------------------------------------------------ none missed

    /// <summary>The desktop is looked at again now and then, whatever Windows told of it.</summary>
    private readonly DispatcherTimer _catchUpTimer = new() { Interval = TimeSpan.FromMinutes(2) };

    /// <summary>From now on no new item is missed; those that came while HDE wasn't running are sorted at once.</summary>
    public void StartCatchingUp()
    {
        _catchUpTimer.Tick += (_, _) => CatchUp();
        _catchUpTimer.Start();
        CatchUp();
    }

    /// <summary>
    /// Desktop items not seen before are sorted as if they came now: those added while HDE wasn't
    /// running, or that Windows didn't tell of. The ones left loose, or taken out of a garden, were
    /// seen: they stay where they are. The first look only notes what's there.
    /// </summary>
    public void CatchUp()
    {
        if (_shuttingDown || IsInteracting || DateTime.UtcNow < _userMovesUntil) return; // at the next look
        var present = new HashSet<string>(DesktopSetup.DesktopItems(), Names);
        if (Config.DesktopSeen is null)
        {
            Config.DesktopSeen = new HashSet<string>(present, Names);
            RequestSave();
            return;
        }
        // Deleted while HDE wasn't running: one that comes back with its name is new (not while its folder can't be read).
        if (Config.DesktopSeen.RemoveWhere(p => !present.Contains(p) && Directory.Exists(Path.GetDirectoryName(p)) && !File.Exists(p) && !Directory.Exists(p)) > 0) RequestSave();
        foreach (var path in NewItems.Missed(present, Config.DesktopSeen, DateTime.UtcNow, Arrived)) OnDesktopItemCreated(path);
    }

    private static DateTime Arrived(string path)
    {
        try { return File.GetCreationTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>Notes an item as seen. False: it was already.</summary>
    private bool Seen(string path)
    {
        if (Config.DesktopSeen is not { } seen) return true;
        if (!seen.Add(path)) return false;
        RequestSave();
        return true;
    }

    /// <summary>A shortcut no rule took may not have been written in full yet (an installer's): the rules once more in a moment.</summary>
    private void AgainLater(string path)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_shuttingDown || IsInteracting || FindGardenContaining(path) is not null || !IsSortable(path)) return;
            if (MatchRule(path) is { } target) FollowRule(path, target);
        };
        timer.Start();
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

    /// <summary>
    /// What's on the desktop and wasn't seen before. Not what came in the last seconds: it's still
    /// being written, and Windows tells of it.
    /// </summary>
    public static List<string> Missed(IEnumerable<string> present, IReadOnlySet<string> seen, DateTime now, Func<string, DateTime> arrived) =>
        present.Where(p => !seen.Contains(p) && !IsUnfinished(p) && !(now - arrived(p) is var age && age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(3))).ToList();

    private static readonly string[] Unfinished = { ".crdownload", ".part", ".partial", ".opdownload", ".download", ".tmp", ".temp" };

    /// <summary>A name browsers and programs give a file while they write it; renamed when it's done.</summary>
    public static bool IsUnfinished(string path) =>
        Path.GetFileName(path).StartsWith('~') || Unfinished.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
