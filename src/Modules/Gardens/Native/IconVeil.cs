using System.Runtime.InteropServices;
using Gardens.Services;
using static Huma.Core.Native.NativeMethods;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Imaging = System.Drawing.Imaging;

namespace Gardens.Native;

/// <summary>What lies under a real desktop icon: a garden's backdrop, or just the wallpaper.</summary>
public readonly record struct VeilGround(Drawing.Color Color, byte Alpha, bool Blur, bool Mica)
{
    public static readonly VeilGround Wallpaper = new(Drawing.Color.Transparent, 0, false, false);
}

/// <summary>
/// One real desktop icon to change. <paramref name="Tinted"/>: the icon recolored (premultiplied
/// BGRA, <paramref name="TintedSize"/> pixels square), drawn over Explorer's own. <paramref name="Fade"/>:
/// icon and name sink into what's under them. <paramref name="HideLabel"/>: the name is covered.
/// <paramref name="Cover"/>: Explorer's icon (with its shortcut arrow and sync badge) is covered
/// before <paramref name="Tinted"/> is drawn, so only that copy shows.
/// </summary>
public sealed record VeilItem(RECT Icon, RECT Label, byte[]? Tinted, int TintedSize, bool Fade, bool HideLabel, VeilGround Ground, bool Cover = false);

/// <summary>
/// Tint, fade and privacy for the real desktop icons, which Explorer draws and Gardens can't
/// restyle: a click-through layered window per monitor, just above the desktop, that paints over
/// the icons it changes (a recolored icon, or a patch of what's behind them). Nothing is painted
/// anywhere else, and the windows exist only while something needs them.
/// </summary>
internal sealed class IconVeil
{
    private const string ClassName = "GardensIconVeil";
    private static readonly WndProcDelegate Proc = DefWindowProc; // kept alive for the class
    private static bool _registered;

    /// <summary>Soft edge of the covering patches, in pixels.</summary>
    private const int Feather = 5;

    private readonly WallpaperBlur _wallpaper;
    private readonly Dictionary<IntPtr, IntPtr> _windows = new(); // monitor → window
    /// <summary>
    /// The bare wallpaper, nearly sharp, for icons outside gardens (a blurred patch would show as a
    /// smudge on a detailed wallpaper). Made only when such an icon is faded or hidden.
    /// </summary>
    private WallpaperBlur? _sharp;

    public IconVeil(WallpaperBlur wallpaper) => _wallpaper = wallpaper;

    /// <summary>
    /// Patches made for the last paint: moving the mouse from icon to icon repaints the veil, and
    /// only the patches that changed are made again. Ones not used by a paint are let go.
    /// </summary>
    private readonly Dictionary<(RECT Area, VeilGround Ground, double Opacity), Drawing.Bitmap> _patches = new();
    private readonly HashSet<(RECT, VeilGround, double)> _patchesUsed = new();
    private int _patchesWallpaper = -1;

    /// <summary>Paints these items (replacing whatever was painted before). Empty: nothing shows.</summary>
    public void Show(IReadOnlyList<VeilItem> items)
    {
        if (_sharp is not null && !items.Any(i => (i.Fade || i.HideLabel || i.Cover) && !i.Ground.Blur))
        {
            _sharp.Dispose();
            _sharp = null;
        }
        var byMonitor = items
            .GroupBy(i => MonitorFromPoint(new POINT((i.Icon.Left + i.Icon.Right) / 2, (i.Icon.Top + i.Icon.Bottom) / 2), MONITOR_DEFAULTTONEAREST))
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var monitor in _windows.Keys.Where(m => !byMonitor.ContainsKey(m)).ToList())
        {
            DesktopLayer.Remove(_windows[monitor]);
            DestroyWindow(_windows[monitor]);
            _windows.Remove(monitor);
        }

        if (_patchesWallpaper != WallpaperBlur.Version) ClearPatches();
        _patchesWallpaper = WallpaperBlur.Version;
        _patchesUsed.Clear();

        foreach (var (monitor, list) in byMonitor)
        {
            // Just big enough for this monitor's changed icons (it's all transparent elsewhere).
            var bounds = Bounds(list);
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;
            if (!_windows.TryGetValue(monitor, out var hwnd) || !IsWindow(hwnd))
            {
                hwnd = Create();
                if (hwnd == IntPtr.Zero) continue;
                _windows[monitor] = hwnd;
                DesktopLayer.AddPlain(hwnd); // docks go above it
            }
            // Bottom of the z-order: owned by the desktop, it still stays above the icons.
            SetWindowPos(hwnd, HWND_BOTTOM, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            LayeredPaint.Present(hwnd, bounds.Width, bounds.Height, g => Paint(g, bounds, list));
        }

        foreach (var key in _patches.Keys.Where(k => !_patchesUsed.Contains(k)).ToList())
        {
            _patches[key].Dispose();
            _patches.Remove(key);
        }
    }

    private void ClearPatches()
    {
        foreach (var bmp in _patches.Values) bmp.Dispose();
        _patches.Clear();
    }

    public void Hide()
    {
        foreach (var hwnd in _windows.Values)
        {
            DesktopLayer.Remove(hwnd);
            DestroyWindow(hwnd);
        }
        _windows.Clear();
        ClearPatches();
        _sharp?.Dispose(); // ~1/4 of a screen's pixels per monitor: not kept while unused
        _sharp = null;
    }

    private static RECT Bounds(List<VeilItem> list)
    {
        var r = new RECT { Left = int.MaxValue, Top = int.MaxValue, Right = int.MinValue, Bottom = int.MinValue };
        foreach (var i in list)
        {
            foreach (var part in new[] { i.Icon, i.Label })
            {
                r.Left = Math.Min(r.Left, part.Left - Feather);
                r.Top = Math.Min(r.Top, part.Top - Feather);
                r.Right = Math.Max(r.Right, part.Right + Feather);
                r.Bottom = Math.Max(r.Bottom, part.Bottom + Feather);
            }
        }
        return r;
    }

