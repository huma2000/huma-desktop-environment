using System.Runtime.InteropServices;
using Jardines.Services;
using static Huma.Core.Native.NativeMethods;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Imaging = System.Drawing.Imaging;

namespace Jardines.Native;

/// <summary>A colored label behind one desktop icon: its cell in screen pixels.</summary>
public readonly record struct BackdropLabel(RECT Cell, Drawing.Color Color);

/// <summary>
/// What a garden backdrop should look like. <see cref="Rect"/> is in screen pixels.
/// <see cref="Picture"/> (a full path) replaces the blur; <see cref="Labels"/> are painted over it all.
/// </summary>
public readonly record struct BackdropState(RECT Rect, Drawing.Color Color, byte Alpha, int Radius, bool Visible, bool Blur = false, bool Mica = false, double Fade = 1,
    string? Picture = null, Models.PictureFit Fit = Models.PictureFit.Fill, BackdropLabel[]? Labels = null, bool Bottom = false)
{
    /// <summary>The labels relative to the garden (moving the garden moves its icons too: nothing to repaint).</summary>
    public string LabelsKey
    {
        get
        {
            if (Labels is not { Length: > 0 } labels) return "";
            var origin = Rect;
            return string.Join(";", labels.Select(l => $"{l.Cell.Left - origin.Left},{l.Cell.Top - origin.Top},{l.Cell.Width},{l.Cell.Height},{l.Color.ToArgb()}"));
        }
    }
}

/// <summary>
/// The colored panel of a garden, drawn as a layered child window of the desktop that sits
/// between the wallpaper and the icons. Must be used on the backdrop thread only.
/// </summary>
/// <remarks>
/// The panel is painted normally (WM_PAINT) and made see-through as a whole with
/// SetLayeredWindowAttributes; the rounded corners come from a window region. Per-pixel alpha
/// (UpdateLayeredWindow) is not used here: on recent Windows builds the desktop window that hosts
/// the backdrop has no redirection surface, and per-pixel layered children inside it are never
/// composed (the panel stayed invisible at every opacity).
/// </remarks>
internal sealed class BackdropWindow
{
    private const string ClassName = "JardinesBackdrop";
    private const uint WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014, LWA_ALPHA = 0x2;
    private static readonly WndProcDelegate Proc = WindowProc; // kept alive for the class
    private static bool _registered;
    private static bool _loggedMissingLayer;
    /// <summary>Live backdrops by window handle, for WM_PAINT (backdrop thread only).</summary>
    private static readonly Dictionary<IntPtr, BackdropWindow> Windows = new();

    private readonly IntPtr _hwnd;
    private readonly IntPtr _parent;
    private readonly IntPtr _insertAfter;
    /// <summary>What's painted now (null: nothing / hidden). Moving alone doesn't need a repaint, unless blurred.</summary>
    private (int W, int H, Drawing.Color Color, byte Alpha, int Radius, bool Blur, bool Mica, RECT At, int Wallpaper, string? Picture, Models.PictureFit Fit, string Labels)? _painted;
    /// <summary>The size and corner radius the window region was made for.</summary>
    private (int W, int H, int Radius) _region;
    /// <summary>The panel's pixels, copied to the window on WM_PAINT.</summary>
    private IntPtr _bufferDc, _bufferBitmap, _bufferOld;
    private int _bufferW, _bufferH;
    /// <summary>Backdrops all live on the backdrop thread, so they share one wallpaper cache.</summary>
    private static readonly WallpaperBlur Wallpaper = new();

    /// <summary>Frees the blurred wallpaper (backdrop thread). It is rebuilt if blur is used again.</summary>
    public static void ReleaseWallpaper() => Wallpaper.Release();

    private BackdropWindow(IntPtr hwnd, IntPtr parent, IntPtr insertAfter)
    {
        _hwnd = hwnd;
        _parent = parent;
        _insertAfter = insertAfter;
        Windows[hwnd] = this;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                return new IntPtr(1); // WM_PAINT covers everything
            case WM_PAINT:
                var dc = BeginPaint(hwnd, out var ps);
                if (Windows.TryGetValue(hwnd, out var self) && self._bufferDc != IntPtr.Zero)
                    BitBlt(dc, 0, 0, self._bufferW, self._bufferH, self._bufferDc, 0, 0, 0x00CC0020 /* SRCCOPY */);
                EndPaint(hwnd, ref ps);
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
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
            FreeBuffer(); // hidden gardens (other pages, quick-hide) hold no pixels
            return;
        }

