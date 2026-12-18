using MagicTabs.Models;

namespace MagicTabs.Services;

/// <summary>A group of windows: its tabs in order, and the one in front.</summary>
internal sealed class WindowGroup
{
    public Guid Id { get; } = Guid.NewGuid();
    public string? Name { get; set; }
    public List<IntPtr> Members { get; } = new();
    public IntPtr Front { get; set; }
    /// <summary>Until then, window events about its members are HDE's own doing (minimizing them together, say).</summary>
    public long QuietUntil { get; set; }
    public Views.TabStrip? Strip { get; set; }
    /// <summary>The size the window in front was last made to grow to (so it's tried once, not for ever); null when all fit.</summary>
    public (int Width, int Height)? Grown { get; set; }
}

/// <summary>The decisions about groups that don't need any windows (so they can be tested).</summary>
internal static class GroupLogic
{
    /// <summary>The index <paramref name="delta"/> tabs on from <paramref name="index"/>, round the ends.</summary>
    public static int Step(int count, int index, int delta) => count <= 0 ? -1 : ((index + delta) % count + count) % count;

    /// <summary>
    /// The tab in front after <paramref name="removed"/> leaves: the same if it wasn't the one in
    /// front, else the one after it (the one before, if it was the last). Zero when none is left.
    /// </summary>
    public static IntPtr FrontAfterRemoving(IReadOnlyList<IntPtr> members, IntPtr removed, IntPtr front)
    {
        if (removed != front) return front;
        var at = IndexOf(members, removed);
        var rest = members.Where(m => m != removed).ToList();
        if (rest.Count == 0) return IntPtr.Zero;
        return rest[Math.Clamp(at, 0, rest.Count - 1)];
    }

    private static int IndexOf(IReadOnlyList<IntPtr> list, IntPtr item)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == item) return i;
        return -1;
    }

    /// <summary>Moves the item at <paramref name="from"/> to <paramref name="to"/> (both in range, else nothing).</summary>
    public static void Move<T>(List<T> list, int from, int to)
    {
        if (from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to) return;
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }

    /// <summary>
    /// What a program's new window does: null when it isn't grouped by itself (no rule, or the
    /// program is never grouped).
    /// </summary>
    public static GroupRule? RuleFor(string? program, IEnumerable<GroupRule> rules, IEnumerable<string> never)
    {
        if (string.IsNullOrEmpty(program) || IsNever(program, never)) return null;
        return rules.FirstOrDefault(r => string.Equals(r.Program, program, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsNever(string? program, IEnumerable<string> never) =>
        !string.IsNullOrEmpty(program) && never.Contains(program, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each tab's width: <paramref name="preferred"/> while they fit in <paramref name="available"/>,
    /// else shared out equally (never less than <paramref name="least"/>; the strip is cut off then).
    /// </summary>
    public static double TabWidth(int count, double available, double preferred, double least) =>
        count <= 0 ? 0 : Math.Max(least, Math.Min(preferred, Math.Floor(available / count)));

    /// <summary>Which tab <paramref name="x"/> (from the strip's left) falls on, while dragging one along it.</summary>
    public static int TabAt(double x, double tabWidth, int count) =>
        count <= 0 || tabWidth <= 0 ? -1 : Math.Clamp((int)Math.Floor(x / tabWidth), 0, count - 1);

    /// <summary>
    /// The members of a group remembered from before a restart that are still the same windows
    /// (<paramref name="same"/>: the window is there and still belongs to that process), and the
    /// tab to put in front. Null when fewer than two are left.
    /// </summary>
    public static (List<IntPtr> Members, IntPtr Front)? StillThere(LiveGroup group, Func<IntPtr, int, bool> same)
    {
        var members = new List<IntPtr>();
        var front = IntPtr.Zero;
        for (var i = 0; i < group.Members.Count; i++)
        {
            var m = group.Members[i];
            var hwnd = new IntPtr(m.Window);
            if (hwnd == IntPtr.Zero || members.Contains(hwnd) || !same(hwnd, m.ProcessId)) continue;
            members.Add(hwnd);
            if (i == group.Front) front = hwnd;
        }
        if (members.Count < 2) return null;
        return (members, front == IntPtr.Zero ? members[0] : front);
    }

    /// <summary>A name for a new saved group, not one already taken ("Group 2" after "Group").</summary>
    public static string FreeName(string wanted, IEnumerable<string> taken)
    {
        var names = new HashSet<string>(taken, StringComparer.CurrentCultureIgnoreCase);
        if (!names.Contains(wanted)) return wanted;
        for (var i = 2; ; i++)
            if (!names.Contains($"{wanted} {i}")) return $"{wanted} {i}";
    }

    /// <summary>
    /// The size the window in front needs so that no tab sticks out from behind it, when one of
    /// them can't be made as small as it (a program's own smallest size): the biggest of their
    /// frames, each way. Null when they all fit (a few pixels either way are rounding).
    /// </summary>
    public static (int Width, int Height)? Fit(
        (int Left, int Top, int Right, int Bottom) front,
        IEnumerable<(int Left, int Top, int Right, int Bottom)> others)
    {
        const int slack = 2;
        int width = front.Right - front.Left, height = front.Bottom - front.Top;
        int needW = width, needH = height;
        foreach (var o in others)
        {
            needW = Math.Max(needW, o.Right - o.Left);
            needH = Math.Max(needH, o.Bottom - o.Top);
        }
        return needW > width + slack || needH > height + slack ? (needW, needH) : null;
    }

    /// <summary>
    /// Where a window goes to sit exactly over another's frame: <paramref name="target"/> is the
    /// frame to cover (as Windows draws it), and <paramref name="window"/>/<paramref name="frame"/>
    /// the window's own rectangle and its drawn frame (programs' invisible borders differ).
    /// </summary>
    public static (int Left, int Top, int Width, int Height) Cover(
        (int Left, int Top, int Right, int Bottom) target,
        (int Left, int Top, int Right, int Bottom) window,
        (int Left, int Top, int Right, int Bottom) frame)
    {
        var left = target.Left - (frame.Left - window.Left);
        var top = target.Top - (frame.Top - window.Top);
        var right = target.Right + (window.Right - frame.Right);
        var bottom = target.Bottom + (window.Bottom - frame.Bottom);
        return (left, top, right - left, bottom - top);
    }
}