    private void Paint(Drawing.Graphics g, RECT bounds, List<VeilItem> items)
    {
        g.SmoothingMode = Drawing2D.SmoothingMode.None;
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
        foreach (var item in items)
        {
            if (item.Cover) Patch(g, bounds, item.Icon, item.Ground, 1);
            if (item.Tinted is { } pixels) DrawTinted(g, bounds, item, pixels);
            if (item.Fade)
            {
                // Icon and name, as one patch.
                var both = new RECT
                {
                    Left = Math.Min(item.Icon.Left, item.Label.Left), Top = item.Icon.Top,
                    Right = Math.Max(item.Icon.Right, item.Label.Right), Bottom = Math.Max(item.Icon.Bottom, item.Label.Bottom),
                };
                Patch(g, bounds, both, item.Ground, 1 - IconLooks.FadedOpacity);
            }
            else if (item.HideLabel)
            {
                Patch(g, bounds, item.Label, item.Ground, 1);
            }
            if (item.Fade && item.HideLabel) Patch(g, bounds, item.Label, item.Ground, 1);
        }
    }

    /// <summary>The recolored icon, centered where Explorer draws the real one.</summary>
    private static void DrawTinted(Drawing.Graphics g, RECT bounds, VeilItem item, byte[] pixels)
    {
        var size = item.TintedSize;
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var bmp = new Drawing.Bitmap(size, size, size * 4, Imaging.PixelFormat.Format32bppPArgb, handle.AddrOfPinnedObject());
            var x = item.Icon.Left + (item.Icon.Width - size) / 2 - bounds.Left;
            var y = item.Icon.Top + (item.Icon.Height - size) / 2 - bounds.Top;
            g.DrawImageUnscaled(bmp, x, y);
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>
    /// A patch of what's under <paramref name="area"/> (the garden's backdrop as it's painted, or
    /// the wallpaper), blurred, with soft edges, at <paramref name="opacity"/>.
    /// </summary>
    private void Patch(Drawing.Graphics g, RECT bounds, RECT area, VeilGround ground, double opacity)
    {
        var r = new RECT { Left = area.Left - Feather, Top = area.Top - Feather, Right = area.Right + Feather, Bottom = area.Bottom + Feather };
        int w = r.Width, h = r.Height;
        if (w <= 0 || h <= 0) return;
        var key = (area, ground, opacity);
        _patchesUsed.Add(key);
        if (!_patches.TryGetValue(key, out var patch))
        {
            patch = MakePatch(r, ground, opacity);
            _patches[key] = patch;
        }
        g.DrawImageUnscaled(patch, r.Left - bounds.Left, r.Top - bounds.Top);
    }

    private Drawing.Bitmap MakePatch(RECT r, VeilGround ground, double opacity)
    {
        int w = r.Width, h = r.Height;
        var patch = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppPArgb);
        using (var pg = Drawing.Graphics.FromImage(patch))
        {
            pg.Clear(ground.Alpha > 0 ? Drawing.Color.FromArgb(255, ground.Color) : Drawing.Color.Gray);
            // A plain garden backdrop is see-through color over the sharp wallpaper; a blurred one
            // is the blurred wallpaper under its tint. Either way the patch matches what's there.
            var painted = !ground.Blur
                ? (_sharp ??= new WallpaperBlur(2, 0)).Paint(pg, r)
                : _wallpaper.Paint(pg, r, ground.Mica);
            if (ground.Alpha > 0)
            {
                var tint = ground.Blur
                    ? LayeredPaint.TintOverBlur(ground.Color, ground.Alpha, ground.Mica)
                    : Drawing.Color.FromArgb(ground.Alpha, ground.Color);
                if (painted)
                {
                    using var brush = new Drawing.SolidBrush(tint);
                    pg.FillRectangle(brush, 0, 0, w, h);
                }
            }
        }
        FeatherEdges(patch, opacity);
        return patch;
    }

    /// <summary>Scales the patch's alpha: <paramref name="opacity"/> inside, fading to 0 over the outer <see cref="Feather"/> pixels.</summary>
    private static void FeatherEdges(Drawing.Bitmap bmp, double opacity)
    {
        var data = bmp.LockBits(new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), Imaging.ImageLockMode.ReadWrite, Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            int w = bmp.Width, h = bmp.Height;
            var bytes = new byte[data.Stride * h];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            for (var y = 0; y < h; y++)
            {
                var fy = Math.Min(1, Math.Min(y + 0.5, h - y - 0.5) / Feather);
                for (var x = 0; x < w; x++)
                {
                    var fx = Math.Min(1, Math.Min(x + 0.5, w - x - 0.5) / Feather);
                    var k = opacity * fx * fy;
                    var o = y * data.Stride + x * 4;
                    for (var c = 0; c < 4; c++) bytes[o + c] = (byte)(bytes[o + c] * k);
                }
            }
            Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static IntPtr Create()
    {
        var hInstance = GetModuleHandle(null);
        if (!_registered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = hInstance,
                lpszClassName = ClassName,
            };
            _registered = RegisterClassEx(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410; // already registered
        }
        // Owned by the desktop window, like the gardens: it stays on the desktop through Win+D and
        // never shows in Alt+Tab. Click-through, never activated.
        var hwnd = CreateWindowEx((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE),
            ClassName, "", WS_POPUP, 0, 0, 1, 1, DesktopShell.Progman, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) Log.Error($"Creating the icon veil failed: {Marshal.GetLastWin32Error()}");
        return hwnd;
    }
}
