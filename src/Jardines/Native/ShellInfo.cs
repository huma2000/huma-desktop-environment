using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Jardines.Native.NativeMethods;

namespace Jardines.Native;

/// <summary>Display names and 48px shell icons, cached by system image-list index.</summary>
internal static class ShellInfo
{
    private static Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
    private static IntPtr _imageList;
    private static readonly Dictionary<int, ImageSource> IconCache = new();

    public static (string DisplayName, ImageSource? Icon) Get(string path)
    {
        var info = new SHFILEINFO();
        var ok = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                               SHGFI_SYSICONINDEX | SHGFI_DISPLAYNAME) != IntPtr.Zero;

        var name = ok && !string.IsNullOrEmpty(info.szDisplayName)
            ? info.szDisplayName
            : System.IO.Path.GetFileName(path.TrimEnd('\\'));

        return (name, ok ? GetIcon(info.iIcon) : null);
    }

    private static ImageSource? GetIcon(int index)
    {
        if (IconCache.TryGetValue(index, out var cached)) return cached;

        if (_imageList == IntPtr.Zero && SHGetImageList(SHIL_EXTRALARGE, ref IID_IImageList, out _imageList) != 0)
            return null;

        var hIcon = ImageList_GetIcon(_imageList, index, ILD_TRANSPARENT);
        if (hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            IconCache[index] = src;
            return src;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
