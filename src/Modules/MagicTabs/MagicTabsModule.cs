using System.Resources;
using System.Runtime.CompilerServices;
using MagicTabs.Models;
using MagicTabs.Services;
using MagicTabs.Views;

[assembly: Huma.Core.HumaModule(typeof(MagicTabs.MagicTabsModule))]

namespace MagicTabs;

/// <summary>
/// HDE's window groups: windows of different programs gathered into one, with a tab for each. Off
/// until turned on (Settings → HDE → Modules); once on, windows are grouped only when one is
/// dropped by its title bar on another's, or by a rule the user made.
/// </summary>
public sealed class MagicTabsModule : IHumaModule
{
    private GroupManager? _manager;
    private readonly GlobalHotkey?[] _keys = new GlobalHotkey?[3];
    private bool _paused;

    public string Id => "magictabs";

    internal const string NextCommand = "magictabs.next", PreviousCommand = "magictabs.previous", UngroupCommand = "magictabs.ungroup", OpenCommand = "magictabs.open";

    private TabsStore? _store;

    /// <summary>The settings read while HDE gets ready.</summary>
    public void Prepare() => (_store = new TabsStore()).ReadAhead();

    public void Start(HumaContext context)
    {
        var manager = _manager = new GroupManager(_store ??= new TabsStore(), context.Ui);
        manager.Start();
        HumaActions.Register(NextCommand, () => Loc.Get("TabsNextCommand"), () => manager.Step(1));
        HumaActions.Register(PreviousCommand, () => Loc.Get("TabsPreviousCommand"), () => manager.Step(-1));
        HumaActions.Register(UngroupCommand, () => Loc.Get("TabsUngroupCommand"), manager.UngroupForeground);
        HumaActions.Register(OpenCommand, () => Loc.Get("TabsOpenCommand"), name =>
        {
            if (name is not null) manager.Open(name);
        });
        Shortcut("magictabs.next", "TabsNextCommand", () => manager.Settings.NextTabKeys, k => manager.Settings.NextTabKeys = k, 0);
        Shortcut("magictabs.previous", "TabsPreviousCommand", () => manager.Settings.PreviousTabKeys, k => manager.Settings.PreviousTabKeys = k, 1);
        Shortcut("magictabs.ungroup", "TabsUngroupCommand", () => manager.Settings.UngroupKeys, k => manager.Settings.UngroupKeys = k, 2);
        RegisterKeys();
    }

    private void Shortcut(string id, string titleKey, Func<string?> get, Action<string?> set, int slot)
    {
        HumaShortcuts.Register(new HumaShortcut(id, () => Loc.Get("TabsPageTitle"), () => Loc.Get(titleKey), get,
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
                _keys[i] = new GlobalHotkey(wanted[i].Keys!, wanted[i].Run, wanted[i].What);
    }

    /// <summary>In HDE's welcome: grouping by dragging, the key to move without grouping, where the tabs go. Works whether the module runs yet or not.</summary>
    public WelcomePart? Welcome()
    {
        var running = _manager;
        var store = new TabsStore();
        var settings = running?.Settings ?? store.Load();
        var (dragBlock, drag) = WelcomeKit.Check(Loc.Get("TabsByDragging"), settings.GroupByDragging);
        var (holdBlock, hold) = WelcomeKit.Choice(Loc.Get("TabsHoldLabel"),
            [("Shift", HoldKey.Shift), ("Ctrl", HoldKey.Ctrl), ("Alt", HoldKey.Alt), (Loc.Get("TabsHoldNone"), HoldKey.None)], settings.HoldToNotGroup);
        var (tabsBlock, tabs) = WelcomeKit.Choice(Loc.Get("TabsTabsLabel"),
            [(Loc.Get("TabsTabsAbove"), TabsPlace.Above), (Loc.Get("TabsTabsTitleBar"), TabsPlace.TitleBar)], settings.Tabs, Loc.Get("TabsTabsHint"));
        return new WelcomePart(
            [WelcomeKit.Step(Loc.Get("TabsPageTitle"), () => WelcomeKit.Page(Loc.Get("MagicTabsHint"), dragBlock, holdBlock, tabsBlock, WelcomeKit.Hint(Loc.Get("TabsLimitsHint"))))],
            () =>
            {
                settings.GroupByDragging = drag.IsChecked == true;
                settings.HoldToNotGroup = WelcomeKit.Chosen(hold, settings.HoldToNotGroup);
                settings.Tabs = WelcomeKit.Chosen(tabs, settings.Tabs);
                if (running is not null) running.Apply();
                else store.Save(settings);
            });
    }

    public IEnumerable<SettingsPage> SettingsPages()
    {
        if (_manager is { } manager)
            yield return new SettingsPage(TabsPanel.PageId, Loc.Get("TabsPageTitle"), () => new TabsPanel(manager));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister("magictabs.");
        HumaActions.Unregister("magictabs.");
        foreach (var key in _keys) key?.Dispose();
        Array.Clear(_keys);
        _manager?.Dispose();
        _manager = null;
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class MagicTabsStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("MagicTabs.Resources.Strings", typeof(MagicTabsStrings).Assembly));
#pragma warning restore CA2255
}
