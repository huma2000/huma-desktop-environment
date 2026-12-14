using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Jardines.Models;
using Jardines.Views;

namespace Jardines.Services;

/// <summary>
/// System-wide keyboard shortcuts (RegisterHotKey) for peek, search and desktop pages. Shortcuts
/// are stored as text like "Win+Alt+Space"; one that another app already uses can't be registered,
/// and <see cref="IsRegistered"/> says so (the settings window shows it).
/// </summary>
public static class Hotkeys
{
    public const string Peek = "Peek", Search = "Search", NextPage = "NextPage", PreviousPage = "PreviousPage",
        ToggleGardens = "ToggleGardens", NewGarden = "NewGarden", OpenSettings = "OpenSettings";
    private const string EndPeek = "EndPeek";

    /// <summary>The shortcuts that work all the time (the end-peek key only while peeking).</summary>
    public static readonly string[] Global = { Peek, Search, NextPage, PreviousPage, ToggleGardens, NewGarden, OpenSettings };

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    private static HwndSource? _window;
    private static readonly Dictionary<string, (int Id, Action Action)> Registered = new();
    private static readonly Dictionary<int, Action> ById = new();
    private static readonly HashSet<string> Failed = new();
    private static int _nextId;
    private static bool _suspended;
    private static GardenManager? _manager;

    /// <summary>Creates the hidden window that receives the shortcuts and binds them to the manager.</summary>
    public static void Initialize(GardenManager manager)
    {
        _manager = manager;
        // A message-only window: never shown, only receives WM_HOTKEY.
        _window = new HwndSource(new HwndSourceParameters("Jardines hotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(Hook);

        // The end-peek key (Esc by default) is only taken from other apps while peeking.
        manager.PeekChanged += on =>
        {
            if (on) Register(EndPeek, manager.Config.Shortcuts.EndPeek, () => manager.SetPeek(false));
            else Unregister(EndPeek);
        };
        Bind();
    }

    /// <summary>(Re)registers every shortcut from the settings.</summary>
    public static void Bind()
    {
        if (_manager is not { } m || _suspended) return;
        foreach (var name in Global) Register(name, Get(m.Config.Shortcuts, name), ActionFor(m, name));
    }

    /// <summary>While a shortcut is being typed in the settings, the current ones must not fire.</summary>
    public static void Suspend(bool suspend)
    {
        _suspended = suspend;
        if (suspend)
        {
            foreach (var name in Global) Unregister(name);
        }
        else
        {
            Bind();
        }
    }

    /// <summary>The shortcut text stored for a global shortcut.</summary>
    public static string Get(ShortcutSettings s, string name) => name switch
    {
        Peek => s.Peek,
        Search => s.Search,
        NextPage => s.NextPage,
        PreviousPage => s.PreviousPage,
        ToggleGardens => s.ToggleGardens,
        NewGarden => s.NewGarden,
        _ => s.OpenSettings,
    };

    public static void Set(ShortcutSettings s, string name, string value)
    {
        switch (name)
        {
            case Peek: s.Peek = value; break;
            case Search: s.Search = value; break;
            case NextPage: s.NextPage = value; break;
            case PreviousPage: s.PreviousPage = value; break;
            case ToggleGardens: s.ToggleGardens = value; break;
            case NewGarden: s.NewGarden = value; break;
            default: s.OpenSettings = value; break;
        }
    }

    /// <summary>What a shortcut does; also offered to HUMA's actions as the commands "jardines.Search" and so on.</summary>
    internal static Action ActionFor(GardenManager m, string name) => name switch
    {
        Peek => m.TogglePeek,
        Search => () => SearchWindow.Open(m),
        NextPage => m.NextPage,
        PreviousPage => m.PreviousPage,
        ToggleGardens => m.ToggleQuickHide,
        NewGarden => () => m.CreateGarden(Loc.Get("NewGarden")),
        _ => () => SettingsPanel.Open(m),
    };

    /// <summary>False if the shortcut is set but couldn't be registered (usually: another app has it).</summary>
    public static bool IsRegistered(string name) => !Failed.Contains(name);

    private static void Register(string name, string? gesture, Action action)
    {
        Unregister(name);
        var failedBefore = Failed.Remove(name);
        if (string.IsNullOrWhiteSpace(gesture) || _window is null) return;
        if (!Gestures.TryParseKey(gesture, out var mods, out var key) || !AllowedGlobally(name, mods, key))
        {
            Failed.Add(name);
            return;
        }
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        var id = ++_nextId;
        if (!RegisterHotKey(_window.Handle, id, Gestures.HotkeyModifiers(mods) | MOD_NOREPEAT, vk))
        {
            Failed.Add(name);
            // Rebinding happens often (every settings change): note it once, not every time.
            if (!failedBefore) Log.Error($"The shortcut {gesture} ({name}) is already in use by another app.");
            return;
        }
        Registered[name] = (id, action);
        ById[id] = action;
    }

    /// <summary>
    /// Shortcuts that work in every app need Ctrl, Alt or Win (or a function key), whether typed in the
    /// settings or edited into config.json: a plain key would be taken away from every program.
    /// Only the end-peek key may be plain (Esc), as it's only taken while peeking.
    /// </summary>
    internal static bool AllowedGlobally(string name, Gestures.Mods mods, Key key) =>
        name == EndPeek || (mods & (Gestures.Mods.Ctrl | Gestures.Mods.Alt | Gestures.Mods.Win)) != 0 || key is >= Key.F1 and <= Key.F24;

    private static void Unregister(string name)
    {
        if (!Registered.Remove(name, out var entry) || _window is null) return;
        UnregisterHotKey(_window.Handle, entry.Id);
        ById.Remove(entry.Id);
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && ById.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            try { action(); }
            catch (Exception ex) { Log.Error("Shortcut action failed", ex); }
        }
        return IntPtr.Zero;
    }

    public static void Shutdown()
    {
        foreach (var name in Registered.Keys.ToList()) Unregister(name);
        _window?.Dispose();
        _window = null;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
