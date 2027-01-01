using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// Display names, type names and shell icons. Icons are kept at the pixel size they're shown at and
/// in a bounded cache (least recently used ones go first), so browsing big folders doesn't make
/// HUMA grow for good.
/// </summary>
public static class ShellInfo
{
    private const int SHIL_LARGE = 0;  // 32 px
    private const int SHIL_JUMBO = 4;  // 256 px
    private const uint SHGFI_TYPENAME = 0x400;
    /// <summary>
    /// At most 400 icons and 16 MB of them: a few MB at the usual sizes, and big icons (zoomed gardens,
    /// Quick Look's 256 px) only push older ones out sooner instead of piling up.
    /// </summary>
    private const int MaxCachedIcons = 400;
    private const long MaxCachedIconBytes = 16L << 20;
    private static long _cachedIconBytes;

    private static Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
    private static readonly Dictionary<int, IntPtr> ImageLists = new();
    private static readonly Dictionary<(int List, int Index, int Pixels), LinkedListNode<((int, int, int) Key, ImageSource Icon)>> IconCache = new();
    private static readonly LinkedList<((int, int, int) Key, ImageSource Icon)> RecentlyUsed = new();

    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private static readonly BlockingCollection<(string Path, TaskCompletionSource<(string, string, int)> Done)> Asked = new();
    private static int _answering, _open; // threads answering; questions without an answer yet
    private const int MostAnswering = 6;

