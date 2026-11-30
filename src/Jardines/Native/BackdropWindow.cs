using System.Runtime.InteropServices;
using Jardines.Services;
using static Jardines.Native.NativeMethods;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Imaging = System.Drawing.Imaging;

namespace Jardines.Native;

/// <summary>What a garden backdrop should look like. <see cref="Rect"/> is in screen pixels.</summary>
public readonly record struct BackdropState(RECT Rect, Drawing.Color Color, byte Alpha, int Radius, bool Visible, bool Blur = false);

/// <summary>
/// The colored panel of a garden, drawn as a layered child window of the desktop that sits
/// between the wallpaper and the icons. Must be used on the backdrop thread only.
/// </summary>
internal sealed class BackdropWindow
{
    private const string ClassName = "JardinesBackdrop";
    private static readonly WndProcDelegate Proc = DefWindowProc; // kept alive for the class
    private static bool _registered;
    private static bool _loggedMissingLayer;

    private readonly IntPtr _hwnd;
    private readonly IntPtr _parent;
    private readonly IntPtr _insertAfter;
    /// <summary>What's painted now (null: nothing / hidden). Moving alone doesn't need a repaint, unless blurred.</summary>
    private (int W, int H, Drawing.Color Color, byte Alpha, int Radius, bool Blur, RECT At, int Wallpaper)? _painted;
    /// <summary>Backdrops all live on the backdrop thread, so they share one wallpaper cache.</summary>
    private static readonly WallpaperBlur Wallpaper = new();

    /// <summary>Frees the blurred wallpaper (backdrop thread). It is rebuilt if blur is used again.</summary>
    public static void ReleaseWallpaper() => Wallpaper.Release();

    private BackdropWindow(IntPtr hwnd, IntPtr parent, IntPtr insertAfter)
    {
        _hwnd = hwnd;
        _parent = parent;
        _insertAfter = insertAfter;
    }

    public bool IsAlive => IsWindow(_hwnd) && IsWindow(_parent);

    public static BackdropWindow? Create()
    {
        var (parent, insertAfter) = DesktopShell.FindBackdropLayer();
        if (parent == IntPtr.Zero)
        {
            if (!_loggedMissingLayer) Log.Error("Desktop backdrop layer not found; gardens will show without a background.");
            _loggedMissingLayer = true;
            return null;
        }

        var hInstance = GetModuleHandle(null);
        if (!_registered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = hInstance,
                lpszClassName = ClassName,
            };
            _registered = RegisterClassEx(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410; // already registered
        }

        var hwnd = CreateWindowEx((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE), ClassName, "",
            WS_CHILD | WS_CLIPSIBLINGS, 0, 0, 1, 1, parent, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            Log.Error($"Creating a garden backdrop failed: {Marshal.GetLastWin32Error()}");
            return null;
        }
        return new BackdropWindow(hwnd, parent, insertAfter);
    }

    public void Update(BackdropState s)
    {
        var w = s.Rect.Width;
        var h = s.Rect.Height;
        if (!s.Visible || w <= 0 || h <= 0)
        {
            ShowWindow(_hwnd, SW_HIDE);
            _painted = null;
            return;
        }

        var pos = new POINT(s.Rect.Left, s.Rect.Top);
        ScreenToClient(_parent, ref pos);
        SetWindowPos(_hwnd, _insertAfter, pos.X, pos.Y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);

        // A blurred backdrop shows the wallpaper behind it, so it changes with its position.
        var look = (w, h, s.Color, s.Alpha, s.Radius, s.Blur, s.Blur ? s.Rect : default, s.Blur ? WallpaperBlur.Version : 0);
        if (_painted == look) return; // just moved: the layered content stays as it is
        var fill = Drawing.Color.FromArgb(s.Alpha, s.Color);
        LayeredPaint.Present(_hwnd, w, h, g =>
        {
            if (s.Blur) LayeredPaint.FrostedPanel(g, w, h, s.Rect, Wallpaper, fill, s.Radius);
            else LayeredPaint.RoundedPanel(g, w, h, fill, s.Radius);
        });
        _painted = look;
    }