        var pos = new POINT(s.Rect.Left, s.Rect.Top);
        ScreenToClient(_parent, ref pos);
        SetWindowPos(_hwnd, s.Bottom ? BottomOfLayer() : _insertAfter, pos.X, pos.Y, w, h,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | (s.Bottom && BottomOfLayer() == _hwnd ? SWP_NOZORDER : 0));

        // A blurred backdrop shows the wallpaper behind it, so it changes with its position. A picture
        // takes the blur's place. (Pictures never change under the same name: they're named by content.)
        var picture = s.Picture is { } path ? GardenPictures.Load(path) : null;
        var blur = s.Blur && picture is null;
        var look = (w, h, s.Color, s.Alpha, s.Radius, blur, blur && s.Mica, blur ? s.Rect : default, blur ? WallpaperBlur.Version : 0,
            picture is null ? null : s.Picture, s.Fit, s.LabelsKey);
        if (_painted != look)
        {
            if (_region != (w, h, s.Radius))
            {
                // The window owns the region from here on (no DeleteObject).
                SetWindowRgn(_hwnd, s.Radius > 0
                    ? CreateRoundRectRgn(0, 0, w + 1, h + 1, s.Radius * 2, s.Radius * 2)
                    : CreateRectRgn(0, 0, w, h), true);
                _region = (w, h, s.Radius);
            }

            _frosted = false;
            if (EnsureBuffer(w, h, out var bits))
            {
                using var bmp = new Drawing.Bitmap(w, h, w * 4, Imaging.PixelFormat.Format32bppPArgb, bits);
                using var g = Drawing.Graphics.FromImage(bmp);
                g.Clear(s.Color);
                if (picture is not null)
                {
                    GardenPictures.Paint(g, picture, w, h, s.Fit); // at the garden's opacity, like the color
                }
                else if (blur && Wallpaper.Paint(g, s.Rect, s.Mica))
                {
                    using var tint = new Drawing.SolidBrush(LayeredPaint.TintOverBlur(s.Color, s.Alpha, s.Mica));
                    g.FillRectangle(tint, 0, 0, w, h);
                    if (!s.Mica) LayeredPaint.Grain(g, new Drawing.Rectangle(0, 0, w, h));
                    _frosted = true;
                }
                if (s.Labels is { Length: > 0 } labels) LayeredPaint.Labels(g, labels.Select(l => (
                    new Drawing.Rectangle(l.Cell.Left - s.Rect.Left, l.Cell.Top - s.Rect.Top, l.Cell.Width, l.Cell.Height), l.Color)));
                g.Flush(Drawing2D.FlushIntention.Sync);
            }
            _alpha = null;
            InvalidateRect(_hwnd, IntPtr.Zero, false);
            _painted = look;
        }

