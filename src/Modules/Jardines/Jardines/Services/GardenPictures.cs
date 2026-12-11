using System.IO;
using System.Security.Cryptography;
using Jardines.Models;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Imaging = System.Drawing.Imaging;

namespace Jardines.Services;

/// <summary>
/// Pictures as garden backgrounds (v0.19). A chosen picture is copied into the settings folder
/// (pictures\, named by its content, so the same picture is kept once), so moving or deleting the
/// original never breaks the garden. A copy stays while the settings, a layout snapshot or a backup
/// still use it: restoring one of those brings its pictures back with it.
/// </summary>
public static class GardenPictures
{
    public const string FolderName = "pictures";

    /// <summary>The kinds of picture Windows' image library reads.</summary>
    public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

    /// <summary>Pictures bigger than this on their long side are made smaller once loaded (no screen is wider).</summary>
    public const int MaxSide = 3840;

    /// <summary>
    /// Copies a picture into the settings folder and returns its name there ("pictures/…"), to keep in
    /// <see cref="GardenModel.Picture"/>. Throws if the file isn't a picture that can be read.
    /// </summary>
    public static string Import(string source, string settingsFolder)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (!Extensions.Contains(ext)) throw new InvalidDataException("Not a picture Jardines can show: " + source);
        var bytes = File.ReadAllBytes(source);
        using (var check = new MemoryStream(bytes))
        using (Drawing.Image.FromStream(check, useEmbeddedColorManagement: false, validateImageData: true)) { } // a real picture
        var name = Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant() + (ext == ".jpeg" ? ".jpg" : ext);
        var folder = Path.Combine(settingsFolder, FolderName);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, name);
        if (!File.Exists(target))
        {
            File.WriteAllBytes(target + ".tmp", bytes);
            File.Move(target + ".tmp", target, overwrite: true);
        }
        else
        {
            File.SetLastWriteTimeUtc(target, DateTime.UtcNow); // chosen again: not cleaned up as unused
        }
        return FolderName + "/" + name;
    }

    /// <summary>
    /// The full path of a kept picture; null if the name isn't one (only files directly in the
    /// pictures folder: a name from an edited settings file can't point anywhere else).
    /// </summary>
    public static string? FullPath(string? name, string settingsFolder)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var folder = Path.GetFullPath(Path.Combine(settingsFolder, FolderName)) + Path.DirectorySeparatorChar;
        try
        {
            var full = Path.GetFullPath(Path.Combine(settingsFolder, name.Replace('/', Path.DirectorySeparatorChar)));
            return string.Equals(Path.GetDirectoryName(full) + Path.DirectorySeparatorChar, folder, StringComparison.OrdinalIgnoreCase)
                ? full : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The pictures some settings use (file names in the pictures folder).</summary>
    public static IEnumerable<string> UsedBy(AppConfig? config) =>
        config?.Gardens.Select(g => g.Picture).Concat(config.PageWallpapers ?? new())
            .OfType<string>().Select(Path.GetFileName).OfType<string>() ?? Enumerable.Empty<string>();

    /// <summary>
    /// Deletes kept pictures nothing uses any more: not the settings, nor any layout snapshot or
    /// backup. Returns how many went. A settings file that can't be read keeps everything.
    /// </summary>
    /// <param name="usedNow">The pictures the current settings use (<see cref="UsedBy"/>, read on the UI thread).</param>
    /// <param name="keepFromUtc">Pictures written since then stay (one may have just been chosen).</param>
    public static int CleanUp(ConfigStore store, IEnumerable<string> usedNow, DateTime keepFromUtc)
    {
        var folder = Path.Combine(store.Folder, FolderName);
        if (!Directory.Exists(folder)) return 0;
        var used = new HashSet<string>(usedNow, StringComparer.OrdinalIgnoreCase);
        foreach (var file in store.ListSnapshots().Concat(store.ListBackups()))
        {
            if (store.LoadFrom(file) is not { } other) return 0; // can't tell what it uses: keep them all
            used.UnionWith(UsedBy(other));
        }
        var removed = 0;
        foreach (var file in Directory.GetFiles(folder))
        {
            if (used.Contains(Path.GetFileName(file)) || File.GetLastWriteTimeUtc(file) >= keepFromUtc) continue;
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (Exception ex)
            {
                Log.Error($"Removing the unused picture {file} failed", ex);
            }
        }
        return removed;
    }

    // ------------------------------------------------------------ loading and painting

    /// <summary>
    /// Loaded pictures, per thread (GDI+ images must not be shared between threads: the backdrops
    /// have their own thread). A few at most; the oldest go first.
    /// </summary>
    [ThreadStatic] private static List<(string Path, DateTime Written, Drawing.Bitmap Bitmap)>? _loaded;

    private const int Kept = 6;

    /// <summary>A kept picture, ready to paint; null if it can't be read.</summary>
    public static Drawing.Bitmap? Load(string fullPath)
    {
        _loaded ??= new();
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(fullPath); }
        catch { return null; }
        var i = _loaded.FindIndex(l => l.Path.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
        {
            var hit = _loaded[i];
            _loaded.RemoveAt(i);
            if (hit.Written == written)
            {
                _loaded.Add(hit); // most recently used last
                return hit.Bitmap;
            }
            hit.Bitmap.Dispose();
        }
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(fullPath)); // not locked while shown
            using var image = Drawing.Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            var bitmap = Prepare(image);
            _loaded.Add((fullPath, written, bitmap));
            while (_loaded.Count > Kept)
            {
                _loaded[0].Bitmap.Dispose();
                _loaded.RemoveAt(0);
            }
            return bitmap;
        }
        catch (Exception ex)
        {
            Log.Error($"Reading the garden picture {fullPath} failed", ex);
            return null;
        }
    }

    /// <summary>Turned upright (photos' EXIF orientation), at most <see cref="MaxSide"/>, in the fastest format to paint.</summary>
    private static Drawing.Bitmap Prepare(Drawing.Image image)
    {
        const int OrientationTag = 0x0112;
        var flip = image.PropertyIdList.Contains(OrientationTag) && image.GetPropertyItem(OrientationTag)?.Value is { Length: > 0 } v
            ? v[0] switch
            {
                3 => Drawing.RotateFlipType.Rotate180FlipNone,
                6 => Drawing.RotateFlipType.Rotate90FlipNone,
                8 => Drawing.RotateFlipType.Rotate270FlipNone,
                _ => Drawing.RotateFlipType.RotateNoneFlipNone,
            }
            : Drawing.RotateFlipType.RotateNoneFlipNone;
        if (flip != Drawing.RotateFlipType.RotateNoneFlipNone) image.RotateFlip(flip);
        var scale = Math.Min(1.0, MaxSide / (double)Math.Max(image.Width, image.Height));
        var w = Math.Max(1, (int)Math.Round(image.Width * scale));
        var h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var bitmap = new Drawing.Bitmap(w, h, Imaging.PixelFormat.Format32bppPArgb);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(image, new Drawing.Rectangle(0, 0, w, h));
        return bitmap;
    }

    /// <summary>Lets go of this thread's loaded pictures (no garden shows one any more).</summary>
    public static void Release()
    {
        if (_loaded is null) return;
        foreach (var l in _loaded) l.Bitmap.Dispose();
        _loaded.Clear();
    }

    /// <summary>Where the picture goes in a w×h area (pixels), for each way of fitting it.</summary>
    public static Drawing.Rectangle Place(int pictureW, int pictureH, int w, int h, PictureFit fit)
    {
        switch (fit)
        {
            case PictureFit.Fill:
            case PictureFit.Fit:
            {
                var sx = w / (double)pictureW;
                var sy = h / (double)pictureH;
                var s = fit == PictureFit.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
                var pw = (int)Math.Round(pictureW * s);
                var ph = (int)Math.Round(pictureH * s);
                return new Drawing.Rectangle((w - pw) / 2, (h - ph) / 2, pw, ph);
            }
            case PictureFit.Center:
                return new Drawing.Rectangle((w - pictureW) / 2, (h - pictureH) / 2, pictureW, pictureH);
            default: // tile: the first tile; the rest repeat from it
                return new Drawing.Rectangle(0, 0, pictureW, pictureH);
        }
    }

    /// <summary>Paints the picture over a w×h area (the garden's color should be under it, for what it doesn't cover).</summary>
    public static void Paint(Drawing.Graphics g, Drawing.Bitmap picture, int w, int h, PictureFit fit)
    {
        var state = g.Save();
        g.SetClip(new Drawing.Rectangle(0, 0, w, h), Drawing2D.CombineMode.Intersect);
        if (fit == PictureFit.Tile)
        {
            using var brush = new Drawing.TextureBrush(picture, Drawing2D.WrapMode.Tile);
            g.FillRectangle(brush, 0, 0, w, h);
        }
        else
        {
            g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(picture, Place(picture.Width, picture.Height, w, h, fit));
        }
        g.Restore(state);
    }
}
