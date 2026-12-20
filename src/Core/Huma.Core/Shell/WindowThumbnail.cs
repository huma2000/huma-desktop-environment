using System.Runtime.InteropServices;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>
/// A live picture of a window, drawn by Windows (DWM) into a part of one of HUMA's windows. HUMA
/// never copies the picture: it costs no memory here and stays up to date by itself.
/// </summary>
public sealed class WindowThumbnail : IDisposable
{
    private const uint DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_RECTSOURCE = 0x2, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;
    private IntPtr _handle;

    /// <summary>Shows <paramref name="source"/> in <paramref name="destination"/> (a top-level window of HUMA's).</summary>
    public WindowThumbnail(IntPtr destination, IntPtr source)
    {
        if (DwmRegisterThumbnail(destination, source, out var handle) == 0) _handle = handle;
    }

    /// <summary>Whether Windows agreed to draw it (the window may have closed).</summary>
    public bool IsValid => _handle != IntPtr.Zero;

    /// <summary>The window's size, in physical pixels; empty if unknown.</summary>
    public (int Width, int Height) SourceSize() =>
        IsValid && DwmQueryThumbnailSourceSize(_handle, out var size) == 0 ? (size.cx, size.cy) : (0, 0);

    /// <summary>Draws it into <paramref name="area"/>, in physical pixels from the destination's top-left corner.</summary>
    /// <param name="part">Only this part of the window, in its own pixels; null: all of it.</param>
    public void Show(RECT area, RECT? part = null)
    {
        if (!IsValid) return;
        var properties = new ThumbnailProperties
        {
            Flags = DWM_TNP_RECTDESTINATION | DWM_TNP_OPACITY | DWM_TNP_VISIBLE | DWM_TNP_SOURCECLIENTAREAONLY | (part is null ? 0 : DWM_TNP_RECTSOURCE),
            Destination = area, Source = part ?? default, Opacity = 255, Visible = true, SourceClientAreaOnly = false,
        };
        DwmUpdateThumbnailProperties(_handle, ref properties);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        DwmUnregisterThumbnail(_handle);
        _handle = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public uint Flags;
        public RECT Destination;
        public RECT Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out SIZE size);
}
