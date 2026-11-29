using System.IO;
using System.Runtime.InteropServices;
using Jardines.Native;
using static Jardines.Native.NativeMethods;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Imaging = System.Drawing.Imaging;

namespace Jardines.Services;

/// <summary>
/// A blurred copy of the wallpaper, for "frosted" garden backgrounds. Standard gardens are drawn
/// *behind* the desktop icons, where Windows' own blur effects don't apply, so Jardines renders
/// the wallpaper itself: per monitor, with the monitor's wallpaper, fit mode and background color,
/// at a quarter of the resolution (blurred, nobody can tell), then blurred once and cached.
///
/// GDI+ objects must stay on one thread, so each thread that paints uses its own instance;
/// <see cref="Invalidate"/> (on a wallpaper change) makes all of them rebuild.
/// </summary>
public sealed class WallpaperBlur : IDisposable
{
    private const int Downscale = 4;
    private const int BlurRadius = 7; // at 1/4 resolution: ~28 px on screen

    private static int _version;

    private int _builtVersion = -1;
    private readonly List<(RECT Monitor, Drawing.Bitmap Blurred)> _monitors = new();

    /// <summary>Changes whenever the wallpaper does; part of what a backdrop compares to know it must repaint.</summary>
    public static int Version => Volatile.Read(ref _version);

    /// <summary>The wallpaper or monitors changed: every instance rebuilds before painting again.</summary>
    public static void Invalidate() => Interlocked.Increment(ref _version);

    /// <summary>
    /// Paints the blurred wallpaper behind <paramref name="screenRect"/> (screen pixels) into
    /// <paramref name="g"/> at (0,0). Returns false if the wallpaper can't be read.
    /// </summary>
    public bool Paint(Drawing.Graphics g, RECT screenRect)
    {
        if (_builtVersion != Version) Build();
        if (_monitors.Count == 0) return false;

        var state = g.Save();
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        foreach (var (m, bmp) in _monitors)
        {
            var left = Math.Max(m.Left, screenRect.Left);
            var top = Math.Max(m.Top, screenRect.Top);
            var right = Math.Min(m.Right, screenRect.Right);
            var bottom = Math.Min(m.Bottom, screenRect.Bottom);
            if (right <= left || bottom <= top) continue;

            var dest = new Drawing.Rectangle(left - screenRect.Left, top - screenRect.Top, right - left, bottom - top);
            var src = new Drawing.RectangleF(
                (left - m.Left) / (float)Downscale, (top - m.Top) / (float)Downscale,
                (right - left) / (float)Downscale, (bottom - top) / (float)Downscale);
            g.DrawImage(bmp, dest, src, Drawing.GraphicsUnit.Pixel);
        }
        g.Restore(state);
        return true;
    }

    /// <summary>For --diag: what the shell reports about the wallpaper.</summary>
    public static string Describe()
    {
        try
        {
            var w = DesktopWallpaperFactory.Create();
            var lines = new List<string> { $"Wallpaper position: {w.GetPosition()}, background 0x{w.GetBackgroundColor():X6}" };
            for (uint i = 0; i < w.GetMonitorDevicePathCount(); i++)
            {
                try
                {
                    var id = w.GetMonitorDevicePathAt(i);
                    var r = w.GetMonitorRECT(id);
                    string path;
                    try { path = w.GetWallpaper(id); } catch (COMException ex) { path = $"(error 0x{ex.HResult:X8})"; }
                    lines.Add($"  monitor {i}: {r.Left},{r.Top} {r.Width}x{r.Height}  \"{path}\"");
                }
                catch (COMException ex)
                {
                    lines.Add($"  monitor {i}: error 0x{ex.HResult:X8}");
                }
            }
            Marshal.ReleaseComObject(w);
            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return "Wallpaper: " + ex.Message;
        }
    }