    /// <summary>
    /// Display name, type name and system image-list index (-1 if unknown). Safe on any thread: some
    /// kinds of file have their icon made by a COM object that only works in a single-threaded
    /// apartment (internet shortcuts: elsewhere they come out as a blank page), so a worker thread's
    /// question is answered on a thread of that kind.
    /// </summary>
    /// <summary>
    /// A path on another computer: \\server\share, a drive mapped to one, or a device path. Told
    /// without touching it (a drive's kind is known locally).
    /// </summary>
    public static bool Remote(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return true;
        return path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && GetDriveTypeW(path[..2] + "\\") == 4 /* DRIVE_REMOTE */;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> RemoteIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> RemoteAsked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The icon number for something shown on the shell's thread (a dock's or the wheel's item). On this
    /// computer: at once. On another: null the first time, and asked on a worker, since a computer that's
    /// gone takes many seconds to say so; <paramref name="known"/> runs (on that worker) once it's known,
    /// and from then on it's given at once. -1: it has none.
    /// </summary>
    public static int? IconIndexSoon(string path, Action known)
    {
        if (!Remote(path)) return Describe(path).IconIndex;
        if (RemoteIcons.TryGetValue(path, out var index)) return index;
        if (RemoteAsked.TryAdd(path, 0))
            Task.Run(() =>
            {
                int found;
                try { found = Describe(path).IconIndex; }
                catch (Exception) { found = -1; }
                RemoteIcons[path] = found;
                RemoteAsked.TryRemove(path, out _);
                known();
            });
        return null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetDriveTypeW(string root);

    public static (string DisplayName, string TypeName, int IconIndex) Describe(string path)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return DescribeHere(path);
        var done = new TaskCompletionSource<(string, string, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Ask(path, done);
        return done.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// A question from a worker thread, for a thread that answers them: another one if they're all busy (an item
    /// on a network drive that's gone takes many seconds, and the rest mustn't wait for it). They end when nothing is asked for a while.
    /// </summary>
    private static void Ask(string path, TaskCompletionSource<(string, string, int)> done)
    {
        lock (Asked)
        {
            Asked.Add((path, done));
            if (++_open <= _answering || _answering >= MostAnswering) return;
            _answering++;
        }
        var thread = new Thread(Answer) { IsBackground = true, Name = "HUMA shell info" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static void Answer()
    {
        while (true)
        {
            if (!Asked.TryTake(out var asked, TimeSpan.FromSeconds(20)))
            {
                lock (Asked)
                {
                    if (!Asked.TryTake(out asked)) // else: asked just as it was leaving, answered too
                    {
                        _answering--;
                        return;
                    }
                }
            }
            try { asked.Done.SetResult(DescribeHere(asked.Path)); }
            catch (Exception ex) { asked.Done.SetException(ex); }
            lock (Asked) _open--;
        }
    }

    /// <summary>The threads answering now (for the tests).</summary>
    internal static int Answering { get { lock (Asked) return _answering; } }

    /// <summary>The icon of a kind of file, by its extension, whatever the file.</summary>
    private static int KindIcon(string extension)
    {
        var info = new SHFILEINFO();
        return SHGetFileInfo("x" + extension, 0x80, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES) != IntPtr.Zero ? info.iIcon : -1;
    }

    private static readonly object FirstAsk = new();
    private static volatile bool _ready;

    /// <summary>Windows gets its icon list ready at the first question, and fails any other asked meanwhile: asked once alone, about no file.</summary>
    private static void GetReady()
    {
        if (_ready) return;
        lock (FirstAsk)
        {
            if (_ready) return;
            KindIcon(".txt");
            _ready = true;
        }
    }

    private static (string DisplayName, string TypeName, int IconIndex) DescribeHere(string path)
    {
        GetReady();
        var info = new SHFILEINFO();
        const uint flags = SHGFI_SYSICONINDEX | SHGFI_DISPLAYNAME | SHGFI_TYPENAME;
        bool ok;
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("::", StringComparison.Ordinal))
        {
            // Shell items (the Recycle Bin, This PC…) aren't file paths: SHGetFileInfo only knows them by their item ID.
            ok = false;
            if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) == 0 && pidl != IntPtr.Zero)
            {
                try { ok = SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags | SHGFI_PIDL) != IntPtr.Zero; }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
        }
        else
        {
            ok = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) != IntPtr.Zero;
        }

        // A link whose own icon is gone (a game uninstalled) comes out as a blank page: the icon of links then.
        if (ok && path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && info.iIcon == KindIcon(".huma-no-such-kind") && KindIcon(".url") is >= 0 and var link)
            info.iIcon = link;

        var name = ok && !string.IsNullOrEmpty(info.szDisplayName)
            ? info.szDisplayName
            : System.IO.Path.GetFileName(path.TrimEnd('\\'));
        return (name, ok ? info.szTypeName ?? "" : "", ok ? info.iIcon : -1);
    }

    /// <summary>
    /// The icon for an image-list index, shown at <paramref name="sizeDip"/> on a screen at
    /// <paramref name="scale"/> (DPI / 96). Safe on any thread (the pictures are frozen, and made one at a
    /// time), so worker threads can make them ahead and the UI thread only takes them from the cache.
    /// </summary>
    public static ImageSource? Icon(int index, int sizeDip = 48, double scale = 1)
    {
        lock (IconCache) return IconLocked(index, sizeDip, scale);
    }

    private static ImageSource? IconLocked(int index, int sizeDip, double scale)
    {
        if (index < 0) return null;
        var pixels = Math.Max(16, (int)Math.Ceiling(sizeDip * Math.Max(1, scale)));
        // The smallest system list that has enough pixels. Jumbo only beyond 48 px: files without
        // 256 px art come out small in a corner of it.
        var (list, native) = pixels <= 32 ? (SHIL_LARGE, 32) : pixels <= 48 ? (SHIL_EXTRALARGE, 48) : (SHIL_JUMBO, 256);
        pixels = Math.Min(pixels, native); // never stored bigger than the source

        var key = (list, index, pixels);
        if (IconCache.TryGetValue(key, out var node))
        {
            RecentlyUsed.Remove(node);
            RecentlyUsed.AddFirst(node);
            return node.Value.Icon;
        }

        if (!ImageLists.TryGetValue(list, out var himl))
        {
            if (SHGetImageList(list, ref IID_IImageList, out himl) != 0) return null;
            ImageLists[list] = himl;
        }

        var hIcon = ImageList_GetIcon(himl, index, ILD_TRANSPARENT);
        if (hIcon == IntPtr.Zero) return null;
        ImageSource icon;
        try
        {
            icon = Copy(hIcon, pixels, native);
        }
        finally
        {
            DestroyIcon(hIcon);
        }

        IconCache[key] = RecentlyUsed.AddFirst((key, icon));
        _cachedIconBytes += Bytes(icon);
        while ((IconCache.Count > MaxCachedIcons || _cachedIconBytes > MaxCachedIconBytes) && IconCache.Count > 1 && RecentlyUsed.Last is { } oldest)
        {
            RecentlyUsed.RemoveLast();
            IconCache.Remove(oldest.Value.Key);
            _cachedIconBytes -= Bytes(oldest.Value.Icon);
        }
        return icon;
    }

    /// <summary>What a picture takes in memory: four bytes a pixel.</summary>
    internal static long Bytes(ImageSource? image) => image is BitmapSource b ? 4L * b.PixelWidth * b.PixelHeight : 0;

    /// <summary>
    /// The icon as a frozen bitmap of exactly <paramref name="pixels"/> square: scaled while it's
    /// made, then copied so nothing of the full-size original stays referenced.
    /// </summary>
    internal static ImageSource Copy(IntPtr hIcon, int pixels, int native)
    {
        var size = pixels < native ? BitmapSizeOptions.FromWidthAndHeight(pixels, pixels) : BitmapSizeOptions.FromEmptyOptions();
        var source = new FormatConvertedBitmap(Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, size), PixelFormats.Pbgra32, null, 0);
        var stride = source.PixelWidth * 4;
        var buffer = new byte[stride * source.PixelHeight];
        source.CopyPixels(buffer, stride, 0);
        var copy = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, buffer, stride);
        copy.Freeze();
        return copy;
    }
}
