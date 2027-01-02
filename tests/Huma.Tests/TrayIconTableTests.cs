using Huma.Core.Native;

namespace Huma.Tests;

/// <summary>The notification area's icons, as programs' Shell_NotifyIcon calls change them.</summary>
public class TrayIconTableTests
{
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private const uint Message = 0x1, Icon = 0x2, Tip = 0x4, WithGuid = 0x20, ShowTip = 0x80;
    private static readonly Guid Id = new("7820AE73-23E3-4229-82C1-E41CB67D5B9C");

    private readonly HashSet<IntPtr> _windows = [10, 20];
    private readonly TrayIconTable _table;
    public TrayIconTableTests() => _table = new TrayIconTable(w => _windows.Contains(w), w => $@"C:\App{w}.exe");

    private static TrayService.NotifyData Call(uint message, IntPtr window, uint flags = Message | Icon | Tip, string tip = "tip", Guid guid = default, uint version = 0, uint id = 0) =>
        new(message, window, id, flags | (guid != default ? WithGuid : 0), 0x800, IntPtr.Zero, tip, 0, 0, version, guid);

    /// <summary>What a program is answered while Explorer runs (<paramref name="explorer"/>: what Explorer answers).</summary>
    private bool Answer(TrayService.NotifyData call, bool explorer)
    {
        if (_table.Apply(call, out _)) return true;
        return explorer && !(call.Message == Modify && _table.Missed(call, out _));
    }

    /// <summary>EarTrumpet's way: asked for its icon again, it sends a change, and adds the icon only if that fails.</summary>
    [Fact]
    public void A_program_that_only_changes_its_icon_when_asked_again_gets_it_shown()
    {
        const uint flags = Message | Icon | Tip | ShowTip;
        Assert.False(Answer(Call(Modify, 10, flags), explorer: true)); // told that it failed
        Assert.Single(_table.All);                                     // shown already, even if it does nothing more
        Assert.True(Answer(Call(Add, 10, flags), explorer: false));    // Explorer has it: it says no
        Assert.True(Answer(Call(SetVersion, 10, flags, version: 4), explorer: true));
        Assert.True(Answer(Call(Modify, 10, flags, "50%"), explorer: true));
        var icon = Assert.Single(_table.All);
        Assert.Equal((4u, "50%", 0x800u), (icon.Version, icon.Tip, icon.CallbackMessage));
        Assert.False(Answer(Call(Add, 10, flags), explorer: false));   // added twice: a mistake, as ever
    }

    [Fact]
    public void A_program_that_never_adds_it_again_is_told_only_once()
    {
        Assert.False(Answer(Call(Modify, 10, Tip), explorer: true)); // no picture: nothing to show yet
        Assert.Empty(_table.All);
        Assert.True(Answer(Call(Modify, 10, Tip), explorer: true));
        Assert.True(Answer(Call(Modify, 10), explorer: true));       // its picture came
        Assert.Single(_table.All);
        Assert.True(Answer(Call(Delete, 10), explorer: true));
        Assert.Empty(_table.All);
    }

    [Fact]
    public void An_icon_with_a_guid_comes_back_at_once_when_its_program_starts_again()
    {
        Assert.True(Answer(Call(Add, 10, guid: Id), explorer: true));
        Assert.False(Answer(Call(Add, 20, guid: Id), explorer: false)); // another program's while it's there
        _windows.Remove(10);
        Assert.True(Answer(Call(Add, 20, guid: Id), explorer: true));
        Assert.Equal((IntPtr)20, Assert.Single(_table.All).Window);
        Assert.False(_table.DropClosed());
    }

    [Fact]
    public void An_icon_with_a_guid_is_known_by_its_window_and_number_too()
    {
        Assert.True(Answer(Call(Add, 10, guid: Id, id: 7), explorer: true));
        Assert.True(Answer(Call(Modify, 10, Tip, "new", id: 7), explorer: true));
        Assert.Equal("new", Assert.Single(_table.All).Tip);
        Assert.True(Answer(Call(Delete, 10, id: 7), explorer: true));
        Assert.Empty(_table.All);
    }

    [Fact]
    public void Icons_go_with_their_programs()
    {
        Answer(Call(Add, 10), explorer: true);
        Answer(Call(Modify, 20), explorer: true);
        Assert.Equal(2, _table.All.Count);
        _windows.Clear();
        Assert.True(_table.DropClosed());
        Assert.Empty(_table.All);
        Assert.False(Answer(Call(Modify, 20), explorer: false));
    }
}
