using MagicDocks.Models;

namespace MagicDocks.Services;

/// <summary>Where notification-area icons go on docks, and in what order (kept apart to be tested).</summary>
internal static class TrayLayout
{
    /// <summary>Where an icon goes: as set, else the overflow (as on Windows' taskbar).</summary>
    public static TrayPlace PlaceOf(IReadOnlyList<TrayIconSetting> settings, string identity) =>
        settings.FirstOrDefault(s => s.Identity == identity)?.Place ?? TrayPlace.Overflow;

    /// <summary>
    /// The icons that go <paramref name="place"/>, leaving out those their program hides: in the
    /// settings' order, then the others in the order they came.
    /// </summary>
    public static IReadOnlyList<NotificationIcon> Arrange(IEnumerable<NotificationIcon> icons, IReadOnlyList<TrayIconSetting> settings, TrayPlace place)
    {
        var order = settings.Select(s => s.Identity).ToList();
        return icons.Where(i => !i.Hidden && PlaceOf(settings, i.Identity) == place)
            .OrderBy(i => order.IndexOf(i.Identity) is var at and >= 0 ? at : int.MaxValue).ThenBy(i => i.Order).ToList();
    }

    /// <summary>
    /// The settings with <paramref name="identity"/> shown on docks at <paramref name="index"/> among
    /// <paramref name="shown"/> (the shown icons' identities, in order; it may be among them or not):
    /// what dragging an icon onto a dock does, from the overflow or from elsewhere on the dock.
    /// </summary>
    public static List<TrayIconSetting> ShowAt(List<TrayIconSetting> settings, IReadOnlyList<string> shown, string identity, int index)
    {
        var order = shown.Where(id => id != identity).ToList();
        order.Insert(Math.Clamp(index, 0, order.Count), identity);
        var moved = order.Select(id => settings.FirstOrDefault(s => s.Identity == id) ?? new TrayIconSetting { Identity = id }).ToList();
        foreach (var setting in moved) setting.Place = TrayPlace.Shown;
        return moved.Concat(settings.Where(s => !moved.Contains(s))).ToList();
    }

    /// <summary>
    /// The settings with <paramref name="identity"/> moved <paramref name="by"/> places among
    /// <paramref name="shown"/> (the shown icons' identities, in order); the same list if it can't move.
    /// </summary>
    public static List<TrayIconSetting> Move(List<TrayIconSetting> settings, IReadOnlyList<string> shown, string identity, int by)
    {
        var order = shown.ToList();
        var at = order.IndexOf(identity);
        var to = at + by;
        if (at < 0 || to < 0 || to >= order.Count) return settings;
        (order[at], order[to]) = (order[to], order[at]);
        // The shown ones first, in their new order; the others keep theirs after them.
        var moved = order.Select(id => settings.FirstOrDefault(s => s.Identity == id) ?? new TrayIconSetting { Identity = id, Place = TrayPlace.Shown }).ToList();
        return moved.Concat(settings.Where(s => !moved.Contains(s))).ToList();
    }
}
