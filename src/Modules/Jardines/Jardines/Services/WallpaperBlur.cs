using System.IO;
using System.Runtime.InteropServices;
using Jardines.Native;
using static Huma.Core.Native.NativeMethods;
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
    private const int DefaultDownscale = 4;
    private const int DefaultBlurRadius = 7; // at 1/4 resolution: ~28 px on screen

    private readonly int Downscale;
    private readonly int BlurRadius;

    /// <summary>The frosted blur: a quarter of the resolution, blurred.</summary>
    public WallpaperBlur() : this(DefaultDownscale, DefaultBlurRadius) { }

    /// <summary>
    /// A copy at 1/<paramref name="downscale"/> of the resolution, blurred by <paramref name="blurRadius"/>
    /// of its pixels (0: sharp, to paint over things in front of the bare wallpaper).
    /// </summary>
    public WallpaperBlur(int downscale, int blurRadius)
    {
        Downscale = Math.Max(1, downscale);
        BlurRadius = Math.Max(0, blurRadius);
    }

    private static int _version;

    private int _builtVersion = -1;
    private readonly List<(RECT Monitor, Drawing.Bitmap Blurred)> _monitors = new();
    /// <summary>The Mica look per monitor (same order as <see cref="_monitors"/>), made the first time it's painted.</summary>
    private readonly List<Drawing.Bitmap?> _mica = new();
    /// <summary>Mica is far softer than the frosted blur: an eighth of the blurred copy, blurred again.</summary>
    private const int MicaShrink = 8;

    /// <summary>Changes whenever the wallpaper does; part of what a backdrop compares to know it must repaint.</summary>
    public static int Version => Volatile.Read(ref _version);

    /// <summary>The wallpaper or monitors changed: every instance rebuilds before painting again.</summary>
    public static void Invalidate() => Interlocked.Increment(ref _version);

    private static volatile Tuple<string, Models.PictureFit>? _override;

    /// <summary>
    /// HDE's own desktop shows a page's own picture instead of Windows' wallpaper: the copies are made
    /// from it (null: Windows' wallpaper again). True if that changed anything.
    /// </summary>
    public static bool SetOverride(string? path, Models.PictureFit fit)
    {
        var now = _override;
        if (path is null ? now is null : now is not null && string.Equals(now.Item1, path, StringComparison.OrdinalIgnoreCase) && now.Item2 == fit) return false;
        _override = path is null ? null : Tuple.Create(path, fit);
        Invalidate();
        return true;
    }

    private static WallpaperPosition PositionOf(Models.PictureFit fit) => fit switch
    {
        Models.PictureFit.Fit => WallpaperPosition.Fit,
        Models.PictureFit.Tile => WallpaperPosition.Tile,
        Models.PictureFit.Center => WallpaperPosition.Center,
        _ => WallpaperPosition.Fill,
    };

    /// <summary>
    /// Paints the blurred wallpaper behind <paramref name="screenRect"/> (screen pixels) into
    /// <paramref name="g"/> at (0,0). Returns false if the wallpaper can't be read.
    /// </summary>
    public bool Paint(Drawing.Graphics g, RECT screenRect, bool mica = false)
    {
        if (_builtVersion != Version) Build();
        if (_monitors.Count == 0) return false;

        var state = g.Save();
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        for (var n = 0; n < _monitors.Count; n++)
        {
            var (m, blurred) = _monitors[n];
            var bmp = mica ? Mica(n) : blurred;
            // Screen pixels per pixel of the bitmap drawn from, across and down.
            var sx = Downscale * (float)blurred.Width / bmp.Width;
            var sy = Downscale * (float)blurred.Height / bmp.Height;
            var left = Math.Max(m.Left, screenRect.Left);
            var top = Math.Max(m.Top, screenRect.Top);
            var right = Math.Min(m.Right, screenRect.Right);
            var bottom = Math.Min(m.Bottom, screenRect.Bottom);
            if (right <= left || bottom <= top) continue;

            var dest = new Drawing.Rectangle(left - screenRect.Left, top - screenRect.Top, right - left, bottom - top);
            var src = new Drawing.RectangleF(
                (left - m.Left) / sx, (top - m.Top) / sy,
                (right - left) / sx, (bottom - top) / sy);
            g.DrawImage(bmp, dest, src, Drawing.GraphicsUnit.Pixel);
        }
        g.Restore(state);
        return true;
    }

    /// <summary>
    /// The wallpaper's main color (all monitors together), for "tint icons with the wallpaper's
    /// color". Null if the wallpaper can't be read.
    /// </summary>
    public (byte R, byte G, byte B)? MainColor()
    {
        if (_builtVersion != Version) Build();
        if (_monitors.Count == 0) return null;
        var pixels = new List<byte>();
        foreach (var (_, bmp) in _monitors)
        {
            // An eighth of the (already small) blurred copy is plenty to find a color.
            using var small = new Drawing.Bitmap(Math.Max(1, bmp.Width / 8), Math.Max(1, bmp.Height / 8), Imaging.PixelFormat.Format32bppArgb);
            using (var g = Drawing.Graphics.FromImage(small))
            {
                g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(bmp, 0, 0, small.Width, small.Height);
            }
            pixels.AddRange(Bytes(small));
        }
        return Services.IconLooks.MainColor(pixels.ToArray());
    }

    private static byte[] Bytes(Drawing.Bitmap bmp)
    {
        var data = bmp.LockBits(new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[bmp.Width * bmp.Height * 4];
            for (var y = 0; y < bmp.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bmp.Width * 4, bmp.Width * 4);
            return bytes;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>
    /// The Mica look of one monitor: the blurred wallpaper melted much further and with half its
    /// color, so only its broad hues come through (like Windows 11's Mica material).
    /// </summary>
    private Drawing.Bitmap Mica(int n)
    {
        while (_mica.Count < _monitors.Count) _mica.Add(null);
        if (_mica[n] is { } made) return made;
        var blurred = _monitors[n].Blurred;
        var bmp = new Drawing.Bitmap(Math.Max(1, blurred.Width / MicaShrink), Math.Max(1, blurred.Height / MicaShrink), Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        using (var attributes = new Imaging.ImageAttributes())
        {
            // Half saturation: each channel keeps half of itself, the other half becomes the luminance.
            const float s = 0.5f, lr = 0.299f * (1 - s), lg = 0.587f * (1 - s), lb = 0.114f * (1 - s);
            attributes.SetColorMatrix(new Imaging.ColorMatrix(new[]
            {
                new[] { lr + s, lr, lr, 0f, 0f },
                new[] { lg, lg + s, lg, 0f, 0f },
                new[] { lb, lb, lb + s, 0f, 0f },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f },
            }));
            g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(blurred, new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, blurred.Width, blurred.Height, Drawing.GraphicsUnit.Pixel, attributes);
        }
        BoxBlur(bmp, 3);
        _mica[n] = bmp;
        return bmp;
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
            if (_override is { } own)
            {
                // A page's own wallpaper, on every screen, on black.
                monitors = monitors.Select(m => (m.Rect, own.Item1)).ToList();
                position = PositionOf(own.Item2);
                background = Drawing.Color.Black;
            }

            // "Span" stretches one picture across the bounding box of all monitors.
            var span = new RECT
            {
                Left = monitors.Min(m => m.Rect.Left),
                Top = monitors.Min(m => m.Rect.Top),
                Right = monitors.Max(m => m.Rect.Right),
                Bottom = monitors.Max(m => m.Rect.Bottom),
            };

            // Each picture is decoded once, at the size the largest monitor using it needs at 1/Downscale.
            var images = new Dictionary<string, Wallpaper?>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var group in monitors.GroupBy(m => m.Path, StringComparer.OrdinalIgnoreCase))
                {
                    var native = ReadSize(group.Key);
                    images[group.Key] = native is { } size
                        ? Load(group.Key, size, group.Max(m => PixelsPerImagePixel(m.Rect, size, position, span)), Downscale)
                        : null;
                }
                foreach (var (rect, path) in monitors)
                    _monitors.Add((rect, Render(rect, images[path], position, background, span, Downscale, BlurRadius)));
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

    private const long MaxFileBytes = 200L * 1024 * 1024;
    private const long MaxPixels = 300L * 1000 * 1000; // ~17,000 × 17,000: absurd for a wallpaper, refused

    /// <summary>The picture's size, read from its header only (nothing is decoded).</summary>
    internal static Drawing.Size? ReadSize(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation | System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile,
                System.Windows.Media.Imaging.BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 || (long)frame.PixelWidth * frame.PixelHeight > MaxPixels) return null;
            return new Drawing.Size(frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read the wallpaper {path}", ex);
            return null;
        }
    }

    /// <summary>How many screen pixels one picture pixel covers on this monitor, for the fit mode.</summary>
    private static double PixelsPerImagePixel(RECT monitor, Drawing.Size native, WallpaperPosition position, RECT span)
    {
        double mw = monitor.Width, mh = monitor.Height, iw = native.Width, ih = native.Height;
        return position switch
        {
            WallpaperPosition.Tile or WallpaperPosition.Center => 1,
            WallpaperPosition.Fit => Math.Min(mw / iw, mh / ih),
            WallpaperPosition.Span => Math.Max((double)span.Width / iw, (double)span.Height / ih),
            _ => Math.Max(mw / iw, mh / ih), // Fill, Stretch
        };
    }

    /// <summary>
    /// Decodes the wallpaper straight to the size the quarter-resolution render needs (WIC scales
    /// while decoding; JPEGs even decode smaller directly), so the full-size picture is never in memory.
    /// </summary>
    internal static Wallpaper? Load(string path, Drawing.Size native, double screenPixelsPerImagePixel, int downscale = DefaultDownscale)
    {
        try
        {
            // Rendered at 1/Downscale: one picture pixel ends up this many render pixels wide.
            var scale = Math.Min(1.0, screenPixelsPerImagePixel / downscale);
            var width = Math.Max(1, (int)Math.Ceiling(native.Width * scale));

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.DecodePixelWidth = width;
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // read now: the file is closed after
            // (Not IgnoreImageCache: with a stream instead of a URI, WPF then throws trying to drop a cache entry.)
            image.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();

            var pbgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
            var bmp = new Drawing.Bitmap(pbgra.PixelWidth, pbgra.PixelHeight, Imaging.PixelFormat.Format32bppPArgb);
            var data = bmp.LockBits(new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
            try
            {
                pbgra.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * bmp.Height, data.Stride);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return new Wallpaper(bmp, native);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load the wallpaper {path}", ex);
            return null;
        }
    }

    /// <summary>A (possibly reduced) copy of the wallpaper, and its real size, which decides how it's placed.</summary>
    internal sealed record Wallpaper(Drawing.Image Image, Drawing.Size Native);

    /// <summary>One monitor's wallpaper as Windows shows it, at 1/<paramref name="downscale"/> size, blurred.</summary>
    private static Drawing.Bitmap Render(RECT monitor, Wallpaper? image, WallpaperPosition position, Drawing.Color background, RECT span,
                                         int downscale, int blurRadius)
    {
        var w = Math.Max(1, monitor.Width / downscale);
        var h = Math.Max(1, monitor.Height / downscale);
        var bmp = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(background);
            if (image is not null)
            {
                g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
                // Work in screen pixels relative to this monitor, then shrink.
                g.ScaleTransform(1f / downscale, 1f / downscale);
                DrawPlaced(g, image, monitor, position, span);
            }
        }
        if (blurRadius > 0) BoxBlur(bmp, blurRadius);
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
            {
                // One textured fill (a tiny tile would otherwise mean thousands of DrawImage calls).
                using var brush = new Drawing.TextureBrush(image, Drawing2D.WrapMode.Tile);
                brush.ScaleTransform(iw / image.Width, ih / image.Height);
                g.FillRectangle(brush, 0, 0, mw, mh);
                break;
            }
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
        foreach (var bmp in _mica) bmp?.Dispose();
        _mica.Clear();
    }

    /// <summary>Frees the cached blur; it's rebuilt the next time something is painted with it.</summary>
    public void Release()
    {
        Clear();
        _builtVersion = -1;
    }

    public void Dispose() => Clear();
}
