using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Shell.Services;

/// <summary>
/// Windows' wallpaper slideshow without Explorer (v0.34): the desktop still draws one wallpaper,
/// but changing it every so often is Explorer's. When Settings → Personalization → Background is
/// set to *Slideshow*, HDE changes the picture at the interval chosen, in order or shuffled, from
/// the folder chosen (and the folders in it). The picture is changed for this session only, so
/// Windows' setting stays a slideshow.
/// <para>
/// Windows spotlight as the background is Explorer's too: HDE then shows one of the Spotlight
/// pictures Windows already has on this PC each day (the desktop's, and the lock screen's wide
/// ones). Nothing is downloaded: they're as fresh as Windows' lock screen keeps them.
/// </para>
/// </summary>
public static class WallpaperSlideshow
{
    private const string WallpapersKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers";
    private const string SlideshowKey = @"Control Panel\Personalization\Desktop Slideshow";
    private static readonly string[] Pictures = [".jpg", ".jpeg", ".png", ".bmp", ".jfif", ".tif", ".tiff", ".gif"];

    private static DispatcherTimer? _timer;
    private static DateTime _changed = DateTime.UtcNow;
    private static string? _current;
    private static readonly Random Chance = new();

    public static void Start()
    {
        if (_timer is not null) return;
        // Checked every minute: the setting may change, and so may the interval.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>A change being worked out: the next tick waits for it.</summary>
    private static volatile bool _busy;

    private static void Tick()
    {
        if (DesktopWallpapers.ShowingOwn || _busy) return; // a desktop's own picture is shown: the slideshow waits
        try
        {
            using var wallpapers = Registry.CurrentUser.OpenSubKey(WallpapersKey);
            var type = wallpapers?.GetValue("BackgroundType");
            if (type is 3)
            {
                Spotlight(); // its pictures looked for once a day
                return;
            }
            if (type is not 2) return; // a picture or a colour
            using var slideshow = Registry.CurrentUser.OpenSubKey(SlideshowKey);
            var interval = IntervalOf(slideshow?.GetValue("Interval") as int?);
            if (DateTime.UtcNow - _changed < interval) return;
            var shuffle = slideshow?.GetValue("Shuffle") is 1;
            // A folder gone or empty waits a whole interval too, not a minute: it's asked again only then.
            _changed = DateTime.UtcNow;
            Away(() =>
            {
                var folder = Folder();
                if (folder is null || !Directory.Exists(folder)) return;
                var next = Next(PicturesIn(folder), _current, shuffle, Chance);
                if (next is null) return;
                _current = next;
                // No SPIF_UPDATEINIFILE: for this session only, so Windows' setting stays a slideshow.
                if (!SystemParametersInfoW(0x0014 /* SPI_SETDESKWALLPAPER */, 0, next, 0))
                    Log.Error("Changing the wallpaper failed", new System.ComponentModel.Win32Exception());
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error("The wallpaper slideshow failed", ex);
        }
    }

    /// <summary>
    /// The folders read and the picture set away from the shell's thread: a folder on an unplugged
    /// drive or a computer that's gone, or a big tree of them, would freeze the docks and the desktop.
    /// </summary>
    private static void Away(Action work)
    {
        _busy = true;
        Task.Run(() =>
        {
            try { work(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Error("The wallpaper slideshow failed", ex);
            }
            finally { _busy = false; }
        });
    }

    /// <summary>Today's Spotlight picture, set if it isn't already.</summary>
    private static void Spotlight()
    {
        // Looked for once a day (reading each picture's header), not every minute.
        if (_spotlight.Day != DateTime.Today) _spotlight = (DateTime.Today, SpotlightPictures());
        var pictures = _spotlight.Pictures;
        if (Daily(pictures, DateTime.Today) is not { } today || today == _current) return;
        _current = today;
        if (!SystemParametersInfoW(0x0014, 0, today, 0)) Log.Error("Changing the wallpaper failed", new System.ComponentModel.Win32Exception());
    }

    private static (DateTime Day, List<string> Pictures) _spotlight = (DateTime.MinValue, []);

    /// <summary>One picture a day, in name order, the same all day.</summary>
    public static string? Daily(IReadOnlyList<string> pictures, DateTime day) =>
        pictures.Count == 0 ? null : pictures[(int)((day.Date - DateTime.UnixEpoch).Days % pictures.Count)];

    /// <summary>
    /// The Spotlight pictures on this PC: desktop Spotlight's (Windows 11), and the lock screen's
    /// (files with no extension: the wide ones are its pictures; the tall ones are for phones).
    /// </summary>
    private static List<string> SpotlightPictures()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var found = new List<string>();
        var desktop = Path.Combine(local, @"Packages\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\LocalCache\Microsoft\IrisService");
        if (Directory.Exists(desktop))
            found.AddRange(Directory.EnumerateFiles(desktop, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => Pictures.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && Wide(f)));
        var lockScreen = Path.Combine(local, @"Packages\Microsoft.Windows.ContentDeliveryManager_cw5n1h2txyewy\LocalState\Assets");
        if (Directory.Exists(lockScreen))
            found.AddRange(Directory.EnumerateFiles(lockScreen).Where(f => new FileInfo(f).Length > 100_000 && Wide(f)));
        return found.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A picture at least 1280 pixels wide and wider than tall (only its header is read).</summary>
    private static bool Wide(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None).Frames[0];
            return frame.PixelWidth >= 1280 && frame.PixelWidth > frame.PixelHeight;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.IO.FileFormatException)
        {
            return false; // not a picture
        }
    }

    /// <summary>Windows' interval in milliseconds; 30 minutes when unset, at least a minute.</summary>
    public static TimeSpan IntervalOf(int? milliseconds) =>
        milliseconds is > 0 ? TimeSpan.FromMilliseconds(Math.Max(milliseconds.Value, 60_000)) : TimeSpan.FromMinutes(30);

    /// <summary>The picture after <paramref name="current"/> (in name order), or any other when shuffled.</summary>
    public static string? Next(IReadOnlyList<string> pictures, string? current, bool shuffle, Random chance)
    {
        if (pictures.Count == 0) return null;
        if (shuffle)
        {
            if (pictures.Count == 1) return pictures[0];
            var others = pictures.Where(p => !string.Equals(p, current, StringComparison.OrdinalIgnoreCase)).ToList();
            return others[chance.Next(others.Count)];
        }
        var at = current is null ? -1 : pictures.ToList().FindIndex(p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
        return pictures[(at + 1) % pictures.Count];
    }

    /// <summary>The pictures in the folder and the folders in it, in name order (at most 5,000).</summary>
    private static List<string> PicturesIn(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        return Directory.EnumerateFiles(folder, "*", options)
            .Where(f => Pictures.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Take(5000).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The slideshow's folder, from Windows' slideshow.ini: a path, or a shell item ID list in base64.</summary>
    private static string? Folder()
    {
        var ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\slideshow.ini");
        if (!File.Exists(ini)) return null;
        var (path, pidl) = ParseIni(File.ReadAllLines(ini));
        if (path is not null) return Environment.ExpandEnvironmentVariables(path);
        return pidl is null ? null : PathOf(pidl);
    }

    /// <summary>ImagesRootPath and ImagesRootPIDL from slideshow.ini's lines.</summary>
    public static (string? Path, string? Pidl) ParseIni(IEnumerable<string> lines)
    {
        string? path = null, pidl = null;
        foreach (var line in lines)
        {
            var equals = line.IndexOf('=');
            if (equals <= 0) continue;
            var name = line[..equals].Trim();
            var value = line[(equals + 1)..].Trim();
            if (value.Length == 0) continue;
            if (name.Equals("ImagesRootPath", StringComparison.OrdinalIgnoreCase)) path = value;
            else if (name.Equals("ImagesRootPIDL", StringComparison.OrdinalIgnoreCase)) pidl = value;
        }
        return (path, pidl);
    }

    private static string? PathOf(string base64)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { return null; }
        var pidl = Marshal.AllocCoTaskMem(bytes.Length + 2);
        try
        {
            Marshal.Copy(bytes, 0, pidl, bytes.Length);
            Marshal.WriteInt16(pidl, bytes.Length, 0); // ends with an empty item, in case it didn't
            var path = new char[1024];
            return SHGetPathFromIDListEx(pidl, path, path.Length, 0) ? new string(path).TrimEnd('\0') : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, string value, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHGetPathFromIDListEx(IntPtr pidl, char[] path, int size, int options);
}
