using System.Resources;
using System.Runtime.CompilerServices;
using Groups.Services;
using Groups.Views;

[assembly: Huma.Core.HumaModule(typeof(Groups.GroupsModule))]

namespace Groups;

/// <summary>
/// HDE's window groups: windows of different programs gathered into one, with a tab for each. Off
/// until turned on (Settings → HDE → Modules); once on, windows are grouped only when one is
/// dropped by its title bar on another's, or by a rule the user made.
/// </summary>
public sealed class GroupsModule : IHumaModule
{
    private GroupManager? _manager;
    private readonly GlobalHotkey?[] _keys = new GlobalHotkey?[3];
    private bool _paused;

    public string Id => "groups";

    internal const string NextCommand = "groups.next", PreviousCommand = "groups.previous", UngroupCommand = "groups.ungroup", OpenCommand = "groups.open";

    public void Start(HumaContext context)
    {
        var manager = _manager = new GroupManager(new GroupsStore(), context.Ui);
        manager.Start();
        HumaActions.Register(NextCommand, () => Loc.Get("GroupsNextCommand"), () => manager.Step(1));
        HumaActions.Register(PreviousCommand, () => Loc.Get("GroupsPreviousCommand"), () => manager.Step(-1));
        HumaActions.Register(UngroupCommand, () => Loc.Get("GroupsUngroupCommand"), manager.UngroupForeground);
        HumaActions.Register(OpenCommand, () => Loc.Get("GroupsOpenCommand"), name =>
        {
            if (name is not null) manager.Open(name);
        });
        Shortcut("groups.next", "GroupsNextCommand", () => manager.Settings.NextTabKeys, k => manager.Settings.NextTabKeys = k, 0);
        Shortcut("groups.previous", "GroupsPreviousCommand", () => manager.Settings.PreviousTabKeys, k => manager.Settings.PreviousTabKeys = k, 1);
        Shortcut("groups.ungroup", "GroupsUngroupCommand", () => manager.Settings.UngroupKeys, k => manager.Settings.UngroupKeys = k, 2);
        RegisterKeys();
    }

    private void Shortcut(string id, string titleKey, Func<string?> get, Action<string?> set, int slot)
    {
        HumaShortcuts.Register(new HumaShortcut(id, () => Loc.Get("GroupsPageTitle"), () => Loc.Get(titleKey), get,
            keys =>
            {
                set(keys);
                _manager?.Apply();
                RegisterKeys();
            },
            () => string.IsNullOrWhiteSpace(get()) || _keys[slot]?.Working != false, Pause));
    }

    private void Pause(bool pause)
    {
        _paused = pause;
        RegisterKeys();
    }

    /// <summary>The shortcuts registered with Windows as they're set now (none while paused, when one is being chosen).</summary>
    internal void RegisterKeys()
    {
        for (var i = 0; i < _keys.Length; i++)
        {
            _keys[i]?.Dispose();
            _keys[i] = null;
        }
        if (_manager is not { } m || _paused) return;
        var wanted = new (string? Keys, Action Run, string What)[]
        {
            (m.Settings.NextTabKeys, () => m.Step(1), "the next tab of a window group"),
            (m.Settings.PreviousTabKeys, () => m.Step(-1), "the previous tab of a window group"),
            (m.Settings.UngroupKeys, m.UngroupForeground, "taking a window out of its group"),
        };
        for (var i = 0; i < wanted.Length; i++)
            if (GlobalHotkey.Parse(wanted[i].Keys) is not null)
                _keys[i] = new GlobalHotkey(wanted[i].Keys!, wanted[i].Run, wanted[i].What, 0x4750 + i /* GP */);
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_manager is { } manager)
            yield return new SettingsPage(GroupsPanel.PageId, Loc.Get("GroupsPageTitle"), () => new GroupsPanel(manager));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister("groups.");
        HumaActions.Unregister("groups.");
        foreach (var key in _keys) key?.Dispose();
        Array.Clear(_keys);
        _manager?.Dispose();
        _manager = null;
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class GroupsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Groups.Resources.Strings", typeof(GroupsStrings).Assembly));
#pragma warning restore CA2255
}
