namespace Groups.Models;

/// <summary>Where a group's tabs are.</summary>
public enum TabsPlace
{
    /// <summary>In a strip just above the window (over its title bar when there's no room above it).</summary>
    Above,
    /// <summary>Over the window's title bar, always.</summary>
    TitleBar,
}

/// <summary>A key held while dragging a window so it doesn't join the one it's dropped on.</summary>
public enum HoldKey
{
    None,
    Shift,
    Ctrl,
    Alt,
}

/// <summary>What a rule does with a program's new windows.</summary>
public enum RuleMode
{
    /// <summary>They're grouped with the program's other windows.</summary>
    WithEachOther,
    /// <summary>They join the group of that name.</summary>
    IntoGroup,
}

/// <summary>A program whose new windows are grouped by themselves.</summary>
public sealed class GroupRule
{
    /// <summary>The program's file name ("notepad.exe").</summary>
    public string Program { get; set; } = "";
    public RuleMode Mode { get; set; } = RuleMode.WithEachOther;
    /// <summary>The group's name, for <see cref="RuleMode.IntoGroup"/>.</summary>
    public string? Group { get; set; }
}

/// <summary>One program of a saved group: started again when the group is opened.</summary>
public sealed class SavedMember
{
    /// <summary>The program's full path.</summary>
    public string Program { get; set; } = "";
    /// <summary>The window's title when the group was saved (shown in the settings).</summary>
    public string? Title { get; set; }
}

/// <summary>A group remembered by its programs, to open again together.</summary>
public sealed class SavedGroup
{
    public string Name { get; set; } = "";
    public List<SavedMember> Members { get; set; } = new();
}

/// <summary>One window of a group as it is now (to group it again if HDE restarts).</summary>
public sealed class LiveMember
{
    public long Window { get; set; }
    public int ProcessId { get; set; }
}

/// <summary>A group as it is now.</summary>
public sealed class LiveGroup
{
    public string? Name { get; set; }
    public List<LiveMember> Members { get; set; } = new();
    /// <summary>The tab in front (an index into <see cref="Members"/>).</summary>
    public int Front { get; set; }
}

/// <summary>The window groups' settings (groups.json).</summary>
public sealed class GroupsSettings
{
    public const int MinDelay = 0, MaxDelay = 5000;
    public const string DefaultNext = "Ctrl+Win+PageDown", DefaultPrevious = "Ctrl+Win+PageUp";

    /// <summary>Dropping a window by its title bar on another's groups them.</summary>
    public bool GroupByDragging { get; set; } = true;
    /// <summary>Held while dragging: the window moves without joining.</summary>
    public HoldKey HoldToNotGroup { get; set; } = HoldKey.Shift;
    public TabsPlace Tabs { get; set; } = TabsPlace.Above;
    /// <summary>How long a new window waits before a rule groups it (some programs move or resize theirs first).</summary>
    public int JoinDelayMilliseconds { get; set; } = 500;
    public List<GroupRule> Rules { get; set; } = new();
    /// <summary>Programs (file names) never grouped, by dragging or by a rule.</summary>
    public List<string> Never { get; set; } = new();
    public string? NextTabKeys { get; set; } = DefaultNext;
    public string? PreviousTabKeys { get; set; } = DefaultPrevious;
    public string? UngroupKeys { get; set; }
    public List<SavedGroup> Saved { get; set; } = new();
    /// <summary>The groups open now, written as they change (grouped again after a restart).</summary>
    public List<LiveGroup> Live { get; set; } = new();

    /// <summary>Missing lists made empty, numbers in range, rules without a program dropped.</summary>
    public GroupsSettings Normalize()
    {
        Rules = (Rules ?? new()).Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Program)).ToList();
        foreach (var r in Rules)
        {
            r.Program = r.Program.Trim();
            if (r.Mode == RuleMode.IntoGroup && string.IsNullOrWhiteSpace(r.Group)) r.Mode = RuleMode.WithEachOther;
        }
        Never = (Never ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Saved = (Saved ?? new()).Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Name)).ToList();
        foreach (var s in Saved) s.Members = (s.Members ?? new()).Where(m => m is not null && !string.IsNullOrWhiteSpace(m.Program)).ToList();
        Live = (Live ?? new()).Where(l => l?.Members is { Count: >= 2 }).ToList();
        JoinDelayMilliseconds = Math.Clamp(JoinDelayMilliseconds, MinDelay, MaxDelay);
        if (!Enum.IsDefined(Tabs)) Tabs = TabsPlace.Above;
        if (!Enum.IsDefined(HoldToNotGroup)) HoldToNotGroup = HoldKey.Shift;
        return this;
    }
}