        // Plain color: the whole panel at the garden's opacity. Blurred: opaque (the blur is the
        // see-through look). A faded garden (until hovered) lets most of the wallpaper through.
        var alpha = (byte)Math.Round((_frosted ? 255 : s.Alpha) * Math.Clamp(s.Fade, 0, 1));
        if (_alpha != alpha)
        {
            SetLayeredWindowAttributes(_hwnd, 0, alpha, LWA_ALPHA);
            _alpha = alpha;
        }
        UpdateWindow(_hwnd);
    }

    private bool _frosted;
    private byte? _alpha;

    /// <summary>A w×h 32-bit bitmap selected into a memory DC (reused while the size stays the same).</summary>
    private bool EnsureBuffer(int w, int h, out IntPtr bits)
    {
        bits = _bufferBits;
        if (_bufferDc != IntPtr.Zero && _bufferW == w && _bufferH == h) return true;
        FreeBuffer();

        var screenDc = GetDC(IntPtr.Zero);
        try
        {
            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down, like a GDI+ bitmap
                biPlanes = 1,
                biBitCount = 32,
            };
            var dib = CreateDIBSection(screenDc, ref header, 0, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) return false;
            _bufferDc = CreateCompatibleDC(screenDc);
            _bufferBitmap = dib;
            _bufferOld = SelectObject(_bufferDc, dib);
            _bufferBits = bits;
            _bufferW = w;
            _bufferH = h;
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private IntPtr _bufferBits;

    private void FreeBuffer()
    {
        if (_bufferDc == IntPtr.Zero) return;
        SelectObject(_bufferDc, _bufferOld);
        DeleteObject(_bufferBitmap);
        DeleteDC(_bufferDc);
        _bufferDc = _bufferBitmap = _bufferOld = _bufferBits = IntPtr.Zero;
        _bufferW = _bufferH = 0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    /// <summary>
    /// Where a backdrop goes to be under every garden's: just above the wallpaper's window (HDE's
    /// own wallpaper, <see cref="BackdropState.Bottom"/>). Itself if it's already there.
    /// </summary>
    private IntPtr BottomOfLayer()
    {
        if (_insertAfter == HWND_TOP) return HWND_BOTTOM; // older Windows: the layer is the wallpaper's own window
        var wallpaper = FindWindowEx(_parent, IntPtr.Zero, "WorkerW", null);
        if (wallpaper == IntPtr.Zero) return HWND_BOTTOM;
        var above = GetWindow(wallpaper, 3 /* GW_HWNDPREV */);
        return above == IntPtr.Zero ? _insertAfter : above;
    }

    public void Destroy()
    {
        Windows.Remove(_hwnd);
        if (IsWindow(_hwnd)) DestroyWindow(_hwnd);
        FreeBuffer();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore;
        public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
    }

    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);
    [DllImport("user32.dll")] private static extern bool UpdateWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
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

    /// <summary>Colored labels: a rounded patch behind each labeled item (its cell, a little inset).</summary>
    public static void Labels(Drawing.Graphics g, IEnumerable<(Drawing.Rectangle Cell, Drawing.Color Color)> labels)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        foreach (var (cell, color) in labels)
        {
            var inset = Math.Max(1, Math.Min(cell.Width, cell.Height) / 20);
            var r = new Drawing.RectangleF(cell.Left + inset, cell.Top + inset, cell.Width - 2 * inset, cell.Height - 2 * inset);
            if (r.Width <= 2 || r.Height <= 2) continue;
            using var path = RoundedRect(r, Math.Min(r.Width, r.Height) / 8);
            using var brush = new Drawing.SolidBrush(color);
            g.FillPath(brush, path);
        }
        g.SmoothingMode = mode;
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
    public static void FrostedPanel(Drawing.Graphics g, int w, int h, RECT screenRect, WallpaperBlur wallpaper, Drawing.Color tint, int radius, bool mica = false)
    {
        using var path = RoundedRect(new Drawing.RectangleF(0.5f, 0.5f, w - 1, h - 1), radius);
        var state = g.Save();
        g.SetClip(path);
        var blurred = wallpaper.Paint(g, screenRect, mica);
        g.Restore(state);
        if (!blurred)
        {
            RoundedPanel(g, w, h, tint, radius);
            return;
        }
        using var brush = new Drawing.SolidBrush(TintOverBlur(tint, tint.A, mica));
        g.FillPath(brush, path);
        // A touch of grain keeps the frosted blur from looking like a flat gradient (Mica is meant to be smooth).
        if (!mica) Grain(g, path, w, h);
    }

    /// <summary>
    /// The garden color laid over the blurred wallpaper. Frosted: lighter than over the bare
    /// wallpaper, the blur shows through. Mica: the opacity is the material's strength, from a
    /// hint of the color to almost all of it.
    /// </summary>
    public static Drawing.Color TintOverBlur(Drawing.Color color, int alpha, bool mica) =>
        Drawing.Color.FromArgb(mica ? Math.Clamp(alpha * 9 / 10, 20, 235) : Math.Min(255, alpha * 3 / 4 + 30), color);

    [ThreadStatic] private static Drawing.TextureBrush? _grain; // GDI+ objects must not be shared across threads

    /// <summary>The same grain over a whole rectangle.</summary>
    internal static void Grain(Drawing.Graphics g, Drawing.Rectangle area)
    {
        EnsureGrain();
        g.FillRectangle(_grain!, area);
    }

    private static void Grain(Drawing.Graphics g, Drawing2D.GraphicsPath path, int w, int h)
    {
        EnsureGrain();
        g.FillPath(_grain!, path);
    }

    private static void EnsureGrain()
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
    }

    private static Drawing2D.GraphicsPath RoundedRect(Drawing.RectangleF r, float radius)
    {
        var path = new Drawing2D.GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        var d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
