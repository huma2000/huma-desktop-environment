using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Huma.Core.Native;

/// <summary>
/// Pictures of icons other programs hand HUMA (tray icons, badges). The handle comes from
/// another program, so it's checked first: something that isn't an icon gives nothing, and an
/// icon larger than anything shown is scaled down rather than kept at its size.
/// </summary>
public static class IconImages
{
    /// <summary>Larger than any icon a program has a reason to send: refused.</summary>
    private const int Largest = 1024;

    /// <summary>A frozen copy (usable on any thread) of at most <paramref name="maxPixels"/> a side; null if it isn't an icon.</summary>
    public static ImageSource? FromHandle(IntPtr icon, int maxPixels = 128)
    {
        if (icon == IntPtr.Zero) return null;
        try
        {
            var (width, height) = Size(icon);
            if (width <= 0 || height <= 0 || width > Largest || height > Largest) return null;
            var options = width > maxPixels || height > maxPixels
                ? BitmapSizeOptions.FromWidthAndHeight(maxPixels, maxPixels)
                : BitmapSizeOptions.FromEmptyOptions();
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, options);
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null; // destroyed meanwhile, or not an icon after all
        }
    }

    /// <summary>The icon's size in pixels; (0, 0) if the handle isn't an icon.</summary>
    private static (int Width, int Height) Size(IntPtr icon)
    {
        if (!GetIconInfo(icon, out var info)) return (0, 0);
        try
        {
            var bitmap = info.hbmColor != IntPtr.Zero ? info.hbmColor : info.hbmMask;
            if (bitmap == IntPtr.Zero || GetObject(bitmap, Marshal.SizeOf<BITMAP>(), out var bits) == 0) return (0, 0);
            // A mask-only (monochrome) icon is twice as tall: the AND and XOR masks one above the other.
            return (bits.bmWidth, info.hbmColor != IntPtr.Zero ? bits.bmHeight : bits.bmHeight / 2);
        }
        finally
        {
            if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
            if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot, yHotspot;
        public IntPtr hbmMask, hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr obj, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}

/// <summary>Whether HUMA runs as administrator.</summary>
public static class Elevation
{
    /// <summary>
    /// True when HUMA runs elevated. Only then do ordinary programs need to be let through to its
    /// windows (Windows blocks messages from lower integrity, never from higher); letting them
    /// through otherwise would only open HUMA to sandboxed (low-integrity) processes.
    /// </summary>
    public static bool IsElevated { get; } = Read();

    private static bool Read()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
