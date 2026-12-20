using System.Windows.Threading;
using MagicStart.Models;
using MagicStart.Views;

namespace MagicStart.Services;

/// <summary>
/// HUMA's Start menu, as the module runs it: its settings, the command that opens it (a dock's
/// start button runs it), and the Windows key. The window is made when it opens and let go when it
/// closes, unless it's kept ready (a setting). What it shows (the apps and their icons) is read in
/// the background a moment after HDE starts and kept, so it opens at once the first time too.
/// </summary>
internal sealed class StartMenu : IDisposable
{
    /// <summary>Opens (or closes) HUMA's Start: what the docks' start buttons run.</summary>
    public const string Command = "magicstart.Open";

    /// <summary>Opens Start with a text typed in its search.</summary>
    public const string SearchCommand = "magicstart.search";

    private readonly StartStore _store;
    private readonly Dispatcher _ui;
    private StartWindow? _window;
    private StartLeafMenu? _leaf;
    private LoneWinKey? _key;
    private GlobalHotkey? _hotkey;
    private string? _hotkeyText;
    private bool _hotkeyPaused;
    private DateTime _dismissedAt;

    public StartMenu(StartStore store, Dispatcher ui)
    {
        _store = store;
        _ui = ui;
        Settings = store.Load();
        _quickLinks = new QuickLinkMenu(this);
    }

    private readonly QuickLinkMenu _quickLinks;

    public StartSettings Settings { get; }