    public void Destroy()
    {
        if (IsWindow(_hwnd)) DestroyWindow(_hwnd);
    }
}

/// <summary>Paints per-pixel-alpha layered windows (garden backdrops, the drawing overlay).</summary>
internal static class LayeredPaint
{
    /// <summary>
    /// Paints a layered window's content at its current position. GDI+ draws straight into the
    /// DIB that UpdateLayeredWindow reads, so there is no intermediate buffer or copy.
    /// </summary>
    public static void Present(IntPtr hwnd, int w, int h, Action<Drawing.Graphics> paint)
    {
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // top-down, so the DIB's layout matches a GDI+ bitmap's
            biPlanes = 1,
            biBitCount = 32,
        };
        var dib = CreateDIBSection(screenDc, ref header, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (dib == IntPtr.Zero) return;
            using (var bmp = new Drawing.Bitmap(w, h, w * 4, Imaging.PixelFormat.Format32bppPArgb, bits))
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Drawing.Color.Transparent);
                paint(g);
                g.Flush(Drawing2D.FlushIntention.Sync);
            }

            var old = SelectObject(memDc, dib);
            var size = new SIZE { cx = w, cy = h };
            var src = new POINT(0, 0);
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
            UpdateLayeredWindow(hwnd, screenDc, IntPtr.Zero, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
            SelectObject(memDc, old);
        }
        finally
        {
            if (dib != IntPtr.Zero) DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>Paints a rounded, translucent rectangle filling w×h, optionally with a dashed outline.</summary>
    public static void RoundedPanel(Drawing.Graphics g, int w, int h, Drawing.Color fill, int radius,
                                    Drawing.Color? outline = null, float outlineWidth = 0)
    {
        var inset = Math.Max(0.5f, outlineWidth / 2);
        using var path = RoundedRect(new Drawing.RectangleF(inset, inset, w - 2 * inset, h - 2 * inset), radius);
        using var brush = new Drawing.SolidBrush(fill);
        g.FillPath(brush, path);
        if (outline is { } c && outlineWidth > 0)
        {
            using var pen = new Drawing.Pen(c, outlineWidth) { DashStyle = Drawing2D.DashStyle.Dash };
            g.DrawPath(pen, path);
        }
    }

    /// <summary>
    /// Blurred wallpaper (as seen behind <paramref name="screenRect"/>) under a tint, in a rounded
    /// shape. Falls back to the plain tint if the wallpaper can't be read.
    /// </summary>
    public static void FrostedPanel(Drawing.Graphics g, int w, int h, RECT screenRect, WallpaperBlur wallpaper, Drawing.Color tint, int radius)
    {
        using var path = RoundedRect(new Drawing.RectangleF(0.5f, 0.5f, w - 1, h - 1), radius);
        var state = g.Save();
        g.SetClip(path);
        var blurred = wallpaper.Paint(g, screenRect);
        g.Restore(state);
        if (!blurred)
        {
            RoundedPanel(g, w, h, tint, radius);
            return;
        }
        // Over an opaque blur, the tint can be lighter than over the bare wallpaper.
        using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(Math.Min(255, tint.A * 3 / 4 + 30), tint));
        g.FillPath(brush, path);
        // A touch of grain keeps the blur from looking like a flat gradient.
        Grain(g, path, w, h);
    }

    [ThreadStatic] private static Drawing.TextureBrush? _grain; // GDI+ objects must not be shared across threads

    private static void Grain(Drawing.Graphics g, Drawing2D.GraphicsPath path, int w, int h)
    {
        if (_grain is null)
        {
            var noise = new Drawing.Bitmap(64, 64, Imaging.PixelFormat.Format32bppArgb);
            var rng = new Random(7);
            for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
                noise.SetPixel(x, y, Drawing.Color.FromArgb(rng.Next(0, 10), 255, 255, 255));
            _grain = new Drawing.TextureBrush(noise);
        }
        g.FillPath(_grain, path);
    }

    private static Drawing2D.GraphicsPath RoundedRect(Drawing.RectangleF r, float radius)
    {
        var path = new Drawing2D.GraphicsPath();
        var d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
