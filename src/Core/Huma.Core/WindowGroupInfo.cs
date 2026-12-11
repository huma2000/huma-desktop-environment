namespace Huma.Core;

/// <summary>A window group as other modules see it (the docks show one as a single button).</summary>
/// <param name="Key">The same for as long as the group lasts.</param>
/// <param name="Name">The name the user gave it; null if none.</param>
/// <param name="Members">Its windows, in the order of their tabs.</param>
/// <param name="Front">The window whose tab is in front (the one shown).</param>
public sealed record WindowGroupView(string Key, string? Name, IReadOnlyList<IntPtr> Members, IntPtr Front);

/// <summary>
/// The window groups module's groups, for the other modules: which group a window is in, and
/// word when the groups change. Empty while that module is off. Used on the UI thread.
/// </summary>
public static class WindowGroupInfo
{
    /// <summary>What a window group's windows are grouped by, in place of their app's.</summary>
    public const string KeyPrefix = "windowgroup:";

    /// <summary>Set by the window groups module while it runs.</summary>
    public static Func<IntPtr, WindowGroupView?>? Lookup { get; set; }

    /// <summary>The group <paramref name="window"/> is in; null if none.</summary>
    public static WindowGroupView? Of(IntPtr window)
    {
        try
        {
            return Lookup?.Invoke(window);
        }
        catch (Exception ex)
        {
            Log.Error("Asking for a window's group failed", ex);
            return null;
        }
    }

    /// <summary>A group was made, joined, left, renamed, or another of its tabs came to the front.</summary>
    public static event Action? Changed;

    public static void RaiseChanged() => Changed?.Invoke();
}