    /// <summary>What Start shows, kept between openings (and looked at again at each one, behind what's shown).</summary>
    internal sealed class Contents
    {
        public IReadOnlyList<InstalledApp> Apps { get; set; } = Array.Empty<InstalledApp>();
        public IReadOnlyList<InstalledApp> Searchable { get; set; } = Array.Empty<InstalledApp>();
        /// <summary>By app and size in pixels.</summary>
        public Dictionary<string, System.Windows.Media.ImageSource?> Icons { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Lets go of the icons of what isn't installed any more (it's kept as long as HDE runs).</summary>
        public void KeepOnly(IEnumerable<InstalledApp> apps)
        {
            var ids = apps.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in Icons.Keys.Where(k => !ids.Contains(k[..k.LastIndexOf('|')])).ToList()) Icons.Remove(key);
        }
    }

    internal Contents Memory { get; } = new();

    private DispatcherTimer? _warm;

    /// <summary>A few seconds after the start, once nothing else is going on: the apps read and the window made once.</summary>
    private void WarmSoon()
    {
        _warm = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.ApplicationIdle, async (_, _) =>
        {
            _warm?.Stop();
            _warm = null;
            if (_window is not null) return; // opened already
            try
            {
                var window = new StartWindow(this);
                await window.Warm();
                if (Settings.KeepReady && _window is null) _window = window;
                else window.Close();
            }
            catch (Exception ex)
            {
                Log.Error("Getting the Start menu ready failed", ex);
            }
        }, _ui);
        _warm.Start();
    }

    /// <summary>The settings changed (by the menu itself, or the settings page).</summary>
    public event Action? Changed;

    public void Start()
    {
        HumaActions.Register(Command, () => Loc.Get("StartOpenCommand"), () => Toggle(HumaActions.Origin));
        HumaActions.Register(SearchCommand, () => Loc.Get("StartSearchCommand"), Search);
        FollowKey();
        FollowHotkey();
        WarmSoon();
    }

    /// <summary>Whether the shortcut set works (false: another program has it). True when none is set.</summary>
    public bool HotkeyWorks => string.IsNullOrWhiteSpace(Settings.Hotkey) || _hotkey?.Working == true || _hotkeyPaused;

    /// <summary>While a new shortcut is being pressed in the settings, the current one mustn't open Start.</summary>
    public void PauseHotkey(bool pause)
    {
        _hotkeyPaused = pause;
        FollowHotkey();
    }

    private void FollowHotkey()
    {
        var wanted = _hotkeyPaused ? null : Settings.Hotkey;
        if (wanted == _hotkeyText) return;
        _hotkey?.Dispose();
        _hotkey = null;
        _hotkeyText = wanted;
        if (GlobalHotkey.Parse(wanted) is null) return;
        _hotkey = new GlobalHotkey(wanted!, () =>
        {
            LoneWinKey.AllowForeground();
            Toggle(null);
        }, "Start");
    }

    public void Save()
    {
        _store.Save(Settings);
        Changed?.Invoke();
    }

    /// <summary>Applies a changed setting: saved, the key taken or given back, a kept window let go.</summary>
    public void Apply()
    {
        Save();
        FollowKey();
        FollowHotkey();
        if (!Settings.KeepReady && _window is { IsVisible: false } kept)
        {
            kept.Close();
            _window = null;
        }
    }

    /// <summary>
    /// The Windows key opens HUMA's Start, and Win+X its Win+X menu, while the settings say so;
    /// otherwise they're Windows' again (the hook goes when neither is wanted).
    /// </summary>
    private void FollowKey()
    {
        var wanted = Settings.WindowsKey || Settings.WinXMenu;
        if (wanted && _key is null)
            _key = new LoneWinKey(_ui, () =>
            {
                LoneWinKey.AllowForeground();
                Toggle(null);
            })
            {
                WinXPressed = () =>
                {
                    LoneWinKey.AllowForeground();
                    _quickLinks.Toggle(HumaActions.FindButton?.Invoke(Command));
                },
            };
        else if (!wanted && _key is not null)
        {
            _key.Dispose();
            _key = null;
        }
        if (_key is not null)
        {
            _key.Lone = Settings.WindowsKey;
            _key.WinX = Settings.WinXMenu;
        }
        if (Settings.WinXMenu) HumaActions.Register(QuickLinksCommand, () => Loc.Get("StartQuickLinksCommand"), () => _quickLinks.Toggle(HumaActions.Origin));
        else HumaActions.Unregister(QuickLinksCommand);
    }

    /// <summary>Opens HUMA's Win+X menu: what a right-click on a dock's start button runs, while it's on.</summary>
    public const string QuickLinksCommand = "magicstart.quicklinks";

    /// <summary>Opens it (next to <paramref name="origin"/>, or a dock's start button if there's one), or closes it if it's open.</summary>
    public void Toggle(ActionOrigin? origin)
    {
        if (_window is { IsVisible: true } open)
        {
            open.Dismiss();
            return;
        }
        if (_leaf is { IsOpen: true } leaf)
        {
            leaf.Close();
            return;
        }
        // The click on a start button that just closed it (it lost the focus to that click) doesn't open it again.
        if (origin is not null && DateTime.UtcNow - _dismissedAt < TimeSpan.FromMilliseconds(400)) return;
        if (Cascading)
        {
            if (_leaf is null)
            {
                _leaf = new StartLeafMenu(this);
                _leaf.Closed += () => _dismissedAt = DateTime.UtcNow;
            }
            _leaf.Show(origin ?? HumaActions.FindButton?.Invoke(Command));
            return;
        }
        ShowFull(origin);
    }

    /// <summary>Opens as a cascading menu: chosen, or (automatic) the theme's decor is BeOS's or the Classic one.</summary>
    private bool Cascading => Settings.Style == StartStyle.Cascading || (Settings.Style == StartStyle.Automatic && Theme.Decor is ThemeDecor.Haiku or ThemeDecor.Classic);

    /// <summary>The full Start (also what the cascading menu's search opens).</summary>
    public void ShowFull(ActionOrigin? origin)
    {
        try
        {
            _window ??= new StartWindow(this);
            _window.Present(origin ?? HumaActions.FindButton?.Invoke(Command));
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Start menu failed", ex);
        }
    }

    /// <summary>The full Start with <paramref name="text"/> typed in its search (HUMA's "Find" without the Command Palette).</summary>
    public void Search(string? text)
    {
        try
        {
            _leaf?.Close();
            _window ??= new StartWindow(this);
            _window.Present(HumaActions.Origin ?? HumaActions.FindButton?.Invoke(Command));
            if (!string.IsNullOrEmpty(text)) _window.Type(text);
        }
        catch (Exception ex)
        {
            Log.Error("Opening the Start menu's search failed", ex);
        }
    }

    /// <summary>The window closed itself: hidden if kept ready, otherwise let go.</summary>
    public void Dismissed(StartWindow window)
    {
        _dismissedAt = DateTime.UtcNow;
        _ui.BeginInvoke(() =>
        {
            if (Settings.KeepReady && window == _window)
            {
                window.Hide();
                return;
            }
            window.Close();
            if (window == _window) _window = null;
            MemoryTrim.Soon(TimeSpan.FromSeconds(10));
        });
    }

    public void Dispose()
    {
        HumaActions.Unregister("magicstart.");
        _warm?.Stop();
        _warm = null;
        _key?.Dispose();
        _key = null;
        _hotkey?.Dispose();
        _hotkey = null;
        _window?.Close();
        _window = null;
        _quickLinks.Close();
    }
}
