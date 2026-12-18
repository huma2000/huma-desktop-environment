using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// Thumbnails of pictures, videos, PDFs and documents, as File Explorer shows them, from Windows'
/// own thumbnail handlers (and its thumbnail cache). Made on one worker thread of their own, in the
/// order asked for, and kept in a bounded cache keyed by path, size and the file's modified time.
/// Only real thumbnails come back: for files that have none (programs, shortcuts, unknown types)
/// the answer is null and their icon stays.
/// </summary>
public static class Thumbnails
{
    /// <summary>
    /// At most 300 thumbnails and 32 MB of them: big ones (zoomed gardens, Quick Look) push older ones
    /// out sooner instead of piling up.
    /// </summary>
    private const int MaxCached = 300;
    private const long MaxCachedBytes = 32L << 20;
    private static long _cachedBytes;

    /// <summary>Files whose "thumbnail" would only be their icon, or that point elsewhere.</summary>
    private static readonly HashSet<string> NoThumbnail = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".website", ".exe", ".msi", ".bat", ".cmd", ".com", ".scr", ".appref-ms", ".ini", ".dll", ".sys",
    };

    private static readonly object Lock = new();
    private static readonly Dictionary<(string Path, int Pixels, long Modified), LinkedListNode<((string, int, long) Key, BitmapSource? Image)>> Cache = new();
    private static readonly LinkedList<((string, int, long) Key, BitmapSource? Image)> RecentlyUsed = new();
    private static readonly Dictionary<(string Path, int Pixels, long Modified), TaskCompletionSource<BitmapSource?>> InFlight = new();
    private static readonly Queue<(string Path, int Pixels, long Modified, TaskCompletionSource<BitmapSource?> Done)> Jobs = new();
    private static readonly SemaphoreSlim Pending = new(0);
    private static Thread? _worker;

    /// <summary>Whether a file can have a thumbnail at all (folders, shortcuts and programs don't).</summary>
    public static bool MayHave(string path) =>
        !path.StartsWith("::", StringComparison.Ordinal) && !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
        && !NoThumbnail.Contains(Path.GetExtension(path)) && File.Exists(path);

    /// <summary>The thumbnail at about <paramref name="pixels"/> on its longer side, or null if the file has none.</summary>
    public static Task<BitmapSource?> GetAsync(string path, int pixels)
    {
        if (!MayHave(path)) return Task.FromResult<BitmapSource?>(null);
        long modified;
        try { modified = File.GetLastWriteTimeUtc(path).Ticks; }
        catch (Exception) { return Task.FromResult<BitmapSource?>(null); }

        var key = (path.ToLowerInvariant(), pixels, modified);
        lock (Lock)
        {
            if (Cache.TryGetValue(key, out var node))
            {
                RecentlyUsed.Remove(node);
                RecentlyUsed.AddFirst(node);
                return Task.FromResult(node.Value.Image);
            }
            if (InFlight.TryGetValue(key, out var existing)) return existing.Task;

            var done = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            InFlight[key] = done;
            Jobs.Enqueue((path, pixels, modified, done));
            EnsureWorker();
            Pending.Release();
            return done.Task;
        }
    }

    private static void EnsureWorker()
    {
        if (_worker is not null) return;
        // The shell's thumbnail handlers are COM objects that expect a single-threaded apartment.
        _worker = new Thread(Work) { IsBackground = true, Name = "HUMA thumbnails", Priority = ThreadPriority.BelowNormal };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    private static void Work()
    {
        while (true)
        {
            Pending.Wait();
            (string Path, int Pixels, long Modified, TaskCompletionSource<BitmapSource?> Done) job;
            lock (Lock)
            {
                if (Jobs.Count == 0) continue;
                job = Jobs.Dequeue();
            }

            BitmapSource? image = null;
            try { image = Make(job.Path, job.Pixels); }
            catch (Exception ex) { Log.Error($"Making a thumbnail of {job.Path} failed", ex); }

            lock (Lock)
            {
                var key = (job.Path.ToLowerInvariant(), job.Pixels, job.Modified);
                if (!Cache.ContainsKey(key))
                {
                    Cache[key] = RecentlyUsed.AddFirst((key, image));
                    _cachedBytes += ShellInfo.Bytes(image);
                    while ((Cache.Count > MaxCached || _cachedBytes > MaxCachedBytes) && Cache.Count > 1 && RecentlyUsed.Last is { } last)
                    {
                        RecentlyUsed.RemoveLast();
                        Cache.Remove(last.Value.Key);
                        _cachedBytes -= ShellInfo.Bytes(last.Value.Image);
                    }
                }
                InFlight.Remove(key);
            }
            job.Done.TrySetResult(image);
        }
    }

    private static BitmapSource? Make(string path, int pixels)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var obj) != 0 || obj is not IShellItemImageFactory factory) return null;
        try
        {
            var size = new SIZE { cx = pixels, cy = pixels };
            // Only a real thumbnail (no icon instead), fitted into the size asked for.
            if (factory.GetImage(size, SIIGBF_THUMBNAILONLY, out var bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            try { return FromHBitmap(bitmap); }
            finally { DeleteObject(bitmap); }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// The shell's 32-bit bitmap as a frozen WPF image. Its alpha is premultiplied; a picture without
    /// any (all zero, as JPEG thumbnails often come) is made opaque.
    /// </summary>
    internal static BitmapSource? FromHBitmap(IntPtr bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BITMAP>(), out var info) == 0 || info.bmWidth <= 0 || info.bmHeight == 0) return null;
        var width = info.bmWidth;
        var height = Math.Abs(info.bmHeight);
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32,
        };
        var stride = width * 4;
        var pixels = new byte[stride * height];
        var dc = CreateCompatibleDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null;
        }
        finally
        {
            DeleteDC(dc);
        }

        var anyAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] == 0) continue;
            anyAlpha = true;
            break;
        }
        if (!anyAlpha)
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        image.Freeze();
        return image;
    }

    private const int SIIGBF_THUMBNAILONLY = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public short bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? item);

    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr obj, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