    private void Build()
    {
        Clear();
        _builtVersion = Version;
        try
        {
            var wallpaper = DesktopWallpaperFactory.Create();
            var position = wallpaper.GetPosition();
            var bgr = wallpaper.GetBackgroundColor(); // COLORREF: 0x00BBGGRR
            var background = Drawing.Color.FromArgb((int)(bgr & 0xFF), (int)((bgr >> 8) & 0xFF), (int)((bgr >> 16) & 0xFF));

            var monitors = new List<(RECT Rect, string Path)>();
            var count = wallpaper.GetMonitorDevicePathCount();
            for (uint i = 0; i < count; i++)
            {
                try
                {
                    var id = wallpaper.GetMonitorDevicePathAt(i);
                    var rect = wallpaper.GetMonitorRECT(id);
                    if (rect.Width <= 0 || rect.Height <= 0) continue; // not active
                    string path;
                    try { path = wallpaper.GetWallpaper(id) ?? ""; }
                    catch (COMException) { path = ""; }
                    monitors.Add((rect, path));
                }
                catch (COMException)
                {
                    // A monitor that is listed but not attached.
                }
            }
            Marshal.ReleaseComObject(wallpaper);
            if (monitors.Count == 0) return;

            // "Span" stretches one picture across the bounding box of all monitors.
            var span = new RECT
            {
                Left = monitors.Min(m => m.Rect.Left),
                Top = monitors.Min(m => m.Rect.Top),
                Right = monitors.Max(m => m.Rect.Right),
                Bottom = monitors.Max(m => m.Rect.Bottom),
            };

            var images = new Dictionary<string, Wallpaper?>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var (rect, path) in monitors)
                {
                    if (!images.TryGetValue(path, out var image)) images[path] = image = Load(path);
                    _monitors.Add((rect, Render(rect, image, position, background, span)));
                }
            }
            finally
            {
                foreach (var image in images.Values) image?.Image.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the wallpaper for blurred backgrounds failed", ex);
            Clear();
        }
    }

    /// <summary>
    /// Loads the wallpaper, keeping only a copy small enough for the quarter-resolution render (a big
    /// wallpaper would otherwise sit in memory at full size, in every thread's cache).
    /// </summary>
    private static Wallpaper? Load(string path)
    {
        const long MaxFileBytes = 200L * 1024 * 1024;
        const long MaxPixels = 300L * 1000 * 1000; // ~17,000 × 17,000: beyond this, decoding alone would exhaust memory
        const int MaxSide = 4096;                  // plenty for a quarter of even a spanned multi-monitor desktop

        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) return null;
            // Read into memory so the wallpaper file isn't kept locked.
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using var image = Drawing.Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
            if ((long)image.Width * image.Height > MaxPixels) return null;
            var scale = Math.Min(1.0, (double)MaxSide / Math.Max(image.Width, image.Height));
            var size = new Drawing.Size(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
            return new Wallpaper(new Drawing.Bitmap(image, size), image.Size);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load the wallpaper {path}", ex);
            return null;
        }
    }

    /// <summary>One monitor's wallpaper as Windows shows it, at 1/<see cref="Downscale"/> size, blurred.</summary>
    /// <summary>A (possibly reduced) copy of the wallpaper, and its real size, which decides how it's placed.</summary>
    private sealed record Wallpaper(Drawing.Image Image, Drawing.Size Native);

    private static Drawing.Bitmap Render(RECT monitor, Wallpaper? image, WallpaperPosition position, Drawing.Color background, RECT span)
    {
        var w = Math.Max(1, monitor.Width / Downscale);
        var h = Math.Max(1, monitor.Height / Downscale);
        var bmp = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(background);
            if (image is not null)
            {
                g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
                // Work in screen pixels relative to this monitor, then shrink.
                g.ScaleTransform(1f / Downscale, 1f / Downscale);
                DrawPlaced(g, image, monitor, position, span);
            }
        }
        BoxBlur(bmp, BlurRadius);
        return bmp;
    }

    private static void DrawPlaced(Drawing.Graphics g, Wallpaper wallpaper, RECT monitor, WallpaperPosition position, RECT span)
    {
        // Laid out at the picture's real size (center and tile depend on it), drawn from the reduced copy.
        var image = wallpaper.Image;
        float mw = monitor.Width, mh = monitor.Height, iw = wallpaper.Native.Width, ih = wallpaper.Native.Height;
        switch (position)
        {
            case WallpaperPosition.Tile:
                for (float y = 0; y < mh; y += ih)
                for (float x = 0; x < mw; x += iw)
                    g.DrawImage(image, x, y, iw, ih);
                break;
            case WallpaperPosition.Center:
                g.DrawImage(image, (mw - iw) / 2, (mh - ih) / 2, iw, ih);
                break;
            case WallpaperPosition.Stretch:
                g.DrawImage(image, 0, 0, mw, mh);
                break;
            case WallpaperPosition.Fit:
            {
                var s = Math.Min(mw / iw, mh / ih);
                g.DrawImage(image, (mw - iw * s) / 2, (mh - ih * s) / 2, iw * s, ih * s);
                break;
            }
            case WallpaperPosition.Span:
            {
                float sw = span.Width, sh = span.Height;
                var s = Math.Max(sw / iw, sh / ih);
                var x = span.Left - monitor.Left + (sw - iw * s) / 2;
                var y = span.Top - monitor.Top + (sh - ih * s) / 2;
                g.DrawImage(image, x, y, iw * s, ih * s);
                break;
            }
            default: // Fill
            {
                var s = Math.Max(mw / iw, mh / ih);
                g.DrawImage(image, (mw - iw * s) / 2, (mh - ih * s) / 2, iw * s, ih * s);
                break;
            }
        }
    }

    /// <summary>Three box-blur passes in each direction: close to a Gaussian blur, and fast.</summary>
    private static void BoxBlur(Drawing.Bitmap bmp, int radius)
    {
        var rect = new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, Imaging.ImageLockMode.ReadWrite, Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int w = bmp.Width, h = bmp.Height, stride = data.Stride;
            var a = new byte[stride * h];
            var b = new byte[stride * h];
            Marshal.Copy(data.Scan0, a, 0, a.Length);
            for (var pass = 0; pass < 3; pass++)
            {
                BlurLine(a, b, w, h, stride, radius, horizontal: true);
                BlurLine(b, a, w, h, stride, radius, horizontal: false);
            }
            Marshal.Copy(a, 0, data.Scan0, a.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static void BlurLine(byte[] src, byte[] dst, int w, int h, int stride, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        int step = horizontal ? 4 : stride;
        var window = 2 * r + 1;
        Span<int> sum = stackalloc int[4];
        for (var line = 0; line < lines; line++)
        {
            var start = horizontal ? line * stride : line * 4;
            sum.Clear();
            // Prime the window with clamped edge pixels.
            for (var k = -r; k <= r; k++)
            {
                var i = start + Math.Clamp(k, 0, length - 1) * step;
                for (var c = 0; c < 4; c++) sum[c] += src[i + c];
            }
            for (var x = 0; x < length; x++)
            {
                var o = start + x * step;
                for (var c = 0; c < 4; c++) dst[o + c] = (byte)(sum[c] / window);
                var add = start + Math.Min(x + r + 1, length - 1) * step;
                var sub = start + Math.Max(x - r, 0) * step;
                for (var c = 0; c < 4; c++) sum[c] += src[add + c] - src[sub + c];
            }
        }
    }

    private void Clear()
    {
        foreach (var (_, bmp) in _monitors) bmp.Dispose();
        _monitors.Clear();
    }

    public void Dispose() => Clear();
}
