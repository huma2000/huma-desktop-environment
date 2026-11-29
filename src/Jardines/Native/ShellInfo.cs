using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Jardines.Native.NativeMethods;

namespace Jardines.Native;

/// <summary>Display names, type names and shell icons, cached by system image-list index and size.</summary>
internal static class ShellInfo
{
    private const int SHIL_LARGE = 0;  // 32 px
    private const int SHIL_JUMBO = 4;  // 256 px
    private const uint SHGFI_TYPENAME = 0x400;

    private static Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
    private static readonly Dictionary<int, IntPtr> ImageLists = new();
    private static readonly Dictionary<(int List, int Index), ImageSource> IconCache = new();

    /// <summary>Display name, type name and system image-list index (-1 if unknown). Safe on any thread.</summary>
    public static (string DisplayName, string TypeName, int IconIndex) Describe(string path)
    {
        var info = new SHFILEINFO();
        var ok = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                               SHGFI_SYSICONINDEX | SHGFI_DISPLAYNAME | SHGFI_TYPENAME) != IntPtr.Zero;

        var name = ok && !string.IsNullOrEmpty(info.szDisplayName)
            ? info.szDisplayName
            : System.IO.Path.GetFileName(path.TrimEnd('\\'));
        return (name, ok ? info.szTypeName ?? "" : "", ok ? info.iIcon : -1);
    }

    /// <summary>The icon for an image-list index, from the list that suits <paramref name="sizeDip"/>. UI thread only.</summary>
    public static ImageSource? Icon(int index, int sizeDip = 48)
    {
        if (index < 0) return null;
        // Jumbo icons only for the largest size: files without 256 px art come out tiny in a corner.
        var list = sizeDip <= 32 ? SHIL_LARGE : sizeDip <= 64 ? SHIL_EXTRALARGE : SHIL_JUMBO;
        if (IconCache.TryGetValue((list, index), out var cached)) return cached;

        if (!ImageLists.TryGetValue(list, out var himl))
        {
            if (SHGetImageList(list, ref IID_IImageList, out himl) != 0) return null;
            ImageLists[list] = himl;
        }

        var hIcon = ImageList_GetIcon(himl, index, ILD_TRANSPARENT);
        if (hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            IconCache[(list, index)] = src;
            return src;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
