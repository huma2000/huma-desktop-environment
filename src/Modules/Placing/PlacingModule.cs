using System.Resources;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using Placing.Models;
using Placing.Services;
using Placing.Views;

[assembly: Huma.Core.HumaModule(typeof(Placing.PlacingModule))]

namespace Placing;

/// <summary>
/// HDE's window placing: halves, quarters, thirds and two thirds, the middle, maximize and back by
/// keys (and as commands); dragging a window to a screen's edge to snap it; and the layouts to
/// choose from on a window's maximize button or a key. The last two only where Windows' own aren't
/// there at first (HDE as the shell, or Windows' snapping turned off). Turned off, none of it loads.
/// </summary>
public sealed class PlacingModule : IHumaModule
{
    public const string CommandPrefix = "placing.", LayoutsCommand = "placing.layouts";

    private PlacingStore? _store;
    private readonly List<GlobalHotkey> _keys = new();
    private readonly Dictionary<string, GlobalHotkey> _byId = new();
    private bool _paused;
    private DragSnap? _drag;
    private MaximizeHover? _hover;

    public string Id => "placing";

    internal PlacingSettings Settings { get; private set; } = new();

    public void Start(HumaContext context)
    {
        _store = new PlacingStore();
        Settings = _store.Load();
        foreach (var placement in Enum.GetValues<Placement>())
        {
            var p = placement;
            HumaActions.Register(CommandPrefix + p, () => Loc.Get("PlacingPlace" + p), () => WindowPlacer.PlaceFront(p));
            Shortcut(CommandPrefix + p, "PlacingPlace" + p, () => Settings.KeysOf(p), keys => Settings.Keys[p.ToString()] = keys ?? "");
        }
        HumaActions.Register(LayoutsCommand, () => Loc.Get("PlacingPickerTitle"), OpenLayouts);
        Shortcut(LayoutsCommand, "PlacingPickerTitle", () => Settings.PickerKeys, keys => Settings.PickerKeys = keys ?? "");
        Apply(save: false);
    }

    private void Shortcut(string id, string titleKey, Func<string?> get, Action<string?> set) =>
        HumaShortcuts.Register(new HumaShortcut(id, () => Loc.Get("PlacingPageTitle"), () => Loc.Get(titleKey), get,
            keys =>
            {
                set(keys);
                Apply();
            },
            () => string.IsNullOrWhiteSpace(get()) || !_byId.TryGetValue(id, out var key) || key.Working, Pause));

    private void Pause(bool pause)
    {
        _paused = pause;
        RegisterKeys();
    }

    /// <summary>The layouts for the window in front, in the middle of its screen.</summary>
    private static void OpenLayouts()
    {
        var hwnd = WindowPlacer.Front();
        if (hwnd == IntPtr.Zero) return;
        var screen = Screens.Of(hwnd);
        var picker = new LayoutPicker(hwnd, keyboard: true);
        picker.ShowAt((screen.Work.Left + screen.Work.Right) / 2, screen.Work.Top + (screen.Work.Bottom - screen.Work.Top) / 3);
    }

    /// <summary>Saves the settings and starts what they ask for.</summary>
    internal void Apply(bool save = true)
    {
        if (save) _store?.Save(Settings);
        RegisterKeys();
        if (Settings.DragSnap == WhenUse.Off)
        {
            _drag?.Dispose();
            _drag = null;
        }
        else _drag ??= new DragSnap(DragWanted);
        if (Settings.HoverLayouts == WhenUse.Off)
        {
            _hover?.Dispose();
            _hover = null;
        }
        else _hover ??= new MaximizeHover(HoverWanted);
    }

    private void RegisterKeys()
    {
        foreach (var key in _keys) key.Dispose();
        _keys.Clear();
        _byId.Clear();
        if (_paused) return;
        var id = 0x504C; // "PL"
        void Add(string command, string? keys, Action run)
        {
            if (GlobalHotkey.Parse(keys) is null) return;
            var hotkey = new GlobalHotkey(keys!, run, command, id++);
            _keys.Add(hotkey);
            _byId[command] = hotkey;
        }
        foreach (var placement in Enum.GetValues<Placement>())
        {
            var p = placement;
            Add(CommandPrefix + p, Settings.KeysOf(p), () => WindowPlacer.PlaceFront(p));
        }
        Add(LayoutsCommand, Settings.PickerKeys, OpenLayouts);
    }

    // ------------------------------------------------------------ Windows' own

    /// <summary>Windows snaps dragged windows itself (Settings → System → Multitasking → Snap windows; Explorer's).</summary>
    internal static bool WindowsSnaps() =>
        TrayService.ExplorerTray() != IntPtr.Zero && Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WindowArrangementActive", "1") as string != "0";

    /// <summary>Windows shows its snap layouts on the maximize button itself.</summary>
    internal static bool WindowsShowsLayouts() =>
        WindowsSnaps() && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapAssistFlyout", 1) is not 0;

    private DateTime _fancyAsked;
    private bool _fancy;

    /// <summary>PowerToys FancyZones runs: dragging is its (with its own zones).</summary>
    private bool FancyZonesRuns()
    {
        if (DateTime.UtcNow - _fancyAsked < TimeSpan.FromSeconds(15)) return _fancy;
        _fancyAsked = DateTime.UtcNow;
        try { _fancy = System.Diagnostics.Process.GetProcessesByName("PowerToys.FancyZones").Length > 0; }
        catch (InvalidOperationException) { _fancy = false; }
        return _fancy;
    }

    private bool DragWanted() => Settings.DragSnap switch
    {
        WhenUse.Always => true,
        WhenUse.Automatic => !WindowsSnaps() && !FancyZonesRuns(),
        _ => false,
    };

    private bool HoverWanted() => Settings.HoverLayouts switch
    {
        WhenUse.Always => true,
        WhenUse.Automatic => !WindowsShowsLayouts(),
        _ => false,
    };

    public IEnumerable<SettingsPage> SettingsPages()
    {
        yield return new SettingsPage(PlacingPage.PageId, Loc.Get("PlacingPageTitle"), () => new PlacingPage(this));
    }

    public void Stop()
    {
        HumaShortcuts.Unregister(CommandPrefix);
        HumaActions.Unregister(CommandPrefix);
        foreach (var key in _keys) key.Dispose();
        _keys.Clear();
        _byId.Clear();
        _drag?.Dispose();
        _drag = null;
        _hover?.Dispose();
        _hover = null;
    }
}

/// <summary>Registers the module's interface text with HDE's <see cref="Loc"/> as soon as the module loads.</summary>
internal static class PlacingStrings
{
    // On purpose in a library: the text must be there before any of the module's code asks for it.
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => Loc.AddStrings(new ResourceManager("Placing.Resources.Strings", typeof(PlacingStrings).Assembly));
#pragma warning restore CA2255
}
