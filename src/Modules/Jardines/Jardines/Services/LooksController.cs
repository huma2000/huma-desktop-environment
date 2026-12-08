using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jardines.Models;
using Jardines.Native;
using Jardines.Views;
using static Huma.Core.Native.NativeMethods;
using Drawing = System.Drawing;

namespace Jardines.Services;

/// <summary>
/// Icon tint, fade until hovered and privacy (v0.13). Gardens that draw their items handle these
/// themselves (<see cref="GardenWindow.ApplyLooks"/>, <see cref="Tinted"/>); the real desktop
/// icons, drawn by Explorer, get an <see cref="IconVeil"/> painted over them. Watches the mouse only
/// while something waits for it to come over. UI thread only.
/// </summary>
public sealed class LooksController
{
    private readonly GardenManager _manager;
    /// <summary>The same blurred wallpaper the portals paint with (one copy on the UI thread).</summary>
    private static WallpaperBlur Wallpaper => GardenWindow.UiWallpaper;
    private ((byte R, byte G, byte B)? Color, int Version)? _mainColor;
    private readonly IconVeil _veil;
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(120) };

    /// <summary>The real icons as last seen: name and position (desktop-view coordinates).</summary>
    private List<(string Name, POINT Position)> _icons = new();
    private POINT _spacing, _origin;
    private IntPtr _listView;
    private int? _iconPixels;
    /// <summary>Explorer's own rectangles for each icon, keyed by position; read again when icons move.</summary>
    private Dictionary<(int X, int Y), IconRects>? _rects;
    private string _rectsKey = "";
    private readonly Dictionary<string, int> _iconIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int Index, int Size, bool Tinted), byte[]?> _tintedPixels = new();
    private readonly Dictionary<ImageSource, ImageSource> _tintedImages = new(ReferenceEqualityComparer.Instance);
    private string _tintKey = "";

    /// <summary>What the mouse reveals right now: gardens it's over, the loose icon it's over, the desktop in use.</summary>
    private HashSet<Guid> _revealedGardens = new();
    private (int, int)? _revealedIcon;
    private bool _desktopActive;
    private bool _veilShown;

    public LooksController(GardenManager manager)
    {
        _manager = manager;
        _veil = new IconVeil(Wallpaper);
        _hover.Tick += (_, _) => WatchMouse();
    }

    private AppConfig Config => _manager.Config;

    // ------------------------------------------------------------ inputs

    /// <summary>The manager looked at the desktop icons (positions may have changed).</summary>
    internal void OnIcons(IconSnapshot snap, int? iconPixels)
    {
        _icons = snap.Icons.Select(i => (i.Name, i.Position)).ToList();
        _spacing = snap.Spacing;
        _origin = snap.Origin;
        _listView = snap.ListView;
        _iconPixels = iconPixels;
        foreach (var gone in _iconIndex.Keys.Where(k => !snap.ByName.ContainsKey(k)).ToList()) _iconIndex.Remove(gone);
        Refresh();
    }

    /// <summary>The wallpaper changed: veil patches and a wallpaper-colored tint change with it.</summary>
    public void OnWallpaperChanged()
    {
        _tintKey = "";
        Refresh();
    }

    /// <summary>A looks setting changed (or gardens moved, hid, showed): everything is worked out again.</summary>
    public void Refresh()
    {
        var tintKey = TintKey();
        if (tintKey != _tintKey)
        {
            _tintKey = tintKey;
            _tintedPixels.Clear();
            _tintedImages.Clear();
            foreach (var w in _manager.Windows) w.OnTintChanged();
        }

        var watch = NeedsMouse();
        if (watch && !_hover.IsEnabled) _hover.Start();
        if (!watch)
        {
            _hover.Stop();
            _revealedGardens.Clear();
            _revealedIcon = null;
            _desktopActive = false;
        }
        foreach (var w in _manager.Windows) w.SetRevealed(IsRevealed(w.Model));
        UpdateVeil();
    }

    public void Shutdown()
    {
        _hover.Stop();
        _veil.Hide();
    }

    // ------------------------------------------------------------ tint

    /// <summary>A drawn icon in the tint color, or the icon itself when the tint doesn't cover it.</summary>
    public ImageSource? Tinted(ImageSource? icon, bool inGarden)
    {
        if (icon is not BitmapSource source || TintColor(inGarden) is not { } color) return icon;
        if (_tintedImages.TryGetValue(icon, out var done)) return done;

        var converted = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        IconLooks.Tint(pixels, color.R, color.G, color.B, Config.IconTint.Strength);
        var tinted = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight, source.DpiX, source.DpiY, PixelFormats.Pbgra32, null, pixels, stride);
        tinted.Freeze();
        // Bounded like the icon cache it mirrors (ShellInfo keeps about 400 icons).
        if (_tintedImages.Count > 500) _tintedImages.Clear();
        _tintedImages[icon] = tinted;
        return tinted;
    }

    /// <summary>The tint color for icons in (or out of) gardens, or null when they're not tinted.</summary>
    private (byte R, byte G, byte B)? TintColor(bool inGarden)
    {
        var tint = Config.IconTint;
        if (!IconLooks.TintCovers(tint, inGarden)) return null;
        if (!string.Equals(tint.Color, IconTintSettings.FromWallpaper, StringComparison.OrdinalIgnoreCase)) return IconLooks.ParseHex(tint.Color);
        // Worked out once per wallpaper (it reads every monitor's picture).
        if (_mainColor is not { } known || known.Version != WallpaperBlur.Version)
            _mainColor = known = (Wallpaper.MainColor(), WallpaperBlur.Version);
        return known.Color;
    }

    private bool IsWallpaperTint =>
        Config.IconTint.Enabled && string.Equals(Config.IconTint.Color, IconTintSettings.FromWallpaper, StringComparison.OrdinalIgnoreCase);

    private string TintKey()
    {
        var t = Config.IconTint;
        return t.Enabled ? $"{t.Color}|{t.Scope}|{t.Strength:0.00}|{WallpaperBlur.Version}" : "";
    }

    /// <summary>
    /// The icon of <paramref name="name"/>, <paramref name="size"/> pixels square, without overlays,
    /// in the tint color (or as it is, with no color).
    /// </summary>
    private byte[]? IconPixels(string name, int size, (byte R, byte G, byte B)? color)
    {
        if (!_iconIndex.TryGetValue(name, out var index))
            _iconIndex[name] = index = ShellInfo.Describe(name).IconIndex;
        var key = (index, size, color is not null);
        if (_tintedPixels.TryGetValue(key, out var done)) return done;

        byte[]? pixels = null;
        if (ShellInfo.Icon(index, size, 1) is BitmapSource icon && icon.PixelWidth == size && icon.PixelHeight == size)
        {
            pixels = new byte[size * size * 4];
            icon.CopyPixels(pixels, size * 4, 0);
            if (color is { } c) IconLooks.Tint(pixels, c.R, c.G, c.B, Config.IconTint.Strength);
        }
        _tintedPixels[key] = pixels;
        return pixels;
    }

    // ------------------------------------------------------------ hover

    /// <summary>Whether anything fades or hides until the mouse comes over it.</summary>
    private bool NeedsMouse() =>
        Config.FadeLooseIcons || Config.PrivateLooseNames ||
        Config.Gardens.Any(g => g.Fade != GardenFade.Off || g.PrivateNames || g.PrivateTitle);

    private bool IsRevealed(GardenModel g) =>
        _manager.IsPeeking || (_desktopActive && Config.RevealWhenDesktopActive) || _revealedGardens.Contains(g.Id);

    private void WatchMouse()
    {
        if (!GetCursorPos(out var p)) return;
        var gardens = new HashSet<Guid>();
        foreach (var w in _manager.Windows)
            if (w.IsVisible && w.GardenRectPx is { } r && Contains(r, p)) gardens.Add(w.Model.Id);

        (int, int)? icon = null;
        if ((Config.FadeLooseIcons || Config.PrivateLooseNames) && gardens.Count == 0 && _rects is not null)
        {
            foreach (var (_, rects) in _rects)
                if (Contains(Union(rects.Icon, rects.Label), p)) { icon = (rects.Position.X, rects.Position.Y); break; }
        }
        var desktop = Config.RevealWhenDesktopActive && DesktopShell.IsDesktopWindow(GetForegroundWindow());

        if (gardens.SetEquals(_revealedGardens) && icon == _revealedIcon && desktop == _desktopActive) return;
        _revealedGardens = gardens;
        _revealedIcon = icon;
        _desktopActive = desktop;
        foreach (var w in _manager.Windows) w.SetRevealed(IsRevealed(w.Model));
        UpdateVeil();
    }

    // ------------------------------------------------------------ the veil over real icons

    private void UpdateVeil()
    {
        var items = VeilItems();
        if (items.Count == 0)
        {
            if (_veilShown) _veil.Hide();
            _veilShown = false;
            _shown = null;
            // Nothing painted from the wallpaper any more: let its copy go (unless gardens show it).
            if (!Config.Gardens.Any(g => g.Blur) && !IsWallpaperTint) Wallpaper.Release();
            return;
        }
        // Polls come every few seconds: only repaint when something actually changed.
        if (_shown is { } shown && shown.Wallpaper == WallpaperBlur.Version && shown.Items.SequenceEqual(items)) return;
        _veil.Show(items);
        _veilShown = true;
        _shown = (items, WallpaperBlur.Version);
    }

    private (List<VeilItem> Items, int Wallpaper)? _shown;

    private List<VeilItem> VeilItems()
    {
        var items = new List<VeilItem>();
        if (_manager.HidesAllIcons || _manager.IsInteracting || _icons.Count == 0 || !AnyRealIconChanges()) return items;
        if (!EnsureRects()) return items;

        var windows = _manager.Windows.ToDictionary(w => w.Model.Id);
        // Which garden each icon is in, worked out once (not a search through every garden per icon).
        var gardenOf = new Dictionary<string, GardenModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Config.Gardens.Where(g => g.Kind == GardenKind.Standard))
            foreach (var item in g.AllItems) gardenOf.TryAdd(item, g);
        foreach (var (name, pos) in _icons)
        {
            if (IconParking.IsParked(pos, _spacing) || !_rects!.TryGetValue((pos.X, pos.Y), out var rects)) continue;
            var garden = gardenOf.GetValueOrDefault(name);
            bool fade, hide;
            VeilGround ground;
            if (garden is not null)
            {
                // Real icons only show in visible, unrolled gardens with the desktop icon style.
                if (!windows.TryGetValue(garden.Id, out var w) || !w.IsVisible || w.IsCollapsedView || garden.DrawsItems) continue;
                var revealed = IsRevealed(garden);
                fade = garden.Fade != GardenFade.Off && !revealed;
                hide = garden.PrivateNames && !revealed;
                var alpha = (byte)Math.Round(Math.Clamp(garden.Opacity, 0, 1) * 255);
                ground = garden.Fade == GardenFade.Garden && !revealed
                    ? new VeilGround(Theme.GardenColorGdi(garden.Color), (byte)(alpha * 0.35), false, false)
                    : new VeilGround(Theme.GardenColorGdi(garden.Color), alpha, garden.Blur, garden.Mica);
            }
            else
            {
                var revealed = (_desktopActive && Config.RevealWhenDesktopActive) || _revealedIcon == (pos.X, pos.Y) || _manager.IsPeeking;
                fade = Config.FadeLooseIcons && !revealed;
                hide = Config.PrivateLooseNames && !revealed;
                ground = VeilGround.Wallpaper;
            }

            // Tinted, or redrawn plain to leave out the arrow and badge Explorer adds.
            byte[]? icon = null;
            var size = Math.Min(_iconPixels ?? 48, Math.Min(rects.Icon.Width, rects.Icon.Height));
            var color = TintColor(garden is not null);
            var cover = garden is not null && Config.HideIconOverlays;
            if ((color is not null || cover) && size > 0) icon = IconPixels(name, size, color);
            cover &= icon is not null;
            if (icon is null && !fade && !hide) continue;
            items.Add(new VeilItem(rects.Icon, rects.Label, icon, size, fade, hide, ground, cover));
        }
        return items;
    }

    /// <summary>Whether any setting changes how real icons look (otherwise Explorer isn't even asked where they are).</summary>
    private bool AnyRealIconChanges() =>
        Config.IconTint.Enabled || Config.FadeLooseIcons || Config.PrivateLooseNames || Config.HideIconOverlays ||
        Config.Gardens.Any(g => !g.DrawsItems && (g.Fade != GardenFade.Off || g.PrivateNames));

    /// <summary>Reads Explorer's icon rectangles again if icons moved since the last time.</summary>
    private bool EnsureRects()
    {
        var key = $"{_listView}|{_origin.X},{_origin.Y}|{_spacing.X},{_spacing.Y}|{_iconPixels}|" +
                  string.Join(";", _icons.Select(i => $"{i.Position.X},{i.Position.Y}"));
        if (key == _rectsKey) return _rects is not null || TryReadAgain();
        // Icons moved: ask now, whatever happened before.
        _rectsKey = key;
        _rects = null;
        _rectsRetry = default;
        return TryReadAgain();
    }

    /// <summary>When Explorer didn't answer: not asked again before this (mouse moves would ask every tick).</summary>
    private DateTime _rectsRetry;

    private bool TryReadAgain()
    {
        if (_rects is null && DateTime.UtcNow < _rectsRetry) return false;
        _rects = DesktopIconRects.Read(_listView);
        if (_rects is null) _rectsRetry = DateTime.UtcNow.AddSeconds(5);
        return _rects is not null;
    }

    private static bool Contains(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    private static RECT Union(RECT a, RECT b) => new()
    {
        Left = Math.Min(a.Left, b.Left), Top = Math.Min(a.Top, b.Top),
        Right = Math.Max(a.Right, b.Right), Bottom = Math.Max(a.Bottom, b.Bottom),
    };
}
