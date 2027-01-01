using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Gardens.Models;
using Gardens.Native;
using Gardens.Services;
using static Huma.Core.Native.NativeMethods;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace Gardens.Views;

public sealed class GardenItemView : System.ComponentModel.INotifyPropertyChanged
{
    private ImageSource? _icon;

    public required string Path { get; init; }
    public required string DisplayName { get; init; }

    /// <summary>The item's icon; replaced by its thumbnail when that's ready.</summary>
    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    private Brush? _labelBrush;

    /// <summary>The item's colored label, drawn behind it; null: none.</summary>
    public Brush? LabelBrush
    {
        get => _labelBrush;
        set
        {
            if (ReferenceEquals(_labelBrush, value)) return;
            _labelBrush = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(LabelBrush)));
        }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public string TypeName { get; init; } = "";
    public string Modified { get; init; } = "";
    public string Size { get; init; } = "";
}

/// <summary>
/// The part of a garden that sits above the desktop icons: title bar, frame and resize edges.
/// For a standard garden the body is see-through and click-through (the real icons live there,
/// over a backdrop drawn behind them). A portal garden draws its folder's contents itself.
/// </summary>
public partial class GardenWindow : Window
{
    /// <summary>Invisible resize frame around the visible garden.</summary>
    public const double HitFrameDip = 5;
    /// <summary>Smallest garden that drawing one on the desktop creates.</summary>
    public const double MinGardenWidthDip = 120;
    public const double MinGardenHeightDip = 80;
    /// <summary>Width kept free at the right of a scrolling garden's body for its scrollbar.</summary>
    public const double ScrollBarDip = 12;
    /// <summary>What's left of a hidden title: a thin strip to grab, hover and right-click.</summary>
    private const double GripDip = 7;
    /// <summary>How deep the resize edges are: the invisible frame and a little of the garden itself (ResizeFrame).</summary>
    private const double ResizeBorderDip = HitFrameDip + 3;
    /// <summary>How far along an edge, from its end, a corner reaches.</summary>
    private const double ResizeCornerDip = 20;

    private const int WM_SIZING = 0x0214;
    private const int WM_MOVING = 0x0216;
    private const int WM_SIZE = 0x0005;
    private const int WM_SETCURSOR = 0x0020;
    private const int WM_STYLECHANGING = 0x007C;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_CAPTURECHANGED = 0x0215;
    private const int HTCAPTION = 2, HTLEFT = 10, HTBOTTOMRIGHT = 17;
    private const int GWL_STYLE = -16;
    private const int VK_ESCAPE = 0x1B;
    /// <summary>
    /// The styles Windows Snap (and maximize/minimize) keys on: a sizing frame and the maximize and
    /// minimize boxes. Gardens never have them; their resize edges come from <see cref="GardenEdges"/>
    /// and Gardens moves and resizes them itself (see <see cref="BeginUserDrag"/>).
    /// </summary>
    private const uint SnapStyles = 0x00040000 /* WS_THICKFRAME */ | 0x00010000 /* WS_MAXIMIZEBOX */ | 0x00020000 /* WS_MINIMIZEBOX */;

    private static readonly string[] ImageExtensions = { ".ico", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

    /// <summary>Portals paint their blurred background on the UI thread; one wallpaper cache for all of them.</summary>
    private static readonly WallpaperBlur PortalWallpaper = new();

    /// <summary>No garden uses a blurred background any more: let the wallpaper copy go (rebuilt on demand).</summary>
    public static void ReleasePortalWallpaper() => PortalWallpaper.Release();

    /// <summary>The UI thread's blurred wallpaper, shared with the icon veil and the tint color.</summary>
    internal static WallpaperBlur UiWallpaper => PortalWallpaper;

    private readonly GardenManager _manager;
    private readonly ObservableCollection<GardenItemView> _items = new();
    private readonly WindowChrome _chrome = new()
    {
        CaptionHeight = 0,
        ResizeBorderThickness = new Thickness(0), // the edges are the garden's own (WM_NCHITTEST)
        GlassFrameThickness = new Thickness(0),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
    };
    private FileSystemWatcher? _portalWatcher;
    private DispatcherTimer? _portalRefresh;
    private bool _hoverExpanded;
    private bool _collapsedView;
    private Point? _dragStart;
    private int _refreshVersion;
    private bool _constructed;
    private DispatcherTimer? _hoverWatch;
    private int _hoverOutsideTicks;
    private double _scrollFirst;
    private int _scrollShown, _scrollTotal;
    private bool _titleUnfolded;
    private bool _blurScheduled;
    private bool _closed;
    /// <summary>Blurred background buffers, reused while the size stays the same (a move repaints every frame).</summary>
    private Drawing.Bitmap? _blurBuffer;
    private WriteableBitmap? _blurTarget;
    private bool _dropHighlighted;
    private bool _darkText;
    private int _shownIconPixels;
    /// <summary>The members a drawn standard garden shows right now, to notice changes.</summary>
    private string _shownMembers = "";
    /// <summary>The Windows context menu while it's open (it needs some of our window messages).</summary>
    private ShellContextMenu? _shellMenu;
    private bool _peeking;
    /// <summary>An item to select once the items are (re)loaded (see <see cref="Reveal"/>).</summary>
    private string? _pendingSelect;
    private DispatcherTimer? _flashTimer;

    private enum UserDrag { None, Move, Size }
    /// <summary>The move or resize the user is doing right now (Gardens' own, never Windows').</summary>
    private UserDrag _drag;
    private (Snapping.Edge X, Snapping.Edge Y) _dragEdges;
    private POINT _dragCursor;
    private RECT _dragStartRect;
    /// <summary>While moving: the garden whose title bar is under the pointer (dropping here makes tabs).</summary>
    private GardenWindow? _mergeTarget;
    /// <summary>A tab being dragged (out of the garden, or onto another garden's title bar).</summary>
    private int _tabDrag = -1;
    private POINT _tabDragFrom;
    private bool _tabDragMoved;

    // Portals browsing inside their folder tree.
    /// <summary>The subfolder a portal shows; null: its own folder.</summary>
    private string? _folder;
    /// <summary>Where Back goes (null entries: the portal's own folder).</summary>
    private readonly Stack<string?> _history = new();
    /// <summary>The live search text (empty: everything shows).</summary>
    private string _filter = "";
    private Border? _backButton, _upButton, _searchButton;
    private TextBlock? _searchGlyph;
    private DispatcherTimer? _returnHome;
    private DispatcherTimer? _columnsChanged;

    public GardenWindow(GardenModel model, GardenManager manager)
    {
        InitializeComponent();
        Model = model;
        _manager = manager;
        WindowChrome.SetWindowChrome(this, _chrome);
        ItemsList.ItemsSource = _items;
        PreviewKeyDown += OnMagicLookKey;
        Root.ContextMenu = new ContextMenu();
        Root.ContextMenu.Closed += (_, _) =>
        {
            if (!TitleBar.IsMouseOver) FoldTitle();
            if (!IsMouseOver) OnPointerLeft();
        };

        SetupDrop();
        SetupTabDrag();
        SetupPortalBrowsing();
        ApplyItemsMode();
        ApplyLooks();
        ApplyTitle();
        ApplyLock();
        ApplyRollState();
        SetupPortalWatcher();

        LocationChanged += (_, _) => OnGeometryChanged();
        SizeChanged += (_, _) => OnGeometryChanged();
        IsVisibleChanged += (_, _) => _manager.OnGardenGeometryChanged(this);
        ScrollTrack.SizeChanged += (_, _) => UpdateScrollThumb();
        TitleBar.SizeChanged += (_, _) => FitTitleText();
        Theme.Changed += OnThemeChanged;
        _constructed = true;
    }

    public GardenModel Model { get; }

    private bool IsPortal => Model.Kind == GardenKind.Portal;

    /// <summary>A garden of widgets: no desktop icons, no folder.</summary>
    private bool IsWidgets => Model.Kind == GardenKind.Widgets;

    /// <summary>A standard garden that draws its icons itself (the real ones are parked).</summary>
    private bool IsDrawnStandard => Model.Kind == GardenKind.Standard && Model.EffectiveIconStyle == GardenIconStyle.Drawn;

    /// <summary>The garden draws its items right now: portals, drawn gardens, and every garden while peeking.</summary>
    private bool DrawsItemsNow => Model.DrawsItems || _peeking;

    /// <summary>A standard garden showing its members itself (drawn, or peeking above the windows).</summary>
    private bool ShowsMembers => Model.Kind == GardenKind.Standard && DrawsItemsNow;

    /// <summary>The members (and tab) shown right now, to notice when they change.</summary>
    private string MembersSignature => $"{Model.ActiveTab}|{string.Join("|", Model.Items)}";

    /// <summary>Showing only the title bar right now (rolled up and not being peeked at).</summary>
    public bool IsCollapsedView => _collapsedView;

    /// <summary>Highest first row a scrolling garden can show.</summary>
    public int ScrollMaxRow => Math.Max(0, _scrollTotal - _scrollShown);

    /// <summary>Height in DIPs when not rolled up (comes from the active display layout).</summary>
    public double ExpandedHeight { get; set; } = 230;

    /// <summary>Height of the full title bar, which follows the title's font size.</summary>
    private double FullTitleDip => Math.Max(24, Math.Round(Math.Clamp(Model.TitleSize, 8, 40) * 1.55 + 8));

    /// <summary>Height the title takes in the layout (a hidden title leaves only its grip).</summary>
    private double TitleRowDip => Model.HideTitle && !_collapsedView ? GripDip : FullTitleDip;

    private double CollapsedHeight => FullTitleDip + 2 + 2 * HitFrameDip;

    /// <summary>Height in DIPs the window should have right now (rolled up or not).</summary>
    public double VisibleHeightDip => HeightDipFor(ExpandedHeight);

    /// <summary>As <see cref="VisibleHeightDip"/>, if it were this tall when not rolled up.</summary>
    public double HeightDipFor(double expanded) => _collapsedView ? CollapsedHeight : expanded;

    public IntPtr Hwnd => new WindowInteropHelper(this).EnsureHandle();

    public double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>The visible garden (without the invisible resize frame), in screen pixels.</summary>
    public RECT? GardenRectPx
    {
        get
        {
            if (!GetWindowRect(Hwnd, out var r)) return null;
            var m = (int)Math.Round(HitFrameDip * Scale);
            return new RECT { Left = r.Left + m, Top = r.Top + m, Right = r.Right - m, Bottom = r.Bottom - m };
        }
    }

    /// <summary>Height of the title bar (plus top border) in pixels: where the icons start.</summary>
    public int TitlePx => (int)Math.Round((TitleRowDip + 1) * Scale);

    /// <summary>
    /// Where the window will be, before it's made: made there, it needn't be moved or sized after, and
    /// each of those waits for WPF's drawing thread. <paramref name="scale"/>: the monitor's.
    /// </summary>
    public void StartAt(RECT r, double scale) =>
        (Left, Top, Width, Height) = (r.Left / scale, r.Top / scale, r.Width / scale, r.Height / scale);

    /// <summary>Positions the window in physical pixels (works across monitors with different DPI).</summary>
    public void Place(RECT r)
    {
        var hwnd = Hwnd;
        if (GetWindowRect(hwnd, out var already) && already.Equals(r)) return;
        // Crossing onto a monitor with another DPI makes WPF rescale the window (WM_DPICHANGED),
        // so a second pass re-applies the exact size we want.
        for (var pass = 0; pass < 2; pass++)
        {
            SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            if (GetWindowRect(hwnd, out var now) && now.Equals(r)) break;
        }
    }

    /// <summary>Makes the garden taller so all its icons fit.</summary>
    public void GrowTo(double heightDip)
    {
        ExpandedHeight = heightDip;
        if (!_collapsedView) Height = heightDip;
    }

    /// <summary>Re-applies translated texts after the language changes.</summary>
    public void RefreshTexts()
    {
        RefreshItems();
        if (!DrawsItemsNow) SetEmptyHint(EmptyHint.Visibility == Visibility.Visible);
        if (DrawsItemsNow && CurrentView.View == PortalView.Details) ApplyPortalView(); // column headers
    }

    public void SetEmptyHint(bool empty)
    {
        if (DrawsItemsNow) return; // set by RefreshItems
        if (IsWidgets)
        {
            EmptyHint.Text = Loc.Get("EmptyWidgetGarden");
            EmptyHint.Visibility = Model.Widgets is { Count: > 0 } ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        EmptyHint.Text = Loc.Get("EmptyGarden");
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The wallpaper changed: a blurred portal repaints its background.</summary>
    public void OnWallpaperChanged()
    {
        if (DrawsItemsNow && Model.Blur) ScheduleBlur();
    }

    private void OnGeometryChanged()
    {
        _manager.OnGardenGeometryChanged(this);
        if (DrawsItemsNow && (Model.Blur || Model.Picture is not null)) ScheduleBlur(); // a picture repaints only if the size changed
    }

    private void OnThemeChanged()
    {
        ApplyAppearance();
        ApplyTitle(); // an "Automatic" title font is the theme's
        if (DrawsItemsNow) ApplyPortalView();
    }

    /// <summary>
    /// Re-applies every setting from the model (after the settings window changed it). The manager
    /// takes care of the icons and the backdrop.
    /// </summary>
    public void ReapplySettings()
    {
        ApplyLooks();
        ApplyItemsMode();
        ApplyTitle();
        ApplyLock();
        ApplyRollState();
        UpdateDocked();
        if (_collapsedView) Height = VisibleHeightDip;
        if (IsPortal && !Model.BrowseInPlace) GoHome();
        UpdatePortalChrome();
    }

    /// <summary>A drawn standard garden's members changed (joined, left, renamed): redraw them.</summary>
    public void OnMembersChanged()
    {
        if (!ShowsMembers) return;
        if (MembersSignature != _shownMembers) RefreshItems();
    }

    /// <summary>Whether the garden draws its items itself, and how: list visibility, templates, items.</summary>
    private void ApplyItemsMode()
    {
        ItemsList.Visibility = DrawsItemsNow ? Visibility.Visible : Visibility.Collapsed;
        Root.AllowDrop = DrawsItemsNow;
        ApplyAppearance();
        ApplyPortalView();
        if (DrawsItemsNow && (PortalIconPixels != _shownIconPixels || ThumbnailsNow != _shownThumbnails)) RefreshItems();
        if (!DrawsItemsNow)
        {
            _items.Clear();
            _shownMembers = "";
            _shownIconPixels = 0;
        }
    }

    /// <summary>Thumbnails instead of icons: the garden's option, in the icon view at 48 and up.</summary>
    private bool ThumbnailsNow => Model.Thumbnails && CurrentView.View == PortalView.Icons && CurrentView.IconSize >= 48;

    private bool _shownThumbnails;

    /// <summary>Most thumbnails asked for at once (a folder of thousands of photos shows the first ones).</summary>
    private const int MaxThumbnails = 500;

    /// <summary>Asks for the shown items' thumbnails; each replaces its icon when ready, unless the garden has moved on.</summary>
    private void LoadThumbnails(int version, int iconSize)
    {
        var pixels = (int)Math.Ceiling(iconSize * Math.Max(1, Scale));
        foreach (var item in _items.Take(MaxThumbnails).ToList())
        {
            Thumbnails.GetAsync(item.Path, pixels).ContinueWith(t => Dispatcher.InvokeAsync(() =>
            {
                if (version == _refreshVersion && t.Status == TaskStatus.RanToCompletion && t.Result is { } image) item.Icon = image;
            }), TaskScheduler.Default);
        }
    }

    // ------------------------------------------------------------ desktop attachment

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;

        // No taskbar/Alt-Tab entry, and clicking a garden never steals focus from your apps.
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = (ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
        // Not a window to Windows Snap: no sizing frame, no maximize or minimize (WM_STYLECHANGING
        // keeps it that way when WPF updates the styles).
        var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style & ~(long)SnapStyles));

        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        DesktopLayer.Add(hwnd); // docks always go above it
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        Dispatcher.BeginInvoke(ApplyScrollbarHiding, DispatcherPriority.Loaded);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_shellMenu is not null && _shellMenu.HandleMenuMessage(msg, wParam, lParam, out var menuResult))
        {
            handled = true;
            return menuResult;
        }
        switch (msg)
        {
            case WM_ENTERSIZEMOVE:
                _manager.OnInteractionStarted(this);
                break;
            case WM_EXITSIZEMOVE:
                // The user finished moving or resizing: remember it for the current display setup.
                if (!_collapsedView) ExpandedHeight = ActualHeight;
                _manager.OnGardenArrangedByUser(this);
                UpdateDocked();
                break;
            case WM_WINDOWPOSCHANGING:
            {
                var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                var changed = false;
                // Pin to the bottom of the z-order (just above the desktop that owns us); while peeking,
                // to the top: other programs (Explorer, as it rearranges the desktop's windows) would
                // otherwise take all but one garden out of "topmost".
                if ((wp.flags & SWP_NOZORDER) == 0 && wp.hwndInsertAfter != (_peeking ? HWND_TOPMOST : HWND_BOTTOM))
                {
                    wp.hwndInsertAfter = _peeking ? HWND_TOPMOST : HWND_BOTTOM;
                    changed = true;
                }
                // Moves and resizes from another thread or program (Win+arrow snapping, Snap
                // Layouts, window arranging tools) are refused: a garden is part of the desktop and
                // only moves when the user moves it, or when Gardens places it (on this thread).
                if (InSendMessage() && (wp.flags & (SWP_NOMOVE | SWP_NOSIZE)) != (SWP_NOMOVE | SWP_NOSIZE))
                {
                    wp.flags |= SWP_NOMOVE | SWP_NOSIZE;
                    changed = true;
                }
                if (changed) Marshal.StructureToPtr(wp, lParam, false);
                break;
            }
            case WM_STYLECHANGING when (int)wParam == GWL_STYLE:
            {
                // STYLESTRUCT { styleOld, styleNew }: never take the styles Windows Snap keys on.
                var styleNew = (uint)Marshal.ReadInt32(lParam, 4);
                if ((styleNew & SnapStyles) != 0) Marshal.WriteInt32(lParam, 4, (int)(styleNew & ~SnapStyles));
                break;
            }
            case WM_SYSCOMMAND:
                // No maximizing, minimizing, restoring, or the keyboard move/size of the window menu.
                switch ((int)wParam & 0xFFF0)
                {
                    case 0xF000: // SC_SIZE
                    case 0xF010: // SC_MOVE
                    case 0xF020: // SC_MINIMIZE
                    case 0xF030: // SC_MAXIMIZE
                    case 0xF120: // SC_RESTORE
                        handled = true;
                        return IntPtr.Zero;
                }
                break;
            case WM_SIZE when (int)wParam is 1 or 2: // SIZE_MINIMIZED, SIZE_MAXIMIZED: put it back
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_closed) ShowWindow(Hwnd, 4 /* SW_SHOWNOACTIVATE: restores the size and place */);
                });
                break;
            case WM_NCHITTEST when !Model.Locked:
            {
                // The screen's coordinates can be negative (a screen to the left of the main one).
                var at = lParam.ToInt64();
                if (!GetWindowRect(hwnd, out var r)) break;
                var edge = GardenEdges.At((short)(at & 0xFFFF) - r.Left, (short)((at >> 16) & 0xFFFF) - r.Top, r.Width, r.Height,
                    (int)Math.Round(ResizeBorderDip * Scale), (int)Math.Round(ResizeCornerDip * Scale), sidesOnly: _collapsedView);
                if (edge == GardenEdges.None) break;
                handled = true;
                return new IntPtr(edge);
            }
            case WM_SETCURSOR when !Model.Locked:
                // Windows only shows the resize pointers on windows with a sizing frame.
                if (!ShowSizeCursor((int)(lParam.ToInt64() & 0xFFFF))) break;
                handled = true;
                return new IntPtr(1);
            case WM_NCLBUTTONDOWN:
            {
                // The resize edges: Gardens resizes the garden itself, so Windows' snapping never starts.
                var ht = (int)wParam;
                if (ht == HTCAPTION || ht is >= HTLEFT and <= HTBOTTOMRIGHT)
                {
                    if (!Model.Locked) BeginUserDrag(ht == HTCAPTION ? UserDrag.Move : UserDrag.Size, ht - 9);
                    handled = true;
                    return IntPtr.Zero;
                }
                break;
            }
            case WM_NCLBUTTONDBLCLK:
                handled = true; // a double-click on the frame maximizes a window; not a garden
                return IntPtr.Zero;
            case WM_MOUSEMOVE when _drag != UserDrag.None:
                ContinueUserDrag();
                handled = true;
                return IntPtr.Zero;
            case WM_LBUTTONUP when _drag != UserDrag.None:
                EndUserDrag(cancel: false);
                handled = true;
                return IntPtr.Zero;
            case WM_CAPTURECHANGED when _drag != UserDrag.None:
                EndUserDrag(cancel: false); // something else took the mouse: stop where it is
                break;
        }
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------ moving and resizing

    /// <summary>
    /// Starts moving (by the title bar) or resizing (by an edge; <paramref name="wmsz"/> says which,
    /// as in WM_SIZING). Gardens follows the mouse itself instead of Windows' move/size loop, which
    /// is where Windows Snap lives: a garden dragged to a screen edge snaps only to what Gardens'
    /// own snapping offers.
    /// </summary>
    private void BeginUserDrag(UserDrag kind, int wmsz)
    {
        if (_drag != UserDrag.None || !GetCursorPos(out _dragCursor) || !GetWindowRect(Hwnd, out _dragStartRect)) return;
        _drag = kind;
        _dragEdges = kind == UserDrag.Size ? Snapping.SizingEdges(wmsz) : (Snapping.Edge.None, Snapping.Edge.None);
        _dragEdge = kind == UserDrag.Size ? wmsz + 9 : GardenEdges.None;
        SetCapture(Hwnd);
        _manager.OnInteractionStarted(this);
    }

    /// <summary>The edge or corner being dragged (its pointer stays while the mouse is held).</summary>
    private int _dragEdge;

    /// <summary>The resize pointer for an edge or corner (a WM_NCHITTEST answer); false if it isn't one.</summary>
    private static bool ShowSizeCursor(int edge)
    {
        if (GardenEdges.Cursor(edge) is not { } cursor) return false;
        SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(cursor)));
        return true;
    }

    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

    private void ContinueUserDrag()
    {
        if (!GetCursorPos(out var p)) return;
        if (IsKeyDown(VK_ESCAPE))
        {
            EndUserDrag(cancel: true);
            return;
        }
        ShowSizeCursor(_dragEdge);
        var dx = p.X - _dragCursor.X;
        var dy = p.Y - _dragCursor.Y;
        RECT r;
        if (_drag == UserDrag.Move)
        {
            // Keep the current size: it changes on the way onto a monitor with another scaling.
            GetWindowRect(Hwnd, out var now);
            r = new RECT { Left = _dragStartRect.Left + dx, Top = _dragStartRect.Top + dy };
            r.Right = r.Left + now.Width;
            r.Bottom = r.Top + now.Height;
        }
        else
        {
            r = _dragStartRect;
            var minW = (int)Math.Round(MinWidth * Scale);
            var minH = (int)Math.Round(MinHeight * Scale);
            if (_dragEdges.X == Snapping.Edge.Left) r.Left = Math.Min(r.Left + dx, r.Right - minW);
            if (_dragEdges.X == Snapping.Edge.Right) r.Right = Math.Max(r.Right + dx, r.Left + minW);
            if (_dragEdges.Y == Snapping.Edge.Top) r.Top = Math.Min(r.Top + dy, r.Bottom - minH);
            if (_dragEdges.Y == Snapping.Edge.Bottom) r.Bottom = Math.Max(r.Bottom + dy, r.Top + minH);
        }
        r = Snapped(r, _drag == UserDrag.Move, _dragEdges);
        if (_drag == UserDrag.Move) r = KeepTitleReachable(r, p);
        SetWindowPos(Hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);

        // Over another garden's title bar: dropping here makes this garden a tab there.
        if (_drag == UserDrag.Move) SetMergeTarget(Model.Kind == GardenKind.Standard ? _manager.TitleBarAt(p, this) : null);
    }

    private void EndUserDrag(bool cancel)
    {
        if (_drag == UserDrag.None) return;
        _drag = UserDrag.None; // first: releasing the capture comes back here (WM_CAPTURECHANGED)
        ReleaseCapture();
        var target = _mergeTarget;
        SetMergeTarget(null);

        if (cancel)
        {
            var r = _dragStartRect;
            SetWindowPos(Hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        }
        else if (target is not null && GetCursorPos(out var p) && _manager.TitleBarAt(p, this) == target
                 && _manager.MergeIntoTabs(Model, target.Model))
        {
            return; // this garden is a tab of the other one now; its window is gone
        }

        // The user finished moving or resizing: remember it for the current display setup.
        if (!_collapsedView && GetWindowRect(Hwnd, out var now)) ExpandedHeight = now.Height / Scale;
        _manager.OnGardenArrangedByUser(this);
        UpdateDocked();
    }

    /// <summary>
    /// Keeps the title bar inside the work area of the monitor under the pointer (not above the
    /// top of the screen, not under the taskbar), as Windows does for windows, so the garden can
    /// always be grabbed again.
    /// </summary>
    private RECT KeepTitleReachable(RECT r, POINT cursor)
    {
        var work = _manager.Display.FromRect(new RECT { Left = cursor.X, Top = cursor.Y, Right = cursor.X + 1, Bottom = cursor.Y + 1 }).Work;
        var m = (int)Math.Round(HitFrameDip * Scale);
        var title = (int)Math.Round(FullTitleDip * Scale);
        var top = r.Top + m;
        var dy = top < work.Top ? work.Top - top : top + title > work.Bottom ? work.Bottom - title - top : 0;
        return dy == 0 ? r : new RECT { Left = r.Left, Right = r.Right, Top = r.Top + dy, Bottom = r.Bottom + dy };
    }

    /// <summary>The rectangle (window, with its invisible frame) snapped by Gardens' rules. The "move freely" keys skip it.</summary>
    private RECT Snapped(RECT proposed, bool moving, (Snapping.Edge X, Snapping.Edge Y) edges)
    {
        if (Gestures.HeldAll(_manager.Config.Shortcuts.FreeMoveModifiers)) return proposed;
        var m = (int)Math.Round(HitFrameDip * Scale);
        var visible = new RECT { Left = proposed.Left + m, Top = proposed.Top + m, Right = proposed.Right - m, Bottom = proposed.Bottom - m };
        var snapped = Snapping.Snap(visible, moving, edges, Scale, _manager.SnapTargets(this), _manager.Display, _manager.Config);
        return snapped.Equals(visible)
            ? proposed
            : new RECT { Left = snapped.Left - m, Top = snapped.Top - m, Right = snapped.Right + m, Bottom = snapped.Bottom + m };
    }

    private void SetMergeTarget(GardenWindow? target)
    {
        if (target == _mergeTarget) return;
        _mergeTarget?.SetMergeHighlight(false);
        _mergeTarget = target;
        _mergeTarget?.SetMergeHighlight(true);
    }

    /// <summary>Shows that a garden (or tab) dropped on this title bar would become a tab here.</summary>
    public void SetMergeHighlight(bool on)
    {
        if (_closed) return;
        if (on)
        {
            _flashTimer?.Stop();
            Plate.BorderBrush = Theme.Brush(ThemeColor.Accent);
            TitleBar.ToolTip = Loc.Get("DropToMakeTab");
        }
        else
        {
            ApplyAppearance();
            TitleBar.ToolTip = TitleToolTip;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        Theme.Changed -= OnThemeChanged;
        DisposePortalWatcher();
        _portalRefresh?.Stop();
        _hoverWatch?.Stop();
        _hoverDelay?.Stop();
        _flashTimer?.Stop();
        _returnHome?.Stop();
        _columnsChanged?.Stop();
        _scrollbarWatch?.Stop();
        _portalRetry?.Stop();
        DropBlurBuffers();
        _items.Clear();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------ appearance

    /// <summary>
    /// The theme's titles as tabs, for a garden following the theme (its colour Automatic) with a
    /// title showing: the title on a tab as wide as it, the panel the body alone under it.
    /// </summary>
    public bool TitleTabbed => Theme.TitleTabs && !Model.HideTitle
        && (string.IsNullOrEmpty(Model.Color) || Model.Color.Equals("auto", StringComparison.OrdinalIgnoreCase));

    /// <summary>What's painted as the garden: the whole window, or (titles as tabs) the body under the tab.</summary>
    private Border Plate => TitleTabbed ? BodyFrame : Root;

    /// <summary>The garden's outline at rest: bevelled when the theme is and the garden follows it.</summary>
    private Brush RestingOutline() =>
        Theme.Bevelled && (string.IsNullOrEmpty(Model.Color) || Model.Color.Equals("auto", StringComparison.OrdinalIgnoreCase))
            ? Theme.Edge()
            : new SolidColorBrush(_darkText ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    private HaikuBox? _tabBox;

    /// <summary>The close box on a Haiku tab, before the title (or the garden's tabs).</summary>
    private void ShowTabBox(bool show)
    {
        if (TitleTab.Child is not Grid grid) return;
        if (show && _tabBox is null)
        {
            if (grid.ColumnDefinitions.Count == 0)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            Grid.SetColumn(TabStrip, 1);
            Grid.SetColumn(TitleStack, 1);
            _tabBox = new HaikuBox(zoom: false, () => Theme.Color(ThemeColor.TitleTab), ToggleRoll, Loc.Get("RollUp"))
            {
                Width = 13, Height = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            grid.Children.Add(_tabBox);
        }
        else if (!show && _tabBox is not null)
        {
            grid.Children.Remove(_tabBox);
            _tabBox = null;
        }
        _tabBox?.InvalidateVisual();
    }

    /// <summary>Puts the title on its tab, or back on the band across the garden.</summary>
    private void ApplyTitleTab(Color surface, double opacity)
    {
        var r = Math.Clamp(Model.CornerRadius, 0, GardenModel.MaxCornerRadius);
        if (TitleTabbed)
        {
            // The band stays (invisible: alpha 1) so the whole top can still be grabbed; the tab is the title's.
            Root.Background = null;
            Root.BorderThickness = new Thickness(0);
            BodyFrame.BorderThickness = new Thickness(1);
            BodyFrame.CornerRadius = new CornerRadius(Model.TitleAlign == TitleAlignment.Left ? 0 : r, Model.TitleAlign == TitleAlignment.Right ? 0 : r, r, r);
            TitleBar.Background = new SolidColorBrush(Color.FromArgb(1, surface.R, surface.G, surface.B));
            TitleTab.Background = Theme.Decor == ThemeDecor.Glossy ? Theme.Gel(Theme.Color(ThemeColor.TitleTab)) : Theme.Brush(ThemeColor.TitleTab);
            TitleTab.BorderBrush = Theme.Bevelled ? Theme.Edge() : Theme.Brush(ThemeColor.SurfaceBorder);
            TitleTab.BorderThickness = new Thickness(1, 1, 1, 0);
            TitleTab.CornerRadius = new CornerRadius(Math.Min(r, 6), Math.Min(r, 6), 0, 0);
            TitleTab.Padding = new Thickness(10, 0, 10, 0);
            TitleContent.Margin = new Thickness(0);
            if (Theme.Frame == ThemeFrame.BeOS)
            {
                // Haiku's tab: a gradient from nearly white, framed dark, square, with its close box,
                // which rolls the garden up (a garden isn't closed).
                var tab = Theme.Color(ThemeColor.TitleTab);
                var frame = Theme.Color(ThemeColor.Menu);
                TitleTab.Background = Theme.Gradient(Theme.Tint(tab, 0.1925), tab);
                TitleTab.BorderBrush = Theme.Split(Theme.Tint(frame, Theme.Darken2), Theme.Tint(frame, Theme.Darken3));
                TitleTab.CornerRadius = new CornerRadius(0);
                TitleTab.Padding = new Thickness(5, 0, 10, 0);
            }
        }
        else
        {
            BodyFrame.Background = null;
            BodyFrame.BorderBrush = null;
            BodyFrame.BorderThickness = new Thickness(0);
            Root.BorderThickness = new Thickness(1);
            TitleTab.Background = null;
            TitleTab.BorderBrush = null;
            TitleTab.BorderThickness = new Thickness(0);
            TitleTab.Padding = new Thickness(0);
            TitleContent.Margin = new Thickness(10, 0, 10, 0);
        }
        ShowTabBox(TitleTabbed && Theme.Frame == ThemeFrame.BeOS);
    }

    /// <summary>
    /// Where the garden's backdrop goes, in screen pixels: the whole garden, or (titles as tabs) the
    /// body under the title row.
    /// </summary>
    public RECT? BackdropRectPx
    {
        get
        {
            if (GardenRectPx is not { } r) return null;
            if (TitleTabbed) r.Top = Math.Min(r.Bottom, r.Top + (int)Math.Round(TitleRowDip * Scale));
            return r;
        }
    }

    private void ApplyAppearance()
    {
        var c = Theme.GardenColor(Model.Color);
        var opacity = Math.Clamp(Model.Opacity, 0.05, 1.0);
        _darkText = Theme.UseDarkText(c, opacity, Model.Blur);
        var fg = Theme.ReadableText(_darkText);

        // Standard gardens: the body stays fully transparent so clicks reach the real icons; the
        // color is painted by the backdrop behind the icons. Portals paint their own background.
        if (DrawsItemsNow)
        {
            if (Model.Blur || HasPicture)
            {
                _paintedPicture = null; // the look changed: paint again
                ScheduleBlur();
            }
            else
            {
                DropBlurBuffers();
                Plate.Background = new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), c.R, c.G, c.B));
            }
        }
        else
        {
            // Widget gardens: the backdrop paints them too, but there are no real icons to reach
            // through them; alpha 1 (invisible) keeps their empty room clickable (their menu).
            Plate.Background = IsWidgets ? new SolidColorBrush(Color.FromArgb(1, c.R, c.G, c.B)) : null;
        }
        // The title band: automatic (a little stronger than the body) or the garden's own setting.
        // Never fully 0: a layered window lets clicks through fully transparent pixels, and the
        // title must stay grabbable. Alpha 1 is invisible.
        var titleAlpha = Model.TitleOpacity is { } t ? Math.Clamp(t, 0, 1) * 255 : Math.Min(255, opacity * 255 + 60);
        TitleBar.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Max(1, Math.Round(titleAlpha)), c.R, c.G, c.B));
        Root.CornerRadius = new CornerRadius(Math.Clamp(Model.CornerRadius, 0, GardenModel.MaxCornerRadius));
        ApplyTitleRow();
        Plate.BorderBrush = RestingOutline();
        ApplyTitleTab(c, opacity);

        TitleText.Foreground = new SolidColorBrush(TitleTabbed ? Theme.Color(ThemeColor.TitleTabText) : fg);
        LockGlyph.Foreground = new SolidColorBrush(fg);
        TitleShadow.Opacity = _darkText || TitleTabbed ? 0 : 0.8;
        EmptyHint.Foreground = new SolidColorBrush(Color.FromArgb(0xB0, fg.R, fg.G, fg.B));
        ScrollTrack.Background = new SolidColorBrush(Color.FromArgb(0x26, fg.R, fg.G, fg.B));
        ScrollThumb.Background = new SolidColorBrush(Color.FromArgb(0xB0, fg.R, fg.G, fg.B));
        ItemsList.Foreground = new SolidColorBrush(fg);
        ItemsList.Resources["Gardens.ItemHover"] = new SolidColorBrush(Color.FromArgb(0x26, fg.R, fg.G, fg.B));
        ItemsList.Resources["Gardens.ItemSelected"] = new SolidColorBrush(Color.FromArgb(0x4D, fg.R, fg.G, fg.B));
        ItemsList.Resources["Gardens.ItemTextEffect"] = _darkText ? null : new DropShadowEffect { ShadowDepth = 1, BlurRadius = 3, Opacity = 0.9 };

        TitleText.Text = TitleNow;
        TitleBar.ToolTip = TitleToolTip;
        FitTitleText();
        BuildTabStrip();
        if (IsWidgets) ApplyWidgets();
        _manager.OnAppearanceChanged(this);
    }

    // ------------------------------------------------------------ widget gardens

    private WrapPanel? _widgetPanel;

    /// <summary>The widgets again: in the garden's text colour, at its widget size.</summary>
    private void ApplyWidgets()
    {
        if (_widgetPanel is null)
        {
            _widgetPanel = new WrapPanel { Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
            Body.Children.Add(_widgetPanel);
        }
        _widgetPanel.Children.Clear();
        var fg = Theme.ReadableText(_darkText);
        var text = FrozenBrush(fg);
        var hover = FrozenBrush(Color.FromArgb(0x26, fg.R, fg.G, fg.B));
        // Not fully clear: a layered window lets clicks on fully clear pixels through to the desktop.
        var resting = FrozenBrush(Color.FromArgb(1, 0, 0, 0));
        var size = Math.Clamp(Model.IconSize, 32, 96);
        foreach (var settings in Model.Widgets ?? new())
        {
            var widget = Huma.Core.Widgets.Widget.Create(settings, new Huma.Core.Widgets.WidgetLook(text, hover, size, true));
            widget.Background = resting;
            widget.Margin = new Thickness(2);
            widget.Tag = settings;
            widget.StateChanged += _manager.RequestSave;
            widget.SettingsChanged += () =>
            {
                _manager.RequestSave();
                ApplyWidgets();
            };
            widget.MouseEnter += (_, _) => widget.Background = hover;
            widget.MouseLeave += (_, _) => widget.Background = resting;
            widget.MouseLeftButtonDown += (_, e) => e.Handled = true;
            widget.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                widget.Open();
            };
            _widgetPanel.Children.Add(widget);
        }
        SetEmptyHint(true);
    }

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void ChangeWidgets(Action<List<Huma.Core.Widgets.WidgetSettings>> change)
    {
        Model.Widgets ??= new();
        change(Model.Widgets);
        _manager.RequestSave();
        ApplyWidgets();
    }

    private static Huma.Core.Widgets.Widget? WidgetAt(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Huma.Core.Widgets.Widget widget) return widget;
        return null;
    }

    /// <summary>A widget's menu in a garden: its options, its place among the others, and removing it.</summary>
    private void FillWidgetMenu(ContextMenu menu, Huma.Core.Widgets.Widget widget)
    {
        var settings = widget.Settings;
        var list = Model.Widgets ?? new();
        var at = list.IndexOf(settings);
        menu.Items.Add(new MenuItem { Header = Huma.Core.Widgets.Widget.KindName(settings.Kind), IsEnabled = false });
        widget.AddOptions(menu);
        menu.Items.Add(new Separator());
        var earlier = Add(menu, Loc.Get("WidgetMoveEarlier"), () => ChangeWidgets(w => { w.RemoveAt(at); w.Insert(at - 1, settings); }));
        earlier.IsEnabled = at > 0;
        var later = Add(menu, Loc.Get("WidgetMoveLater"), () => ChangeWidgets(w => { w.RemoveAt(at); w.Insert(at + 1, settings); }));
        later.IsEnabled = at >= 0 && at < list.Count - 1;
        Add(menu, Loc.Get("WidgetRemoveFromGarden"), () => ChangeWidgets(w => w.Remove(settings)));
        menu.Items.Add(new Separator());
        AddWidgetMenus(menu);
    }

    /// <summary>Adding widgets, and their size in this garden.</summary>
    private void AddWidgetMenus(ItemsControl menu)
    {
        var add = new MenuItem { Header = Loc.Get("WidgetGardenAdd") };
        foreach (var kind in Huma.Core.Widgets.Widget.Kinds)
            Add(add, Huma.Core.Widgets.Widget.KindName(kind), () => ChangeWidgets(w => w.Add(new Huma.Core.Widgets.WidgetSettings { Kind = kind })));
        menu.Items.Add(add);
        var size = new MenuItem { Header = Loc.Get("WidgetGardenSize") };
        foreach (var (key, value) in new[] { ("WidgetSizeSmall", 40), ("WidgetSizeMedium", 64), ("WidgetSizeLarge", 96) })
            Add(size, Loc.Get(key), () => ChangeWidgets(_ => Model.IconSize = value), Model.IconSize == value);
        menu.Items.Add(size);
    }

    private void ScheduleBlur()
    {
        if (_blurScheduled) return;
        _blurScheduled = true;
        Dispatcher.InvokeAsync(() =>
        {
            _blurScheduled = false;
            if (_closed || !DrawsItemsNow) return;
            if (HasPicture) PaintPicture();
            else if (Model.Blur) PaintPortalBlur();
        }, DispatcherPriority.Render);
    }

    /// <summary>The garden has a picture as its background (that can be found).</summary>
    private bool HasPicture => Model.Picture is not null && _manager.PicturePath(Model) is not null;

    /// <summary>What the picture background was painted for: it only depends on the size, not the position.</summary>
    private (int W, int H, string Path, PictureFit Fit, Color Color, int Radius)? _paintedPicture;

    /// <summary>
    /// A picture as the background: the garden's color, the picture over it, in the garden's rounded
    /// shape; all of it at the garden's opacity (the brush's), like the plain color.
    /// </summary>
    private void PaintPicture()
    {
        if (BackdropRectPx is not { } r || r.Width <= 0 || r.Height <= 0 || _manager.PicturePath(Model) is not { } path) return;
        var c = Theme.GardenColor(Model.Color);
        var radius = (int)Math.Round(Model.CornerRadius * Scale);
        var look = (r.Width, r.Height, path, Model.PictureFit, c, radius);
        var opacity = Math.Clamp(Model.Opacity, 0.05, 1);
        if (_paintedPicture == look && Plate.Background is ImageBrush painted)
        {
            if (Math.Abs(painted.Opacity - opacity) > 0.001) Plate.Background = new ImageBrush(_blurTarget) { Stretch = Stretch.Fill, Opacity = opacity };
            return;
        }
        if (GardenPictures.Load(path) is not { } picture) return;

        var dpi = 96 * Scale;
        if (_blurBuffer is null || _blurTarget is null || _blurBuffer.Width != r.Width || _blurBuffer.Height != r.Height ||
            Math.Abs(_blurTarget.DpiX - dpi) > 0.01)
        {
            _blurBuffer?.Dispose();
            _blurBuffer = new Drawing.Bitmap(r.Width, r.Height, Imaging.PixelFormat.Format32bppPArgb);
            _blurTarget = new WriteableBitmap(r.Width, r.Height, dpi, dpi, PixelFormats.Pbgra32, null);
        }
        using (var g = Drawing.Graphics.FromImage(_blurBuffer))
        {
            g.Clear(Drawing.Color.Transparent);
            // Opaque inside the garden's shape (the brush's opacity makes it see-through), so the
            // whole garden stays clickable where the picture leaves space (fit, center).
            LayeredPaint.RoundedPanel(g, r.Width, r.Height, Drawing.Color.FromArgb(255, c.R, c.G, c.B), radius);
            var state = g.Save();
            using (var shape = new Drawing.Drawing2D.GraphicsPath())
            {
                var d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
                if (radius <= 0) shape.AddRectangle(new Drawing.Rectangle(0, 0, r.Width, r.Height));
                else
                {
                    shape.AddArc(0, 0, d, d, 180, 90);
                    shape.AddArc(r.Width - d - 1, 0, d, d, 270, 90);
                    shape.AddArc(r.Width - d - 1, r.Height - d - 1, d, d, 0, 90);
                    shape.AddArc(0, r.Height - d - 1, d, d, 90, 90);
                    shape.CloseFigure();
                }
                g.SetClip(shape);
                GardenPictures.Paint(g, picture, r.Width, r.Height, Model.PictureFit);
            }
            g.Restore(state);
        }
        var data = _blurBuffer.LockBits(new Drawing.Rectangle(0, 0, r.Width, r.Height), Imaging.ImageLockMode.ReadOnly, _blurBuffer.PixelFormat);
        try
        {
            _blurTarget.WritePixels(new Int32Rect(0, 0, r.Width, r.Height), data.Scan0, data.Stride * r.Height, data.Stride);
        }
        finally
        {
            _blurBuffer.UnlockBits(data);
        }
        Plate.Background = new ImageBrush(_blurTarget) { Stretch = Stretch.Fill, Opacity = opacity };
        _paintedPicture = look;
    }

    /// <summary>A blurred portal shows the wallpaper behind it, frosted and tinted, as its background.</summary>
    private void PaintPortalBlur()
    {
        if (BackdropRectPx is not { } r || r.Width <= 0 || r.Height <= 0) return;
        var c = Theme.GardenColor(Model.Color);
        var tint = Drawing.Color.FromArgb((int)(Math.Clamp(Model.Opacity, 0.05, 1) * 255), c.R, c.G, c.B);
        var radius = (int)Math.Round(Model.CornerRadius * Scale);

        // Same size as last time (moving): paint into the same two buffers instead of allocating
        // two new full-size bitmaps per frame.
        var dpi = 96 * Scale;
        if (_blurBuffer is null || _blurTarget is null || _blurBuffer.Width != r.Width || _blurBuffer.Height != r.Height ||
            Math.Abs(_blurTarget.DpiX - dpi) > 0.01)
        {
            _blurBuffer?.Dispose();
            _blurBuffer = new Drawing.Bitmap(r.Width, r.Height, Imaging.PixelFormat.Format32bppPArgb);
            _blurTarget = new WriteableBitmap(r.Width, r.Height, dpi, dpi, PixelFormats.Pbgra32, null);
            Plate.Background = new ImageBrush(_blurTarget) { Stretch = Stretch.Fill };
        }
        else if (Plate.Background is not ImageBrush { ImageSource: WriteableBitmap, Opacity: 1.0 }) // (a picture's brush is see-through)
        {
            Plate.Background = new ImageBrush(_blurTarget) { Stretch = Stretch.Fill };
        }

        using (var g = Drawing.Graphics.FromImage(_blurBuffer))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            LayeredPaint.FrostedPanel(g, r.Width, r.Height, r, PortalWallpaper, tint, radius, Model.Mica);
        }
        var data = _blurBuffer.LockBits(new Drawing.Rectangle(0, 0, r.Width, r.Height), Imaging.ImageLockMode.ReadOnly, _blurBuffer.PixelFormat);
        try
        {
            _blurTarget.WritePixels(new Int32Rect(0, 0, r.Width, r.Height), data.Scan0, data.Stride * r.Height, data.Stride);
        }
        finally
        {
            _blurBuffer.UnlockBits(data);
        }
    }

    /// <summary>Not blurred any more: the buffers go.</summary>
    private void DropBlurBuffers()
    {
        _blurBuffer?.Dispose();
        _blurBuffer = null;
        _blurTarget = null;
        _paintedPicture = null;
    }

    private void SetTitleOpacity(double? value)
    {
        Model.TitleOpacity = value;
        ApplyAppearance();
        _manager.RequestSave();
    }

    /// <summary>Blurred background on or off; <paramref name="mica"/>: the Mica look rather than frosted.</summary>
    private void SetBlur(bool on, bool mica)
    {
        Model.Blur = on;
        if (on) Model.Mica = mica;
        ApplyAppearance();
        _manager.RequestSave();
    }

    // ------------------------------------------------------------ fade and privacy

    private bool _revealed;
    private Effect? _titleEffect;

    /// <summary>Whether everything of the garden fades (not just its icons) right now.</summary>
    public bool FadedWhole => Model.Fade == GardenFade.Garden && !_revealed;

    /// <summary>The icon tint changed: drawn icons are drawn again in the new color.</summary>
    public void OnTintChanged()
    {
        if (DrawsItemsNow) RefreshItems();
    }

    /// <summary>The mouse came over the garden (or left it): faded and hidden things come back (or go again).</summary>
    public void SetRevealed(bool revealed)
    {
        if (_revealed == revealed) return;
        _revealed = revealed;
        ApplyLooks();
    }

    /// <summary>Fade and privacy for what this window draws itself (real icons are covered by the icon veil).</summary>
    public void ApplyLooks()
    {
        var hidden = !_revealed;
        Root.Opacity = Model.Fade == GardenFade.Garden && hidden ? 0.35 : 1;
        ItemsList.Opacity = Model.Fade == GardenFade.Icons && hidden ? IconLooks.FadedOpacity : 1;
        ItemsList.Resources["Gardens.NameOpacity"] = Model.PrivateNames && hidden ? 0.0 : 1.0;

        // A private title is blurred beyond reading (its tabs too), and sharp again on hover.
        _titleEffect ??= TitleText.Effect;
        var blur = Model.PrivateTitle && hidden;
        TitleText.Effect = blur ? new BlurEffect { Radius = 9 } : _titleEffect;
        TabStrip.Effect = blur ? new BlurEffect { Radius = 9 } : null;
        _manager.OnAppearanceChanged(this); // the backdrop fades with a whole-garden fade
    }

    // ------------------------------------------------------------ title

    private void ApplyTitle()
    {
        try { TitleText.FontFamily = Theme.FontOf(Model.TitleFont); }
        catch { TitleText.FontFamily = new FontFamily("Segoe UI"); }
        TitleText.FontSize = Math.Clamp(Model.TitleSize, 8, 40);
        TitleText.FontWeight = Model.TitleBold ? FontWeights.SemiBold : FontWeights.Normal;

        TitleLeft.Width = Model.TitleAlign == TitleAlignment.Left ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        TitleRight.Width = Model.TitleAlign == TitleAlignment.Right ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

        var icon = LoadTitleIcon(Model.TitleIcon);
        TitleIconImage.Source = icon;
        TitleIconImage.Width = TitleIconImage.Height = Math.Round(TitleText.FontSize * 1.35);
        TitleIconImage.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;

        ApplyTitleRow();
        FitTitleText();
        BuildTabStrip();
    }

    /// <summary>Title row height and whether the title shows (a hidden one shows on hover).</summary>
    private void ApplyTitleRow()
    {
        var unfolded = !Model.HideTitle || _collapsedView || _titleUnfolded;
        TitleRow.Height = new GridLength(TitleRowDip);
        TitleBar.Height = unfolded ? FullTitleDip : GripDip;
        TitleContent.Visibility = unfolded ? Visibility.Visible : Visibility.Hidden;
        var r = Math.Max(0, Model.CornerRadius - 1);
        TitleBar.CornerRadius = _collapsedView ? new CornerRadius(r) : new CornerRadius(r, r, 0, 0);
    }

    /// <summary>Keeps a long title from pushing the icon and lock glyph out (lets it end in "…").</summary>
    private void FitTitleText()
    {
        var available = TitleBar.ActualWidth - 20
                        - (TitleIconImage.Visibility == Visibility.Visible ? TitleIconImage.Width + 6 : 0)
                        - (LockGlyph.Visibility == Visibility.Visible ? 20 : 0)
                        - (NavButtons.Visibility == Visibility.Visible ? NavButtons.ActualWidth + 4 : 0)
                        - (SearchButtonHost.Visibility == Visibility.Visible ? 28 : 0);
        TitleText.MaxWidth = Math.Max(20, available);
    }

    private static ImageSource? LoadTitleIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !(File.Exists(path) || Directory.Exists(path))) return null;
        try
        {
            if (ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path);
                image.DecodePixelWidth = 64;
                image.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
                image.EndInit();
                image.Freeze();
                return image;
            }
            return ShellInfo.Icon(ShellInfo.Describe(path).IconIndex, 48);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load the title icon {path}", ex);
            return null;
        }
    }

    private void TitleBar_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!Model.HideTitle || _titleUnfolded) return;
        _titleUnfolded = true;
        ApplyTitleRow();
    }

    private void TitleBar_MouseLeave(object sender, MouseEventArgs e)
    {
        if (Root.ContextMenu?.IsOpen == true || Mouse.LeftButton == MouseButtonState.Pressed) return;
        FoldTitle();
    }

    private void FoldTitle()
    {
        if (!_titleUnfolded) return;
        _titleUnfolded = false;
        ApplyTitleRow();
    }

    /// <summary>After anything that changes where the icons start (title size, hidden title).</summary>
    private void TitleLayoutChanged()
    {
        ApplyTitle();
        if (_collapsedView) Height = VisibleHeightDip;
        _manager.OnAppearanceChanged(this);
        if (!IsPortal) _manager.RequestLayout(Model);
        _manager.RequestSave();
    }

    private void ChooseTitleIcon()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("ChooseTitleIcon"),
            Filter = $"{Loc.Get("ImageFiles")}|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif|{Loc.Get("AnyFile")}|*.*",
        };
        if (dlg.ShowDialog() != true) return;
        Model.TitleIcon = dlg.FileName;
        TitleLayoutChanged();
    }

    private void ChooseOtherFont()
    {
        var name = InputDialog.Prompt(Loc.Get("TitleFontTitle"), Loc.Get("TitleFontPrompt"), Model.TitleFont);
        if (string.IsNullOrWhiteSpace(name)) return;
        var match = Fonts.SystemFontFamilies.FirstOrDefault(f => f.Source.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            MessageBox.Show(Loc.Format("FontNotFound", name.Trim()), Loc.Get("GardensName"));
            return;
        }
        Model.TitleFont = match.Source;
        TitleLayoutChanged();
    }

    // ------------------------------------------------------------ tabs

    /// <summary>Tabs (when a garden has more than one) replace the title in the title bar.</summary>
    private void BuildTabStrip()
    {
        TabStrip.Children.Clear();
        var tabs = !IsPortal && Model.Tabs.Count > 1;
        TabStrip.Visibility = tabs ? Visibility.Visible : Visibility.Collapsed;
        TitleStack.Visibility = tabs ? Visibility.Collapsed : Visibility.Visible;
        if (!tabs) return;

        var fg = (TitleText.Foreground as SolidColorBrush)?.Color ?? Colors.White;
        var style = Model.TabStyle;
        // "Menu only" shows just the tab that's shown; a click lists them all.
        var shown = style == TabStyle.Menu ? new[] { Model.ActiveTab } : Enumerable.Range(0, Model.Tabs.Count).ToArray();
        for (var n = 0; n < shown.Length; n++)
        {
            var i = shown[n];
            var index = i;
            var active = i == Model.ActiveTab;
            // A tab with its own color shows it (stronger when it's the one shown), with text that reads on it.
            Brush background = active ? new SolidColorBrush(Color.FromArgb(0x38, fg.R, fg.G, fg.B))
                : style == TabStyle.Rounded ? new SolidColorBrush(Color.FromArgb(0x14, fg.R, fg.G, fg.B))
                : Brushes.Transparent;
            var text = TitleText.Foreground;
            var darkText = _darkText;
            if (Model.Tabs[i].Color is { } own)
            {
                var c = Theme.GardenColor(own);
                var alpha = active ? 0.95 : 0.55;
                background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B));
                darkText = Theme.UseDarkText(c, alpha, false);
                text = new SolidColorBrush(Theme.ReadableText(darkText));
            }
            var tab = new Border
            {
                Padding = style == TabStyle.Rounded ? new Thickness(10, 1, 10, 2) : new Thickness(8, 1, 8, 2),
                Margin = style switch
                {
                    TabStyle.Segmented => new Thickness(0),
                    TabStyle.Rounded => new Thickness(2, 0, 2, 0),
                    _ => new Thickness(1, 0, 1, 0),
                },
                CornerRadius = TabCorners(style, n, shown.Length),
                Background = background,
                AllowDrop = true,
                ToolTip = Loc.Get(style == TabStyle.Menu ? "TabMenuTooltip" : "TabTooltip"),
                Child = new TextBlock
                {
                    Text = GardenManager.TabName(Model, i) + (style == TabStyle.Menu ? "  ▾" : ""),
                    FontFamily = TitleText.FontFamily,
                    FontSize = Math.Max(9, TitleText.FontSize - 1),
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = text,
                    Effect = darkText ? null : new DropShadowEffect { ShadowDepth = 1, BlurRadius = 3, Opacity = 0.7 },
                },
            };
            if (style == TabStyle.Segmented)
            {
                // One bar: an outline around it, a thin line between its parts.
                tab.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, fg.R, fg.G, fg.B));
                tab.BorderThickness = new Thickness(n == 0 ? 1 : 0, 1, 1, 1);
            }
            tab.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2)
                {
                    if (_manager.Config.Shortcuts.TabDoubleClick == TabDoubleClickAction.Rename) PromptRenameTab(index);
                }
                else if (style == TabStyle.Menu)
                {
                    OpenTabList(tab);
                }
                else
                {
                    _manager.SwitchTab(Model, index);
                    // Dragged out onto the desktop it becomes a garden; onto another garden's title, a tab
                    // there. The strip holds the mouse: switching tabs has just rebuilt the tabs in it.
                    if (GetCursorPos(out _tabDragFrom) && TabStrip.CaptureMouse())
                    {
                        _tabDrag = index;
                        _tabDragMoved = false;
                    }
                }
                e.Handled = true; // a click on a tab doesn't move the garden
            };

            tab.ContextMenu = BuildTabMenu(index);
            // Desktop icons dropped on a tab move into it.
            tab.DragOver += (_, e) =>
            {
                e.Effects = PortalDrop.FilesIn(e.Data) is { } files && files.All(IsOnDesktop) ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            tab.Drop += (_, e) =>
            {
                if (PortalDrop.FilesIn(e.Data) is { } files && files.All(IsOnDesktop))
                    _manager.AddItems(Model, files, Model.Tabs[index].Id);
                e.Effects = DragDropEffects.None; // only the garden changed; the files stay where they are
                e.Handled = true;
            };
            TabStrip.Children.Add(tab);
        }
    }

    /// <summary>The theme's small corners (tabs, title buttons).</summary>
    private static double Small => Theme.Corners.Small;

    private static CornerRadius TabCorners(TabStyle style, int position, int count) => style switch
    {
        TabStyle.Rounded => new CornerRadius(10),
        // Only the bar's outer corners are round.
        TabStyle.Segmented => new CornerRadius(position == 0 ? Small : 0, position == count - 1 ? Small : 0, position == count - 1 ? Small : 0, position == 0 ? Small : 0),
        _ => new CornerRadius(Small),
    };

    /// <summary>"Menu only" tabs: the list of tabs under the one shown; picking one shows it.</summary>
    private void OpenTabList(FrameworkElement under)
    {
        var menu = new ContextMenu { PlacementTarget = under, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        for (var i = 0; i < Model.Tabs.Count; i++)
        {
            var index = i;
            Add(menu, GardenManager.TabName(Model, i), () => _manager.SwitchTab(Model, index), i == Model.ActiveTab);
        }
        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("NewTabMenu"), PromptNewTab);
        menu.IsOpen = true;
    }

    /// <summary>Dragging a tab: the tab strip has the mouse (see <see cref="BuildTabStrip"/>).</summary>
    private void SetupTabDrag()
    {
        TabStrip.MouseMove += (_, _) => OnTabDragMove();
        TabStrip.MouseLeftButtonUp += (_, e) =>
        {
            if (_tabDrag < 0) return;
            e.Handled = true;
            EndTabDrag(drop: true);
        };
        TabStrip.LostMouseCapture += (_, _) => { if (_tabDrag >= 0) EndTabDrag(drop: false); };
    }

    private void OnTabDragMove()
    {
        if (_tabDrag < 0 || !GetCursorPos(out var p)) return;
        var threshold = (int)Math.Round(8 * Scale);
        if (!_tabDragMoved && Math.Abs(p.X - _tabDragFrom.X) < threshold && Math.Abs(p.Y - _tabDragFrom.Y) < threshold) return;
        _tabDragMoved = true;
        var target = _manager.TitleBarAt(p, this);
        SetMergeTarget(target);
        var outside = GardenRectPx is { } r && (p.X < r.Left || p.X >= r.Right || p.Y < r.Top || p.Y >= r.Bottom);
        TabStrip.Cursor = target is not null || outside ? Cursors.Hand : Cursors.No;
    }

    private void EndTabDrag(bool drop)
    {
        var index = _tabDrag;
        _tabDrag = -1; // first: releasing the capture comes back here (LostMouseCapture)
        TabStrip.Cursor = null;
        var target = _mergeTarget;
        SetMergeTarget(null);
        if (TabStrip.IsMouseCaptured) TabStrip.ReleaseMouseCapture();
        if (!drop || !_tabDragMoved || index < 0 || index >= Model.Tabs.Count || Model.Tabs.Count < 2 || !GetCursorPos(out var p)) return;

        if (target is not null && _manager.TitleBarAt(p, this) == target)
        {
            // Onto another garden: a garden of its own for a moment, then a tab there.
            if (_manager.SplitTab(Model, index, p) is { } g) _manager.MergeIntoTabs(g, target.Model);
            return;
        }
        if (GardenRectPx is { } r && (p.X < r.Left || p.X >= r.Right || p.Y < r.Top || p.Y >= r.Bottom))
            _manager.SplitTab(Model, index, p);
    }

    private ContextMenu BuildTabMenu(int index)
    {
        var menu = new ContextMenu();
        Add(menu, Loc.Get("RenameTabMenu"), () => PromptRenameTab(index));
        var color = new MenuItem { Header = Loc.Get("TabColorMenu") };
        Add(color, Loc.Get("TabColorGarden"), () => _manager.SetTabColor(Model, index, null), Model.Tabs[index].Color is null);
        color.Items.Add(new Separator());
        foreach (var (key, hex) in GardenOptions.Palette)
            Add(color, Loc.Get(key), () => _manager.SetTabColor(Model, index, hex),
                string.Equals(Model.Tabs[index].Color, hex, StringComparison.OrdinalIgnoreCase));
        var tabOwn = Model.Tabs[index].Color;
        Add(color, Loc.Get("ColorPickerMore"), () =>
        {
            if (ColorPicker.Ask(tabOwn ?? ThemeSpec.Format(Theme.GardenColor(Model.Color))) is { } chosen) _manager.SetTabColor(Model, index, chosen);
        }, tabOwn is not null && !GardenOptions.Palette.Any(p => string.Equals(p.Value, tabOwn, StringComparison.OrdinalIgnoreCase)));
        menu.Items.Add(color);
        var split = new MenuItem { Header = Loc.Get("TabToGardenMenu"), IsEnabled = Model.Tabs.Count > 1 };
        split.Click += (_, _) => _manager.TabToGarden(Model, index);
        menu.Items.Add(split);
        var delete = new MenuItem { Header = Loc.Get("DeleteTabMenu"), IsEnabled = Model.Tabs.Count > 1 };
        delete.Click += (_, _) => DeleteTab(index);
        menu.Items.Add(delete);
        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("NewTabMenu"), PromptNewTab);
        return menu;
    }

    public void SetTabStyle(TabStyle style)
    {
        Model.TabStyle = style;
        BuildTabStrip();
        _manager.RequestSave();
    }

    /// <summary>The garden's tabs changed (switched, added, renamed, deleted).</summary>
    public void OnTabsChanged()
    {
        BuildTabStrip();
        TitleBar.ToolTip = TitleToolTip;
        OnMembersChanged();
    }

    private void PromptNewTab()
    {
        var name = InputDialog.Prompt(Loc.Get("NewTabTitle"), Loc.Get("TabNameLabel"), Loc.Format("TabNumber", Model.Tabs.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.AddTab(Model, name.Trim());
    }

    private void PromptRenameTab(int index)
    {
        var name = InputDialog.Prompt(Loc.Get("RenameTabTitle"), Loc.Get("TabNameLabel"), GardenManager.TabName(Model, index));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.RenameTab(Model, index, name.Trim());
    }

    private void DeleteTab(int index)
    {
        var into = GardenManager.TabName(Model, index == 0 ? 1 : index - 1);
        if (MessageBox.Show(Loc.Format("ConfirmDeleteTab", GardenManager.TabName(Model, index), into), Loc.Get("GardensName"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _manager.DeleteTab(Model, index);
    }

    // ------------------------------------------------------------ peek

    /// <summary>
    /// Above all windows (or back on the desktop). Real desktop icons can't come along, so while
    /// peeking the garden draws its icons itself.
    /// </summary>
    public void SetPeek(bool on)
    {
        if (_peeking == on) return;
        _peeking = on;
        Topmost = on;
        // Leaving "topmost" through HWND_BOTTOM also puts it back at the bottom, under every window.
        if (!on) SetWindowPos(Hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        ApplyItemsMode();
        ApplyRollState();
    }

    // ------------------------------------------------------------ reveal (search)

    /// <summary>Draws attention to an item found by search: opens the garden, selects the item, flashes the frame.</summary>
    public void Reveal(string item)
    {
        if (RollsUp && !_hoverExpanded) ExpandHover(); // stays open until the mouse has been and gone
        Flash();
        if (!DrawsItemsNow) return;
        if (IsPortal && Path.GetDirectoryName(item) is { } folder && Model.PortalPath is { } root && PortalBrowsing.IsInside(root, folder))
        {
            CloseSearch(clear: true);
            NavigateTo(folder);
        }
        _pendingSelect = item;
        SelectPending();
    }

    private void SelectPending()
    {
        if (_pendingSelect is null) return;
        var found = _items.FirstOrDefault(i => string.Equals(i.Path, _pendingSelect, StringComparison.OrdinalIgnoreCase));
        if (found is null) return; // not loaded yet: RefreshItems calls back
        _pendingSelect = null;
        ItemsList.SelectedItem = found;
        ItemsList.ScrollIntoView(found);
    }

    private void Flash()
    {
        var accent = Theme.Brush(ThemeColor.Accent);
        var blink = 0;
        _flashTimer?.Stop();
        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _flashTimer.Tick += (_, _) =>
        {
            if (++blink >= 7)
            {
                _flashTimer!.Stop();
                ApplyAppearance();
                return;
            }
            if (blink % 2 == 1) Plate.BorderBrush = accent;
            else ApplyAppearance();
        };
        Plate.BorderBrush = accent;
        _flashTimer.Start();
    }

    // ------------------------------------------------------------ lock

    private void ApplyLock()
    {
        ResizeFrame.Visibility = Model.Locked ? Visibility.Collapsed : Visibility.Visible; // locked: clicks there reach the icons
        LockGlyph.Visibility = Model.Locked ? Visibility.Visible : Visibility.Collapsed;
        FitTitleText();
    }

    private void ToggleLock()
    {
        Model.Locked = !Model.Locked;
        ApplyLock();
        // A locked garden can't grow, so it scrolls; the manager re-lays it out either way.
        _manager.OnOverflowChanged(Model);
        _manager.RequestSave();
    }

    // ------------------------------------------------------------ roll-up

    /// <summary>Docked to a screen edge with "roll up when docked" on: rolled up until the mouse is over it.</summary>
    private bool _docked;

    /// <summary>Rolled up right now: by the user, or by itself while docked.</summary>
    private bool RollsUp => Model.IsRolledUp || _docked;

    /// <summary>
    /// Checks whether the garden touches an edge of its screen's work area (where snapping puts it),
    /// for "roll up when docked". Call after it was moved, resized or placed.
    /// </summary>
    public void UpdateDocked()
    {
        var docked = Model.RollUpWhenDocked && !_closed && TouchesScreenEdge();
        if (docked == _docked) return;
        _docked = docked;
        // Just dropped at the edge with the mouse still on it: stay open until the mouse leaves.
        if (docked && IsMouseOver) _hoverExpanded = true;
        ApplyRollState();
    }

    private bool TouchesScreenEdge()
    {
        if (GardenRectPx is not { } r) return false;
        // The garden as it is when open (rolled up, only its title is there).
        r.Bottom = r.Top + (int)Math.Round((ExpandedHeight - 2 * HitFrameDip) * Scale);
        var work = _manager.Display.FromRect(r).Work;
        // Placed from its saved spot, the window (with its invisible frame) is kept on the screen,
        // so a docked garden's edge can be a frame's width from the screen's edge.
        var near = (int)Math.Round((HitFrameDip + 2) * Scale);
        return Math.Abs(r.Left - work.Left) <= near || Math.Abs(r.Right - work.Right) <= near
            || Math.Abs(r.Top - work.Top) <= near || Math.Abs(r.Bottom - work.Bottom) <= near;
    }

    private void ApplyRollState()
    {
        var collapsed = RollsUp && !_hoverExpanded && !_peeking;
        var changed = collapsed != _collapsedView;
        _collapsedView = collapsed;
        Body.Visibility = _collapsedView ? Visibility.Collapsed : Visibility.Visible;
        ApplyTitleRow();
        Height = VisibleHeightDip;

        // A standard garden's icons are parked while it's rolled up: lay them out right away rather
        // than leave them floating below the title bar until the next look at the desktop.
        if (changed && _constructed && !IsPortal) _manager.RequestLayout(Model);
    }

    public void SetRollUpWhenDocked(bool on)
    {
        Model.RollUpWhenDocked = on;
        UpdateDocked();
        _manager.RequestSave();
    }

    private void ToggleRoll()
    {
        Model.IsRolledUp = !Model.IsRolledUp;
        // While it was rolled up, Explorer may have put new icons where its icons go back to.
        if (!Model.IsRolledUp && !IsPortal) _manager.PushAsideSoon(Model);
        _hoverExpanded = false;
        ApplyRollState();
        _manager.RequestSave();
    }

    private void ExpandHover()
    {
        if (!RollsUp || _hoverExpanded) return;
        _hoverExpanded = true;
        // Peeking from the title: keep a hidden title unfolded while the mouse is on it.
        if (Model.HideTitle && TitleBar.IsMouseOver) _titleUnfolded = true;
        ApplyRollState();
    }

    private void CollapseHover()
    {
        _hoverWatch?.Stop();
        if (!_hoverExpanded) return;
        _hoverExpanded = false;
        ApplyRollState();
    }

    private DispatcherTimer? _hoverDelay;

    /// <summary>Hovering opens a rolled-up garden for a look, if the settings say so (after their delay).</summary>
    private void OnMouseEnterWindow(object sender, MouseEventArgs e)
    {
        ShowScrollbarsWhileOver();
        _returnHome?.Stop();
        _hoverOutsideTicks = 0;
        var shortcuts = _manager.Config.Shortcuts;
        if (!RollsUp || _hoverExpanded) return;
        // A garden that rolls up by itself while docked always opens on hover: that's the point of it.
        if (!shortcuts.HoverOpensRolledUp && !_docked) return;
        if (shortcuts.HoverDelayMs <= 0)
        {
            ExpandHover();
            return;
        }
        _hoverDelay ??= new DispatcherTimer();
        _hoverDelay.Stop();
        _hoverDelay.Interval = TimeSpan.FromMilliseconds(shortcuts.HoverDelayMs);
        _hoverDelay.Tick -= OnHoverDelay;
        _hoverDelay.Tick += OnHoverDelay;
        _hoverDelay.Start();
    }

    private void OnHoverDelay(object? sender, EventArgs e)
    {
        _hoverDelay?.Stop();
        if (IsMouseOver) ExpandHover();
    }

    private void OnMouseLeaveWindow(object sender, MouseEventArgs e)
    {
        _hoverDelay?.Stop();
        OnPointerLeft();
        ReturnHomeSoon();
    }

    private void OnPointerLeft()
    {
        if (Root.ContextMenu?.IsOpen == true) return;
        if (DrawsItemsNow)
        {
            CollapseHover();
            return;
        }
        // A standard garden's body is click-through, so the window "loses" the mouse as soon as it
        // moves from the title onto the icons. Watch the cursor against the garden's area instead.
        if (!_hoverExpanded) return;
        _hoverOutsideTicks = 0;
        if (_hoverWatch is null)
        {
            _hoverWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _hoverWatch.Tick += (_, _) => WatchHover();
        }
        _hoverWatch.Start();
    }

    private void WatchHover()
    {
        if (!_hoverExpanded)
        {
            _hoverWatch?.Stop();
            return;
        }
        if (GetCursorPos(out var p) && GardenRectPx is { } r && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom)
        {
            _hoverOutsideTicks = 0;
            return;
        }
        // Keep it open while an icon is being dragged out of it or one of its icons has a menu open.
        if (IsKeyDown(VK_LBUTTON) || IsKeyDown(VK_RBUTTON) || IsWindowVisible(FindWindow("#32768", null))) return;
        if (++_hoverOutsideTicks >= 2) CollapseHover();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            switch (_manager.Config.Shortcuts.TitleDoubleClick)
            {
                case TitleDoubleClickAction.RollUp: ToggleRoll(); break;
                case TitleDoubleClickAction.Rename: PromptRename(); break;
                case TitleDoubleClickAction.OpenSettings: SettingsPanel.Open(_manager, Model); break;
            }
            e.Handled = true;
            return;
        }
        // "Click opens a rolled-up garden": open it for a look, and still let the title be dragged.
        if (RollsUp && !_hoverExpanded && _manager.Config.Shortcuts.ClickOpensRolledUp)
        {
            _hoverDelay?.Stop();
            ExpandHover();
        }
        if (Model.Locked) return;
        BeginUserDrag(UserDrag.Move, 0);
        e.Handled = true;
    }

    // ------------------------------------------------------------ scrolling (standard gardens)

    /// <summary>Shows where a scrolling garden is: first row shown (fractional while animating), rows that fit, rows in total.</summary>
    public void SetScrollState(double first, int shown, int total)
    {
        var moved = Math.Abs(first - _scrollFirst) > 0.001;
        (_scrollFirst, _scrollShown, _scrollTotal) = (first, shown, total);
        ScrollTrack.Visibility = shown > 0 && total > shown ? Visibility.Visible : Visibility.Collapsed;
        UpdateScrollThumb();
        if (moved) ShowScrollbarsWhileOver(); // scrolled with the wheel over its icons: show where it is
    }

    // ------------------------------------------------------------ scrollbars that hide

    private DispatcherTimer? _scrollbarWatch;
    private bool _scrollbarsShown = true;

    /// <summary>
    /// "Scrollbars show only while the mouse is over the garden": shows them now, and hides them once
    /// the mouse is outside the garden. Watched against the garden's area, since a standard garden's
    /// body lets the mouse through to the icons.
    /// </summary>
    private void ShowScrollbarsWhileOver()
    {
        if (!_manager.Config.AutoHideScrollbars) return;
        SetScrollbarsShown(true);
        if (_scrollbarWatch is null)
        {
            _scrollbarWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _scrollbarWatch.Tick += (_, _) =>
            {
                if (_closed) { _scrollbarWatch.Stop(); return; }
                if (ScrollTrack.IsMouseCaptured || (GetCursorPos(out var p) && GardenRectPx is { } r
                    && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom)) return;
                _scrollbarWatch.Stop();
                SetScrollbarsShown(false);
            };
        }
        _scrollbarWatch.Stop();
        _scrollbarWatch.Start();
    }

    /// <summary>The setting changed, or the window is set up: shown for good, or hidden until the mouse comes.</summary>
    public void ApplyScrollbarHiding()
    {
        _scrollbarWatch?.Stop();
        var over = GetCursorPos(out var p) && GardenRectPx is { } r && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        if (_manager.Config.AutoHideScrollbars && over) ShowScrollbarsWhileOver();
        else SetScrollbarsShown(!_manager.Config.AutoHideScrollbars, animate: false);
    }

    private void SetScrollbarsShown(bool shown, bool animate = true)
    {
        if (shown == _scrollbarsShown && animate) return;
        _scrollbarsShown = shown;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(shown ? 1 : 0, TimeSpan.FromMilliseconds(animate ? (shown ? 120 : 400) : 0));
        // Faded out but still there: the track can be grabbed as soon as the mouse is over the garden.
        ScrollTrack.BeginAnimation(OpacityProperty, fade);
        foreach (var bar in ScrollBarsOf(ItemsList)) bar.BeginAnimation(OpacityProperty, fade);
    }

    private static IEnumerable<System.Windows.Controls.Primitives.ScrollBar> ScrollBarsOf(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.Primitives.ScrollBar bar) yield return bar;
            else foreach (var inner in ScrollBarsOf(child)) yield return inner;
        }
    }

    private void UpdateScrollThumb()
    {
        if (ScrollTrack.Visibility != Visibility.Visible || _scrollTotal <= 0) return;
        var track = ScrollTrack.ActualHeight;
        var thumb = Math.Min(track, Math.Max(18, track * _scrollShown / _scrollTotal));
        var max = ScrollMaxRow;
        ScrollThumb.Height = thumb;
        ScrollThumb.Margin = new Thickness(0, max > 0 ? (track - thumb) * Math.Clamp(_scrollFirst / max, 0, 1) : 0, 0, 0);
    }

    private void ScrollToPointer(MouseEventArgs e)
    {
        var track = ScrollTrack.ActualHeight;
        var thumb = ScrollThumb.ActualHeight;
        if (track <= thumb) return;
        var fraction = Math.Clamp((e.GetPosition(ScrollTrack).Y - thumb / 2) / (track - thumb), 0, 1);
        _manager.ScrollTo(Model, (int)Math.Round(fraction * ScrollMaxRow), animate: false);
    }

    private void ScrollTrack_MouseDown(object sender, MouseButtonEventArgs e)
    {
        ScrollTrack.CaptureMouse();
        ScrollToPointer(e);
        e.Handled = true;
    }

    private void ScrollTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (ScrollTrack.IsMouseCaptured) ScrollToPointer(e);
    }

    private void ScrollTrack_MouseUp(object sender, MouseButtonEventArgs e) => ScrollTrack.ReleaseMouseCapture();

    private int _sizeWheel;

    /// <summary>
    /// Ctrl + wheel changes the icon size, as on the desktop: a garden that draws its icons changes
    /// its own (icon view), one that holds real desktop icons changes the desktop's.
    /// </summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            base.OnPreviewMouseWheel(e);
            return;
        }
        e.Handled = true;
        if (!DrawsItemsNow)
        {
            _manager.DesktopSizeWheel(e.Delta);
            return;
        }
        if (CurrentView.View != PortalView.Icons) return;
        _sizeWheel += e.Delta;
        var notches = _sizeWheel / 120; // touchpads send small steps
        if (notches == 0) return;
        _sizeWheel -= notches * 120;
        var sizes = GardenOptions.IconSizes.Select(s => s.Value).ToArray();
        var current = CurrentView.IconSize;
        var index = Array.IndexOf(sizes, sizes.OrderBy(s => Math.Abs(s - current)).First());
        var next = sizes[Math.Clamp(index + Math.Sign(notches), 0, sizes.Length - 1)];
        if (next != current) SetFolderView(iconSize: next);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Over the title or the scrollbar; over the icons, the mouse hook passes the wheel on.
        if (!DrawsItemsNow && Model.EffectiveOverflow == GardenOverflow.Scroll)
        {
            _manager.ScrollWheel(Model.Id, e.Delta);
            e.Handled = true;
        }
        base.OnMouseWheel(e);
    }

    // ------------------------------------------------------------ portal views

    /// <summary>Sets up the portal's list for icons, list or details, at the chosen sizes.</summary>
    private void ApplyPortalView()
    {
        if (!DrawsItemsNow) return;
        // The view's new template brings new scrollbars: hide them too, once they're made.
        Dispatcher.BeginInvoke(ApplyScrollbarHiding, DispatcherPriority.Loaded);
        const string ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

        // Item background on hover/selection: shared by every view.
        const string triggers = """
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='{DynamicResource Gardens.ItemHover}' /></Trigger>
              <Trigger Property='IsSelected' Value='True'><Setter TargetName='Bd' Property='Background' Value='{DynamicResource Gardens.ItemSelected}' /></Trigger>
            </ControlTemplate.Triggers>
            """;

        static T Parse<T>(string xaml) => (T)XamlReader.Parse(xaml);

        var (shownView, shownIconSize, shownColumns) = CurrentView;
        if (shownView == PortalView.Details)
        {
            ItemsList.ItemContainerStyle = Parse<Style>($$"""
                <Style {{ns}} TargetType='ListViewItem'>
                  <Setter Property='Template'><Setter.Value>
                    <ControlTemplate TargetType='ListViewItem'>
                      <Border x:Name='Bd' Background='Transparent' CornerRadius='3' Padding='0,1'>
                        <GridViewRowPresenter />
                      </Border>
                      {{triggers}}
                    </ControlTemplate>
                  </Setter.Value></Setter>
                </Style>
                """);
            var headerStyle = Parse<Style>($$$"""
                <Style {{{ns}}} TargetType='GridViewColumnHeader'>
                  <Setter Property='Template'><Setter.Value>
                    <ControlTemplate TargetType='GridViewColumnHeader'>
                      <Border Background='Transparent' Padding='6,2'>
                        <TextBlock Text='{TemplateBinding Content}' Opacity='0.7' FontSize='11'
                                   Foreground='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ListView}}' />
                      </Border>
                    </ControlTemplate>
                  </Setter.Value></Setter>
                </Style>
                """);
            var grid = new GridView { ColumnHeaderContainerStyle = headerStyle, AllowsColumnReorder = false };
            double ColumnWidth(int index, double fallback) =>
                shownColumns is { } saved && index < saved.Count && saved[index] is > 20 and < 2000 ? saved[index] : fallback;
            grid.Columns.Add(new GridViewColumn
            {
                Header = Loc.Get("ColumnName"),
                Width = ColumnWidth(0, 200),
                CellTemplate = Parse<DataTemplate>($$"""
                    <DataTemplate {{ns}}>
                      <Border Background='{Binding LabelBrush}' CornerRadius='3' Padding='2,0'>
                        <StackPanel Orientation='Horizontal' ToolTip='{Binding Path}'>
                          <Image Source='{Binding Icon}' Width='16' Height='16' Margin='0,0,6,0' RenderOptions.BitmapScalingMode='HighQuality' />
                          <TextBlock Text='{Binding DisplayName}' TextTrimming='CharacterEllipsis' Opacity='{DynamicResource Gardens.NameOpacity}' />
                        </StackPanel>
                      </Border>
                    </DataTemplate>
                    """),
            });
            var column = 1;
            foreach (var (header, binding, columnWidth) in new[] { ("ColumnModified", "Modified", 130.0), ("ColumnType", "TypeName", 120.0), ("ColumnSize", "Size", 70.0) })
            {
                grid.Columns.Add(new GridViewColumn
                {
                    Header = Loc.Get(header),
                    Width = ColumnWidth(column++, columnWidth),
                    CellTemplate = Parse<DataTemplate>($$"""
                        <DataTemplate {{ns}}><TextBlock Text='{Binding {{binding}}}' Opacity='0.85' TextTrimming='CharacterEllipsis' /></DataTemplate>
                        """),
                });
            }
            // Column widths the user drags are remembered for this folder.
            foreach (var c in grid.Columns)
                ((System.ComponentModel.INotifyPropertyChanged)c).PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(GridViewColumn.Width)) OnColumnsResized(grid);
                };
            ItemsList.View = grid;
            ScrollViewer.SetHorizontalScrollBarVisibility(ItemsList, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(ItemsList, true);
            return;
        }

        ItemsList.View = null;
        ItemsList.ItemContainerStyle = Parse<Style>($$"""
            <Style {{ns}} TargetType='ListViewItem'>
              <Setter Property='Template'><Setter.Value>
                <ControlTemplate TargetType='ListViewItem'>
                  <Border x:Name='Bd' Background='Transparent' CornerRadius='4' Padding='2' Margin='1'>
                    <ContentPresenter />
                  </Border>
                  {{triggers}}
                </ControlTemplate>
              </Setter.Value></Setter>
            </Style>
            """);

        if (shownView == PortalView.List)
        {
            ItemsList.ItemsPanel = Parse<ItemsPanelTemplate>($"<ItemsPanelTemplate {ns}><VirtualizingStackPanel /></ItemsPanelTemplate>");
            ItemsList.ItemTemplate = Parse<DataTemplate>($$"""
                <DataTemplate {{ns}}>
                  <Border Background='{Binding LabelBrush}' CornerRadius='3'>
                    <StackPanel Orientation='Horizontal' ToolTip='{Binding Path}' Margin='2,0'>
                      <Image Source='{Binding Icon}' Width='20' Height='20' Margin='0,0,8,0' RenderOptions.BitmapScalingMode='HighQuality' />
                      <TextBlock Text='{Binding DisplayName}' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'
                                 Effect='{DynamicResource Gardens.ItemTextEffect}' Opacity='{DynamicResource Gardens.NameOpacity}' />
                    </StackPanel>
                  </Border>
                </DataTemplate>
                """);
            ScrollViewer.SetHorizontalScrollBarVisibility(ItemsList, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(ItemsList, true);
            return;
        }

        // Icons.
        var size = shownIconSize is 32 or 48 or 64 or 96 ? shownIconSize : 48;
        var lines = Math.Clamp(Model.LabelLines, 1, 3);
        var width = Math.Max(size + 28, 76);
        var label = Model.ShowLabels
            ? $$"""
              <TextBlock Text='{Binding DisplayName}' FontSize='12' TextAlignment='Center' TextWrapping='Wrap'
                         TextTrimming='CharacterEllipsis' MaxHeight='{{lines * 16 + 2}}'
                         Effect='{DynamicResource Gardens.ItemTextEffect}' Opacity='{DynamicResource Gardens.NameOpacity}' />
              """
            : "";
        ItemsList.ItemsPanel = Parse<ItemsPanelTemplate>($"<ItemsPanelTemplate {ns}><WrapPanel /></ItemsPanelTemplate>");
        ItemsList.ItemTemplate = Parse<DataTemplate>($$"""
            <DataTemplate {{ns}}>
              <Border Background='{Binding LabelBrush}' CornerRadius='5'>
                <StackPanel Width='{{width}}' ToolTip='{Binding Path}'>
                  <Image Source='{Binding Icon}' Width='{{size}}' Height='{{size}}' Margin='0,2,0,2' RenderOptions.BitmapScalingMode='HighQuality' />
                  {{label}}
                </StackPanel>
              </Border>
            </DataTemplate>
            """);
        ScrollViewer.SetHorizontalScrollBarVisibility(ItemsList, ScrollBarVisibility.Disabled);
        // Pixel scrolling for the icon grid (a WrapPanel doesn't virtualize anyway).
        ScrollViewer.SetCanContentScroll(ItemsList, false);
    }

    private int PortalIconPixels => CurrentView switch
    {
        { View: PortalView.Details } => 16,
        { View: PortalView.List } => 32,
        var v => v.IconSize,
    };

    private void SetPortalView(Action change)
    {
        var before = PortalIconPixels;
        change();
        ApplyPortalView();
        if (PortalIconPixels != before) RefreshItems(); // other icon resolution
        _manager.RequestSave();
    }

    // ------------------------------------------------------------ browsing inside a portal

    /// <summary>The folder a portal shows right now (its own, or a subfolder opened inside it).</summary>
    private string? CurrentFolder => _folder ?? Model.PortalPath;

    private bool BrowsesInPlace => IsPortal && Model.BrowseInPlace && !string.IsNullOrEmpty(Model.PortalPath);

    /// <summary>How the items are shown right now: per folder for portals, the garden's settings otherwise.</summary>
    private (PortalView View, int IconSize, List<double>? Columns) CurrentView =>
        IsPortal && CurrentFolder is { } folder ? PortalBrowsing.ViewFor(Model, folder) : (Model.View, Model.IconSize, Model.ColumnWidths);

    /// <summary>The title shown: where a portal is ("Portal › … › Folder"), or the garden's title.</summary>
    private string TitleNow =>
        IsPortal && _folder is { } folder && Model.PortalPath is { } root ? PortalBrowsing.Breadcrumb(root, folder, Model.Title) : Model.Title;

    private string? TitleToolTip => IsPortal ? CurrentFolder : Model.Tabs.Count > 1 ? Model.Title : null;

    private string _emptyText = "";

    private void SetupPortalBrowsing()
    {
        CollectionViewSource.GetDefaultView(_items).Filter = o => o is GardenItemView i && PortalBrowsing.Matches(i.DisplayName, _filter);
        if (!IsPortal) return;

        _backButton = GlyphButton("\uE72B", Loc.Get("PortalBack"), GoBack);
        _upButton = GlyphButton("\uE74A", Loc.Get("PortalUp"), GoUp);
        NavButtons.Children.Add(_backButton);
        NavButtons.Children.Add(_upButton);
        _searchButton = GlyphButton("\uE721", Loc.Get("PortalSearchTip"), () =>
        {
            if (SearchBox.Visibility == Visibility.Visible) CloseSearch(clear: true);
            else OpenSearch();
        });
        _searchGlyph = (TextBlock)_searchButton.Child;
        SearchButtonHost.Children.Add(_searchButton);

        SearchBox.TextChanged += (_, _) =>
        {
            _filter = SearchBox.Text;
            CollectionViewSource.GetDefaultView(_items).Refresh();
            UpdateEmptyHint();
        };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseSearch(clear: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                // Opens the first match (a folder opens right in the portal).
                if (CollectionViewSource.GetDefaultView(_items).Cast<GardenItemView>().FirstOrDefault() is { } first)
                {
                    CloseSearch(clear: true);
                    OpenItem(first.Path);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Down && ItemsList.Items.Count > 0)
            {
                ItemsList.SelectedIndex = 0;
                (ItemsList.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.Focus();
                e.Handled = true;
            }
        };
        // Clicking back into the box after the keyboard went elsewhere takes it again.
        SearchBox.PreviewMouseLeftButtonDown += (_, _) => { if (!SearchBox.IsKeyboardFocusWithin) TakeKeyboard(true); };
        Deactivated += (_, _) =>
        {
            TakeKeyboard(false);
            if (string.IsNullOrEmpty(SearchBox.Text)) CloseSearch(clear: true);
        };
        // The mouse's Back button goes back.
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.XButton1 || _history.Count == 0) return;
            GoBack();
            e.Handled = true;
        };
        UpdatePortalChrome();
    }

    /// <summary>A small icon button for the title bar, in the title's color.</summary>
    private Border GlyphButton(string glyph, string tip, Action click)
    {
        var text = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TextBlock.Foreground)) { Source = TitleText });
        var button = new Border
        {
            Width = 22,
            Height = 20,
            Margin = new Thickness(1, 0, 1, 0),
            CornerRadius = new CornerRadius(Small),
            Background = Brushes.Transparent,
            ToolTip = tip,
            Child = text,
        };
        button.MouseEnter += (_, _) =>
        {
            var c = (TitleText.Foreground as SolidColorBrush)?.Color ?? Colors.White;
            button.Background = new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B));
        };
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        button.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // a click on a button doesn't move the garden
            if (button.IsEnabled && e.ClickCount == 1) click();
        };
        return button;
    }

    /// <summary>Back/Up buttons, search button and title for where the portal is now.</summary>
    private void UpdatePortalChrome()
    {
        if (!IsPortal || _backButton is null || _upButton is null) return;
        var browsing = BrowsesInPlace && (_folder is not null || _history.Count > 0);
        NavButtons.Visibility = browsing ? Visibility.Visible : Visibility.Collapsed;
        _backButton.IsEnabled = _history.Count > 0;
        _backButton.Opacity = _backButton.IsEnabled ? 1 : 0.35;
        _upButton.IsEnabled = _folder is not null;
        _upButton.Opacity = _upButton.IsEnabled ? 1 : 0.35;
        SearchButtonHost.Visibility = DrawsItemsNow ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Text = TitleNow;
        TitleBar.ToolTip = TitleToolTip;
        Dispatcher.BeginInvoke(FitTitleText, DispatcherPriority.Loaded); // after the buttons are measured
    }

    /// <summary>Shows <paramref name="folder"/> (null: the portal's own folder) in the portal.</summary>
    /// <param name="remember">Put the folder being left on the Back list.</param>
    private void NavigateTo(string? folder, bool remember = true)
    {
        if (!IsPortal || Model.PortalPath is not { } root) return;
        if (folder is not null && (PortalBrowsing.IsRoot(root, folder) || !PortalBrowsing.IsInside(root, folder))) folder = null;
        if (string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase)) return;
        if (remember)
        {
            _history.Push(_folder);
            while (_history.Count > 50) TrimHistory();
        }
        _folder = folder;
        CloseSearch(clear: true); // another folder starts with everything showing
        ItemsList.SelectedItems.Clear();
        ApplyPortalView();
        RefreshItems();
        SetupPortalWatcher();
        UpdatePortalChrome();
    }

    /// <summary>Drops the oldest Back entry.</summary>
    private void TrimHistory()
    {
        var kept = _history.Reverse().Skip(1).ToList();
        _history.Clear();
        foreach (var f in kept) _history.Push(f);
    }

    private void GoBack()
    {
        if (_history.Count > 0) NavigateTo(_history.Pop(), remember: false);
    }

    private void GoUp()
    {
        if (_folder is { } f && Model.PortalPath is { } root) NavigateTo(PortalBrowsing.Parent(root, f));
    }

    /// <summary>Back to the portal's own folder, forgetting the way there.</summary>
    private void GoHome()
    {
        _history.Clear();
        if (_folder is null) UpdatePortalChrome();
        else NavigateTo(null, remember: false);
    }

    /// <summary>The closest folder above <paramref name="folder"/> that's still there (null: the portal's own).</summary>
    private string? ClosestExisting(string folder)
    {
        if (Model.PortalPath is not { } root) return null;
        for (var f = PortalBrowsing.Parent(root, folder); f is not null; f = PortalBrowsing.Parent(root, f))
            if (Directory.Exists(f)) return f;
        return null;
    }

    private void SetBrowseInPlace(bool on)
    {
        Model.BrowseInPlace = on;
        if (!on) GoHome();
        UpdatePortalChrome();
        _manager.RequestSave();
    }

    /// <summary>"Go back to the portal's folder when the mouse leaves": a moment after it has left.</summary>
    private void ReturnHomeSoon()
    {
        if (!IsPortal || !Model.ReturnHomeOnLeave || (_folder is null && _history.Count == 0)) return;
        if (_returnHome is null)
        {
            _returnHome = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _returnHome.Tick += (_, _) =>
            {
                _returnHome.Stop();
                if (_closed || IsMouseOver || Root.ContextMenu?.IsOpen == true || SearchBox.IsKeyboardFocusWithin) return;
                GoHome();
            };
        }
        _returnHome.Stop();
        _returnHome.Start();
    }

    /// <summary>The view chosen in the menu, for the folder shown (portals remember it per folder).</summary>
    private void SetFolderView(PortalView? view = null, int? iconSize = null)
    {
        var before = PortalIconPixels;
        var (v, size, columns) = CurrentView;
        if (IsPortal && CurrentFolder is { } folder)
        {
            PortalBrowsing.Remember(Model, folder, view ?? v, iconSize ?? size, columns);
        }
        else
        {
            if (view is { } newView) Model.View = newView;
            if (iconSize is { } newSize) Model.IconSize = newSize;
        }
        ApplyPortalView();
        if (PortalIconPixels != before) RefreshItems(); // other icon resolution
        _manager.RequestSave();
    }

    /// <summary>The user resized a details column: remember the widths (once they stop dragging).</summary>
    private void OnColumnsResized(GridView grid)
    {
        if (_columnsChanged is null)
        {
            _columnsChanged = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _columnsChanged.Tick += (_, _) =>
            {
                _columnsChanged.Stop();
                if (ItemsList.View is not GridView shown) return;
                var widths = shown.Columns.Select(c => Math.Round(c.Width)).ToList();
                var (v, size, _) = CurrentView;
                if (IsPortal && CurrentFolder is { } folder) PortalBrowsing.Remember(Model, folder, v, size, widths);
                else Model.ColumnWidths = widths;
                _manager.RequestSave();
            };
        }
        _columnsChanged.Stop();
        _columnsChanged.Start();
    }

    // ------------------------------------------------------------ live search

    private void OpenSearch()
    {
        if (!IsPortal) return;
        if (RollsUp && !_hoverExpanded) ExpandHover();
        // In the title's colors, on a light or dark wash that reads on the garden.
        var fg = (TitleText.Foreground as SolidColorBrush)?.Color ?? Colors.White;
        SearchBox.Foreground = new SolidColorBrush(fg);
        SearchBox.CaretBrush = SearchBox.Foreground;
        SearchBox.Background = new SolidColorBrush(_darkText ? Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x50, 0, 0, 0));
        SearchBox.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, fg.R, fg.G, fg.B));
        SearchBox.FontSize = Math.Max(11, TitleText.FontSize - 1);
        SearchBox.Visibility = Visibility.Visible;
        TitleStack.Visibility = Visibility.Hidden;
        if (_searchGlyph is not null) _searchGlyph.Text = "\uE711"; // close
        TakeKeyboard(true);
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        SearchBox.SelectAll();
    }

    private void CloseSearch(bool clear)
    {
        if (!IsPortal) return;
        if (clear && SearchBox.Text.Length > 0) SearchBox.Text = ""; // refreshes the filter
        SearchBox.Visibility = Visibility.Collapsed;
        TitleStack.Visibility = Visibility.Visible;
        if (_searchGlyph is not null) _searchGlyph.Text = "\uE721";
        TakeKeyboard(false);
    }

    /// <summary>
    /// Gardens never take the keyboard (clicking one doesn't take it from your apps). The search box
    /// needs it, so the portal accepts it while the box is in use, and gives it up afterwards.
    /// </summary>
    private void TakeKeyboard(bool on)
    {
        if (_closed) return;
        var hwnd = Hwnd;
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        var wanted = on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE;
        if (wanted != ex) SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(wanted));
        if (on)
        {
            var before = GetForegroundWindow();
            if (before != hwnd) _keyboardFrom = before;
            SetForegroundWindow(hwnd);
            Activate();
        }
        else if (GetForegroundWindow() == hwnd && _keyboardFrom != IntPtr.Zero && IsWindow(_keyboardFrom))
        {
            // Done searching (Esc, Enter, closed): the app that had the keyboard gets it back. If
            // the user went to another app meanwhile, that one keeps it.
            SetForegroundWindow(_keyboardFrom);
            _keyboardFrom = IntPtr.Zero;
        }
    }

    /// <summary>The window that had the keyboard before the search box took it.</summary>
    private IntPtr _keyboardFrom;

    private void UpdateEmptyHint()
    {
        if (!DrawsItemsNow) return;
        var shown = CollectionViewSource.GetDefaultView(_items).Cast<object>().Any();
        EmptyHint.Text = _items.Count > 0 && !shown ? Loc.Get("PortalNoMatches") : _emptyText;
        EmptyHint.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
    }

    // ------------------------------------------------------------ portal items

    /// <summary>
    /// Re-reads the portal's folder. Listing it and asking the shell for names, types and icons can
    /// be slow (big or network folders), so that runs on a worker thread; only the result is applied here.
    /// </summary>
    public void RefreshItems()
    {
        if (!DrawsItemsNow) return;
        var version = ++_refreshVersion;
        var path = CurrentFolder;
        var iconSize = PortalIconPixels;
        var culture = Loc.Culture;
        var drawn = ShowsMembers;
        var members = Model.Items.ToList();
        var thumbnails = ThumbnailsNow;
        var scale = Scale;
        _shownThumbnails = thumbnails;
        _shownIconPixels = iconSize;
        _shownMembers = MembersSignature;

        Task.Run(() =>
        {
            var (exists, entries) = Read();
            // The icons are made here too: shown, they're only taken from the cache.
            foreach (var e in entries) ShellInfo.Icon(e.IconIndex, iconSize, scale);
            return (exists, entries);

            (bool, List<Entry>) Read()
            {
                if (drawn)
                {
                    // A drawn standard garden shows its members, in the garden's order.
                    var present = members.Select(DescribeMember).OfType<Entry>().ToList();
                    return (true, present);
                }
                var found = !string.IsNullOrEmpty(path) && Directory.Exists(path);
                return (found, found ? EnumeratePortal(path!).Select(i => Describe(i, culture)).ToList() : new());
            }

            Entry? DescribeMember(string name)
            {
                if (name.StartsWith("::", StringComparison.Ordinal))
                {
                    var (n, type, icon) = ShellInfo.Describe("shell:" + name);
                    return new Entry(name, n, type, "", "", icon);
                }
                if (File.Exists(name)) return Describe(new FileInfo(name), culture);
                if (Directory.Exists(name)) return Describe(new DirectoryInfo(name), culture);
                return null; // not on the desktop (any more)
            }
        }).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (version != _refreshVersion || t.IsFaulted) return; // a newer refresh is on its way
            var (exists, entries) = t.Result;
            if (!exists && !drawn && _folder is not null)
            {
                // The subfolder shown is gone (deleted, renamed): go to the closest folder still there.
                NavigateTo(ClosestExisting(_folder), remember: false);
                return;
            }

            _items.Clear();
            foreach (var e in entries)
            {
                _items.Add(new GardenItemView
                {
                    Path = e.Path,
                    DisplayName = e.Name,
                    TypeName = e.Type,
                    Modified = e.Modified,
                    Size = e.Size,
                    Icon = _manager.Looks.Tinted(ShellInfo.Icon(e.IconIndex, iconSize, Scale), inGarden: true),
                    LabelBrush = LabelBrushFor(e.Path),
                });
            }

            if (thumbnails) LoadThumbnails(version, iconSize);
            SelectPending();
            _emptyText = drawn ? Loc.Get("EmptyGarden")
                : exists ? Loc.Get("EmptyFolder")
                : Loc.Format("FolderNotFound", path ?? "");
            UpdateEmptyHint();
        }));
    }

    /// <summary>One item as shown in a garden that draws its items (worked out on a worker thread).</summary>
    private sealed record Entry(string Path, string Name, string Type, string Modified, string Size, int IconIndex);

    private static Entry Describe(FileSystemInfo info, System.Globalization.CultureInfo culture)
    {
        var (name, type, icon) = ShellInfo.Describe(info.FullName);
        var size = info is FileInfo f ? FileNames.FormatSize(f.Length, culture) : "";
        return new Entry(info.FullName, name, type, info.LastWriteTime.ToString("g", culture), size, icon);
    }

    private static List<FileSystemInfo> EnumeratePortal(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderBy(i => i is FileInfo)              // folders first
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(PortalBrowsing.MaxItems)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error($"Reading portal {folder} failed", ex);
            return new();
        }
    }

    /// <summary>
    /// Watches the portal's folder. If the folder isn't there (yet), or the watcher fails (the folder
    /// was deleted, a network drive dropped), a slow timer checks for it and starts watching again.
    /// </summary>
    private void SetupPortalWatcher()
    {
        if (!IsPortal || _closed) return;

        if (_portalRefresh is null)
        {
            _portalRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _portalRefresh.Tick += (_, _) =>
            {
                _portalRefresh.Stop();
                RefreshItems();
            };
        }

        DisposePortalWatcher();
        if (!Directory.Exists(CurrentFolder))
        {
            RetryPortalWatcherLater();
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(CurrentFolder!)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes
                               | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            void Bump() => Dispatcher.InvokeAsync(() =>
            {
                if (_closed) return;
                _portalRefresh.Stop();
                _portalRefresh.Start();
            });
            watcher.Created += (_, _) => Bump();
            watcher.Deleted += (_, _) => Bump();
            watcher.Changed += (_, _) => Bump();
            watcher.Renamed += (_, _) => Bump();
            watcher.Error += (_, e) =>
            {
                Log.Error($"Watching portal {CurrentFolder} failed", e.GetException());
                Dispatcher.InvokeAsync(() =>
                {
                    if (_closed) return;
                    RefreshItems();
                    SetupPortalWatcher(); // start over (or wait for the folder to come back)
                });
            };
            watcher.EnableRaisingEvents = true;
            _portalWatcher = watcher;
        }
        catch (Exception ex)
        {
            Log.Error($"Watching portal {CurrentFolder} failed", ex);
            RetryPortalWatcherLater();
        }
    }

    private DispatcherTimer? _portalRetry;

    private void RetryPortalWatcherLater()
    {
        if (_portalRetry is null)
        {
            _portalRetry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _portalRetry.Tick += (_, _) =>
            {
                if (_closed) { _portalRetry.Stop(); return; }
                if (!Directory.Exists(CurrentFolder)) return;
                _portalRetry.Stop();
                RefreshItems();
                SetupPortalWatcher();
            };
        }
        _portalRetry.Start();
    }

    private void DisposePortalWatcher()
    {
        _portalWatcher?.Dispose();
        _portalWatcher = null;
        if (_closed) _portalRetry?.Stop();
    }

    // ------------------------------------------------------------ dropping files

    private void SetupDrop()
    {
        Root.DragEnter += OnDragOver;
        Root.DragOver += OnDragOver;
        Root.DragLeave += (_, _) => SetDropHighlight(false);
        Root.Drop += OnDrop;
    }

    /// <summary>A folder in the portal under the mouse takes the drop; anywhere else, the portal's folder does.</summary>
    private string? DropTarget(DragEventArgs e) =>
        ItemAt(e.OriginalSource) is { } item && Directory.Exists(item.Path) ? item.Path : CurrentFolder;

    private static bool IsOnDesktop(string path) =>
        path.StartsWith("::", StringComparison.Ordinal) ||
        string.Equals(Path.GetDirectoryName(path), DesktopPaths.UserDesktop, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetDirectoryName(path), DesktopPaths.PublicDesktop, StringComparison.OrdinalIgnoreCase);

    private DragDropEffects DropEffect(DragEventArgs e, out string[]? files, out string? target)
    {
        files = PortalDrop.FilesIn(e.Data);
        target = null;
        if (files is null) return DragDropEffects.None;

        if (ShowsMembers)
        {
            // Desktop icons just join the garden; other files are moved/copied onto the desktop first.
            if (files.All(IsOnDesktop))
                return files.All(f => Model.Items.Contains(f, StringComparer.OrdinalIgnoreCase)) ? DragDropEffects.None : DragDropEffects.Move;
            target = DesktopPaths.UserDesktop;
            return PortalDrop.Choose(files.Where(f => !IsOnDesktop(f)).ToArray(), target, ForceCopy, ForceMove, e.AllowedEffects);
        }

        target = DropTarget(e);
        return target is null ? DragDropEffects.None : PortalDrop.Choose(files, target, ForceCopy, ForceMove, e.AllowedEffects);
    }

    private bool ForceCopy => Gestures.HeldAll(_manager.Config.Shortcuts.DropCopyModifiers);

    private bool ForceMove => Gestures.HeldAll(_manager.Config.Shortcuts.DropMoveModifiers);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DrawsItemsNow ? DropEffect(e, out _, out _) : DragDropEffects.None;
        SetDropHighlight(e.Effects != DragDropEffects.None);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        SetDropHighlight(false);
        if (!DrawsItemsNow) return;
        var effect = DropEffect(e, out var files, out var target);
        if (effect != DragDropEffects.None)
        {
            if (ShowsMembers)
            {
                var onDesktop = files!.Where(IsOnDesktop).ToList();
                var others = files!.Where(f => !IsOnDesktop(f)).ToArray();
                if (others.Length > 0) PortalDrop.Run(others, target!, effect);
                // Files arriving on the desktop join as soon as they appear there.
                _manager.AddItems(Model, onDesktop.Concat(others.Select(f => Path.Combine(DesktopPaths.UserDesktop, Path.GetFileName(f)))));
            }
            else
            {
                PortalDrop.Run(files!, target!, effect);
            }
        }
        // After a move we did the work ourselves (and desktop icons only changed garden); reporting
        // "move" could make the source delete or move the originals on its own, so report nothing.
        e.Effects = effect == DragDropEffects.Move ? DragDropEffects.None : effect;
        e.Handled = true;
    }

    /// <summary>
    /// Shows that a drop would be accepted. Called for every DragOver, so it only touches the border,
    /// and only when the state actually changes.
    /// </summary>
    private void SetDropHighlight(bool on)
    {
        if (on == _dropHighlighted) return;
        _dropHighlighted = on;
        Plate.BorderBrush = on
            ? new SolidColorBrush(_darkText ? Color.FromArgb(0xC0, 0, 0, 0) : Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF))
            : RestingOutline();
    }

    private static GardenItemView? ItemAt(object source)
    {
        var d = source as DependencyObject;
        while (d is not null and not ListBoxItem)
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (d as ListBoxItem)?.DataContext as GardenItemView;
    }

    private List<string> SelectedPaths() =>
        ItemsList.SelectedItems.Cast<GardenItemView>().Select(i => i.Path).ToList();

    private static void Open(string path)
    {
        // Virtual desktop items (Recycle Bin, This PC…) open through the shell namespace.
        if (path.StartsWith("::", StringComparison.Ordinal)) path = "shell:" + path;
        try { Launch.Open(path); }
        catch (Exception ex) { MessageBox.Show(Loc.Format("CouldNotOpen", path, ex.Message), Loc.Get("GardensName")); }
    }

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is { } item) OpenItem(item.Path);
    }

    /// <summary>Opens an item: a folder in a portal that browses in place opens right there.</summary>
    private void OpenItem(string path)
    {
        _manager.CountOpen(path);
        if (BrowsesInPlace && Directory.Exists(path)) NavigateTo(path);
        else Open(path);
    }

    private void Items_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var item = ItemAt(e.OriginalSource);
        _dragStart = item is not null ? e.GetPosition(this) : null;
        if (item is not null) _manager.OnGardenItemClicked(this);
    }

    /// <summary>
    /// For a magic look: the items shown (in order, as filtered by the portal's search) and which
    /// one is selected. Null when nothing is selected.
    /// </summary>
    public (IReadOnlyList<string> Paths, int Index)? MagicLookItems()
    {
        if (!DrawsItemsNow || ItemsList.SelectedItem is not GardenItemView selected) return null;
        var shown = CollectionViewSource.GetDefaultView(_items).Cast<GardenItemView>().ToList();
        var index = shown.IndexOf(selected);
        return index < 0 ? null : (shown.Select(i => i.Path).ToList(), index);
    }

    /// <summary>The middle of the garden on screen (where a magic look opens).</summary>
    public POINT CenterPx => GardenRectPx is { } r ? new POINT((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2) : default;

    /// <summary>
    /// When the garden itself has the keyboard (a portal after a click), the magic look key works here;
    /// the keyboard hook covers the desktop. Not while typing in the portal's search box.
    /// </summary>
    private void OnMagicLookKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || ItemsList.SelectedItem is not GardenItemView item) return;
        if (!Gestures.Matches(Huma.Core.MagicLook.Settings.Key, e)) return;
        e.Handled = true;
        MagicLook(item);
    }

    private void MagicLook(GardenItemView item)
    {
        ItemsList.SelectedItem = item;
        _manager.OnGardenItemClicked(this);
        _manager.MagicLookAtSelection();
    }

    private void Items_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _dragStart.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragStart = null;
        var paths = SelectedPaths();
        if (paths.Count == 0) return;
        var files = paths.Where(p => !p.StartsWith("::", StringComparison.Ordinal)).ToArray();
        try
        {
            if (files.Length > 0)
                DragDrop.DoDragDrop(ItemsList, new DataObject(DataFormats.FileDrop, files),
                    DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex)
        {
            Log.Error("Drag failed", ex);
        }

        // Icons of a drawn garden dragged onto the desktop leave the garden and appear where they
        // were dropped. (Dropped on another garden, that garden has already taken them.)
        if (IsDrawnStandard && GetCursorPos(out var at) && (DesktopShell.IsDesktopAt(at) || _manager.IsLooseLayer(WindowFromPoint(at))))
        {
            var stillHere = paths.Where(p => Model.Items.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
            if (stillHere.Count > 0) _manager.ReleaseItems(Model, stillHere, at);
        }
    }

    // ------------------------------------------------------------ context menu

    private void Root_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = Root.ContextMenu!;
        menu.Items.Clear();
        if (e.OriginalSource is DependencyObject source && IsInside(source, TabStrip)) return;

        if (IsWidgets && WidgetAt(e.OriginalSource) is { } widget)
        {
            FillWidgetMenu(menu, widget);
            return;
        }

        if (ItemAt(e.OriginalSource) is { } item)
        {
            if (!ItemsList.SelectedItems.Contains(item)) ItemsList.SelectedItem = item;
            var selected = SelectedPaths();
            if (ShowsMembers)
            {
                // The real Windows menu for the icons (Open with, Send to, shell extensions…).
                e.Handled = true;
                GetCursorPos(out var at);
                var extras = new List<ShellContextMenu.Extra>
                {
                    new(Loc.Get("MagicLookTitle"), () => MagicLook(item)),
                    new(Loc.Get("RemoveFromGarden"), () => _manager.ReleaseItems(Model, selected, null)),
                    new(Loc.Get("RuleFromItemMenu"), () => RuleFromItemDialog.Show(_manager, item.Path, Model)),
                    LabelExtra(selected),
                };
                _shellMenu = new ShellContextMenu();
                bool shown;
                try { shown = _shellMenu.Show(Hwnd, selected, at, RenameMember, extras, Gestures.HeldAll(_manager.Config.Shortcuts.ExtendedMenuModifiers)); }
                finally { _shellMenu = null; }
                if (shown) return;

                // Windows couldn't build its menu (e.g. the item is no longer on the desktop): offer the basics.
                e.Handled = false;
                Add(menu, Loc.Get("Open"), () => selected.ForEach(Open));
                Add(menu, Loc.Get("MagicLookTitle"), () => MagicLook(item));
                Add(menu, Loc.Get("OpenFileLocation"), () => Launch.Explorer($"/select,\"{item.Path}\""));
                Add(menu, Loc.Get("RemoveFromGarden"), () => _manager.ReleaseItems(Model, selected, null));
                Add(menu, Loc.Get("RuleFromItemMenu"), () => RuleFromItemDialog.Show(_manager, item.Path, Model));
                menu.Items.Add(LabelMenu(selected));
                return;
            }
            Add(menu, Loc.Get("Open"), () => { if (selected.Count == 1) OpenItem(selected[0]); else selected.ForEach(p => { _manager.CountOpen(p); Open(p); }); });
            if (BrowsesInPlace && Directory.Exists(item.Path))
                Add(menu, Loc.Get("OpenInExplorer"), () => Open(item.Path));
            Add(menu, Loc.Get("MagicLookTitle"), () => MagicLook(item));
            Add(menu, Loc.Get("OpenFileLocation"), () => Launch.Explorer($"/select,\"{item.Path}\""));
            menu.Items.Add(LabelMenu(selected));
            return;
        }

        Add(menu, Loc.Get("RenameGardenMenu"), PromptRename);
        menu.Items.Add(BuildAppearanceMenu());
        Add(menu, Loc.Get("CopyStyleMenu"), () => GardenStyle.Copied = GardenStyle.Of(Model));
        var paste = new MenuItem { Header = Loc.Get("PasteStyleMenu"), IsEnabled = GardenStyle.Copied is not null };
        paste.Click += (_, _) => { if (GardenStyle.Copied is { } copied) _manager.PasteStyle(Model, copied); };
        menu.Items.Add(paste);
        if (IsWidgets) AddWidgetMenus(menu);
        if (Model.Kind == GardenKind.Standard)
        {
            var style = new MenuItem { Header = Loc.Get("IconStyleMenu") };
            foreach (var (key, value) in GardenOptions.IconStyles)
                Add(style, Loc.Get(key), () => _manager.SetIconStyle(Model, value), Model.IconStyle == value);
            menu.Items.Add(style);
        }

        Add(menu, Loc.Get(Model.IsRolledUp ? "Unroll" : "RollUp"), ToggleRoll);
        Add(menu, Loc.Get("RollUpWhenDocked"), () => SetRollUpWhenDocked(!Model.RollUpWhenDocked), Model.RollUpWhenDocked);
        Add(menu, Loc.Get("LockGarden"), ToggleLock, Model.Locked);
        if (Model.Kind == GardenKind.Standard) // new desktop items land here (one such garden per page)
            Add(menu, Loc.Get("NewItemsMenu"), () => _manager.SetNewItemsGarden(Model, Model.NewItemsDays is null ? 7 : null), Model.NewItemsDays is not null);
        if (IsPortal)
        {
            Add(menu, Loc.Get("OpenFolder"), () => Open(CurrentFolder!));
            if (_folder is not null || _history.Count > 0)
            {
                var back = new MenuItem { Header = Loc.Get("PortalBack"), IsEnabled = _history.Count > 0 };
                back.Click += (_, _) => GoBack();
                menu.Items.Add(back);
                var up = new MenuItem { Header = Loc.Get("PortalUp"), IsEnabled = _folder is not null };
                up.Click += (_, _) => GoUp();
                menu.Items.Add(up);
                var home = new MenuItem { Header = Loc.Get("PortalHome"), IsEnabled = _folder is not null };
                home.Click += (_, _) => GoHome();
                menu.Items.Add(home);
            }
            Add(menu, Loc.Get("PortalSearchMenu"), OpenSearch);
            var browsing = new MenuItem { Header = Loc.Get("PortalBrowsingMenu") };
            Add(browsing, Loc.Get("BrowseInPlace"), () => SetBrowseInPlace(!Model.BrowseInPlace), Model.BrowseInPlace);
            var returnHome = new MenuItem { Header = Loc.Get("ReturnHomeOnLeave"), IsChecked = Model.ReturnHomeOnLeave, IsEnabled = Model.BrowseInPlace };
            returnHome.Click += (_, _) => { Model.ReturnHomeOnLeave = !Model.ReturnHomeOnLeave; _manager.RequestSave(); };
            browsing.Items.Add(returnHome);
            menu.Items.Add(browsing);
        }
        else if (!IsWidgets)
        {
            var overflow = new MenuItem { Header = Loc.Get("OverflowMenu"), IsEnabled = !Model.Locked && !IsDrawnStandard };
            Add(overflow, Loc.Get("OverflowGrow"), () => _manager.SetOverflow(Model, GardenOverflow.Grow),
                Model.EffectiveOverflow == GardenOverflow.Grow);
            Add(overflow, Loc.Get("OverflowScroll"), () => _manager.SetOverflow(Model, GardenOverflow.Scroll),
                Model.EffectiveOverflow == GardenOverflow.Scroll);
            menu.Items.Add(overflow);

            var tabs = new MenuItem { Header = Loc.Get("TabsMenu") };
            Add(tabs, Loc.Get("NewTabMenu"), PromptNewTab);
            if (Model.Tabs.Count > 1)
            {
                Add(tabs, Loc.Get("RenameTabMenu"), () => PromptRenameTab(Model.ActiveTab));
                Add(tabs, Loc.Get("DeleteTabMenu"), () => DeleteTab(Model.ActiveTab));
                tabs.Items.Add(new Separator());
                for (var i = 0; i < Model.Tabs.Count; i++)
                {
                    var index = i;
                    Add(tabs, GardenManager.TabName(Model, i), () => _manager.SwitchTab(Model, index), i == Model.ActiveTab);
                }
                tabs.Items.Add(new Separator());
                var tabStyle = new MenuItem { Header = Loc.Get("TabStyleMenu") };
                foreach (var (key, value) in GardenOptions.TabStyles)
                    Add(tabStyle, Loc.Get(key), () => SetTabStyle(value), Model.TabStyle == value);
                tabs.Items.Add(tabStyle);
            }
            menu.Items.Add(tabs);

            var sort = new MenuItem { Header = Loc.Get("SortIcons") };
            foreach (var (key, by) in GardenOptions.Sorts)
                Add(sort, Loc.Get(key), () => _manager.SortItems(Model, by));
            sort.Items.Add(new Separator());
            Add(sort, Loc.Get("SortReverse"), () => _manager.ReverseItems(Model));
            menu.Items.Add(sort);
            Add(menu, Loc.Get("AutoSortRulesMenu"), EditRules);
        }

        var page = new MenuItem { Header = Loc.Get("MoveToPageMenu") };
        for (var i = 0; i < _manager.Config.Pages.Count; i++)
        {
            var index = i;
            Add(page, _manager.PageName(i), () => _manager.MoveGardenToPage(Model, index), Model.Page == i);
        }
        page.Items.Add(new Separator());
        Add(page, Loc.Get("NewPageMenu"), () =>
        {
            var name = InputDialog.Prompt(Loc.Get("NewPageTitle"), Loc.Get("PageNameLabel"), Loc.Format("PageNumber", _manager.Config.Pages.Count + 1));
            if (!string.IsNullOrWhiteSpace(name)) _manager.MoveGardenToPage(Model, _manager.AddPage(name.Trim()));
        });
        menu.Items.Add(page);

        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("SettingsMenu"), () => SettingsPanel.Open(_manager, Model));
        Add(menu, Loc.Get("NewGarden"), () => _manager.CreateGarden(Loc.Get("NewGarden")));
        Add(menu, Loc.Get("DeleteGarden"), Delete);
    }

    private MenuItem BuildAppearanceMenu()
    {
        var appearance = new MenuItem { Header = Loc.Get("AppearanceMenu") };

        var color = new MenuItem { Header = Loc.Get("Color") };
        foreach (var (key, hex) in GardenOptions.Palette)
            Add(color, Loc.Get(key), () => { Model.Color = hex; ApplyAppearance(); _manager.RequestSave(); },
                string.Equals(Model.Color, hex, StringComparison.OrdinalIgnoreCase));
        Add(color, Loc.Get("ColorPickerMore"), () =>
        {
            if (ColorPicker.Ask(ThemeSpec.Format(Theme.GardenColor(Model.Color))) is { } chosen) { Model.Color = chosen; ApplyAppearance(); _manager.RequestSave(); }
        }, !string.IsNullOrEmpty(Model.Color) && !GardenOptions.Palette.Any(p => string.Equals(p.Value, Model.Color, StringComparison.OrdinalIgnoreCase)));
        appearance.Items.Add(color);

        var opacity = new MenuItem { Header = Loc.Get("Opacity") };
        foreach (var v in new[] { 0.15, 0.3, 0.45, 0.6, 0.75, 0.9 })
            Add(opacity, $"{v * 100:0}%", () => { Model.Opacity = v; ApplyAppearance(); _manager.RequestSave(); },
                Math.Abs(Model.Opacity - v) < 0.01);
        appearance.Items.Add(opacity);
        Add(appearance, Loc.Get("BlurBackground"), () => SetBlur(!Model.Blur || Model.Mica, mica: false), Model.Blur && !Model.Mica);
        Add(appearance, Loc.Get("MicaMaterial"), () => SetBlur(!(Model.Blur && Model.Mica), mica: true), Model.Blur && Model.Mica);
        var corners = new MenuItem { Header = Loc.Get("CornersMenu") };
        foreach (var (key, radius) in GardenOptions.Corners)
            Add(corners, Loc.Get(key), () => { Model.CornerRadius = radius; ApplyAppearance(); _manager.RequestSave(); }, Model.CornerRadius == radius);
        appearance.Items.Add(corners);

        appearance.Items.Add(new Separator());
        var fade = new MenuItem { Header = Loc.Get("FadeMenu") };
        foreach (var (key, value) in GardenOptions.Fades)
            Add(fade, Loc.Get(key), () => { Model.Fade = value; _manager.OnLooksChanged(); }, Model.Fade == value);
        appearance.Items.Add(fade);
        Add(appearance, Loc.Get("PrivateNamesMenu"), () => { Model.PrivateNames = !Model.PrivateNames; _manager.OnLooksChanged(); }, Model.PrivateNames);
        Add(appearance, Loc.Get("PrivateTitleMenu"), () => { Model.PrivateTitle = !Model.PrivateTitle; _manager.OnLooksChanged(); }, Model.PrivateTitle);

        // Title.
        var title = new MenuItem { Header = Loc.Get("TitleMenu") };
        var font = new MenuItem { Header = Loc.Get("TitleFont") };
        var automatic = new MenuItem
        {
            Header = Loc.Get("TitleFontAuto"), IsChecked = string.Equals(Model.TitleFont, "auto", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(Model.TitleFont),
        };
        automatic.Click += (_, _) => { Model.TitleFont = "auto"; TitleLayoutChanged(); };
        font.Items.Add(automatic);
        font.Items.Add(new Separator());
        var installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in GardenOptions.TitleFonts.Where(installed.Contains))
        {
            var mi = new MenuItem
            {
                Header = name,
                IsChecked = string.Equals(Model.TitleFont, name, StringComparison.OrdinalIgnoreCase),
                FontFamily = new FontFamily(name),
            };
            mi.Click += (_, _) => { Model.TitleFont = name; TitleLayoutChanged(); };
            font.Items.Add(mi);
        }
        font.Items.Add(new Separator());
        Add(font, Loc.Get("OtherFont"), ChooseOtherFont, !automatic.IsChecked && !GardenOptions.TitleFonts.Contains(Model.TitleFont, StringComparer.OrdinalIgnoreCase));
        title.Items.Add(font);

        var size = new MenuItem { Header = Loc.Get("TitleSize") };
        foreach (var s in new[] { 11.0, 12, 13, 14, 16, 18, 20, 24 })
            Add(size, $"{s:0}", () => { Model.TitleSize = s; TitleLayoutChanged(); }, Math.Abs(Model.TitleSize - s) < 0.1);
        title.Items.Add(size);
        Add(title, Loc.Get("TitleBold"), () => { Model.TitleBold = !Model.TitleBold; TitleLayoutChanged(); }, Model.TitleBold);

        var titleOpacity = new MenuItem { Header = Loc.Get("TitleOpacity") };
        Add(titleOpacity, Loc.Get("TitleOpacityAuto"), () => SetTitleOpacity(null), Model.TitleOpacity is null);
        titleOpacity.Items.Add(new Separator());
        foreach (var v in GardenOptions.TitleOpacities)
            Add(titleOpacity, v == 0 ? Loc.Get("TitleOpacityNone") : $"{v * 100:0}%", () => SetTitleOpacity(v),
                Model.TitleOpacity is { } current && Math.Abs(current - v) < 0.01);
        title.Items.Add(titleOpacity);

        var align = new MenuItem { Header = Loc.Get("TitleAlign") };
        foreach (var (key, value) in new[] { ("AlignLeft", TitleAlignment.Left), ("AlignCenter", TitleAlignment.Center), ("AlignRight", TitleAlignment.Right) })
            Add(align, Loc.Get(key), () => { Model.TitleAlign = value; TitleLayoutChanged(); }, Model.TitleAlign == value);
        title.Items.Add(align);

        var icon = new MenuItem { Header = Loc.Get("TitleIcon") };
        Add(icon, Loc.Get("ChooseTitleIconMenu"), ChooseTitleIcon);
        var none = new MenuItem { Header = Loc.Get("NoTitleIcon"), IsEnabled = Model.TitleIcon is not null };
        none.Click += (_, _) => { Model.TitleIcon = null; TitleLayoutChanged(); };
        icon.Items.Add(none);
        title.Items.Add(icon);
        Add(title, Loc.Get("HideTitle"), () => { Model.HideTitle = !Model.HideTitle; _titleUnfolded = false; TitleLayoutChanged(); }, Model.HideTitle);
        appearance.Items.Add(title);

        // Gardens that draw their own items: view, icon size and labels.
        if (Model.DrawsItems)
        {
            var view = new MenuItem { Header = Loc.Get("ViewMenu") };
            foreach (var (key, value) in new[] { ("ViewIcons", PortalView.Icons), ("ViewList", PortalView.List), ("ViewDetails", PortalView.Details) })
                Add(view, Loc.Get(key), () => SetFolderView(view: value), CurrentView.View == value);
            appearance.Items.Add(view);

            var iconSize = new MenuItem { Header = Loc.Get("IconSizeMenu"), IsEnabled = CurrentView.View == PortalView.Icons };
            foreach (var (key, value) in new[] { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 64), ("IconExtraLarge", 96) })
                Add(iconSize, Loc.Get(key), () => SetFolderView(iconSize: value), CurrentView.IconSize == value);
            appearance.Items.Add(iconSize);

            var labels = new MenuItem { Header = Loc.Get("LabelsMenu"), IsEnabled = CurrentView.View == PortalView.Icons };
            Add(labels, Loc.Get("ShowLabels"), () => SetPortalView(() => Model.ShowLabels = !Model.ShowLabels), Model.ShowLabels);
            labels.Items.Add(new Separator());
            foreach (var n in new[] { 1, 2, 3 })
                Add(labels, Loc.Format("LabelLines", n), () => SetPortalView(() => { Model.LabelLines = n; Model.ShowLabels = true; }),
                    Model.ShowLabels && Model.LabelLines == n);
            appearance.Items.Add(labels);
            var thumbnails = Add(appearance, Loc.Get("ShowThumbnails"), () => SetPortalView(() => Model.Thumbnails = !Model.Thumbnails), Model.Thumbnails);
            thumbnails.IsEnabled = CurrentView.View == PortalView.Icons && CurrentView.IconSize >= 48;
        }
        return appearance;
    }

    private static bool IsInside(DependencyObject d, DependencyObject container)
    {
        for (var x = d; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x == container) return true;
        return false;
    }

    // ------------------------------------------------------------ labels

    private static readonly Dictionary<ItemLabel, Brush> LabelBrushes = ItemLabels.All.ToDictionary(l => l.Value, l =>
    {
        var c = (Color)ColorConverter.ConvertFromString(l.Hex);
        var brush = new SolidColorBrush(Color.FromArgb(0x8C, c.R, c.G, c.B));
        brush.Freeze();
        return (Brush)brush;
    });

    private Brush? LabelBrushFor(string path) => LabelBrushes.GetValueOrDefault(_manager.LabelOf(path));

    /// <summary>Labels were given or taken away: the drawn items show the new ones.</summary>
    public void OnLabelsChanged()
    {
        foreach (var item in _items) item.LabelBrush = LabelBrushFor(item.Path);
    }

    /// <summary>"Label" and its colors (the selected items' label is ticked), for Windows' item menu.</summary>
    private ShellContextMenu.Extra LabelExtra(List<string> selected)
    {
        var current = selected.Select(_manager.LabelOf).Distinct().ToList();
        var children = ItemLabels.All
            .Select(l => new ShellContextMenu.Extra(Loc.Get(l.Key), () => _manager.SetLabel(selected, l.Value), Checked: current is [var one] && one == l.Value))
            .Append(new ShellContextMenu.Extra(Loc.Get("LabelNone"), () => _manager.SetLabel(selected, ItemLabel.None)))
            .ToList();
        return new ShellContextMenu.Extra(Loc.Get("LabelMenu"), () => { }, children);
    }

    /// <summary>The same as a menu of Gardens' own (portals).</summary>
    private MenuItem LabelMenu(List<string> selected)
    {
        var current = selected.Select(_manager.LabelOf).Distinct().ToList();
        var menu = new MenuItem { Header = Loc.Get("LabelMenu") };
        foreach (var (key, value, _) in ItemLabels.All)
        {
            var item = Add(menu, Loc.Get(key), () => _manager.SetLabel(selected, value), current is [var one] && one == value);
            item.Icon = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = LabelBrushes[value] };
        }
        Add(menu, Loc.Get("LabelNone"), () => _manager.SetLabel(selected, ItemLabel.None));
        return menu;
    }

    private static MenuItem Add(ItemsControl parent, string header, Action action, bool isChecked = false)
    {
        var mi = new MenuItem { Header = header, IsChecked = isChecked };
        mi.Click += (_, _) => action();
        parent.Items.Add(mi);
        return mi;
    }

    /// <summary>Renames a desktop item shown in a drawn garden (the garden follows the new name).</summary>
    internal static void RenameMember(string path) => RenameItem(path);

    /// <summary>Asks for a new name and renames the item; its new path, or null if it wasn't renamed.</summary>
    internal static string? RenameItem(string path)
    {
        if (path.StartsWith("::", StringComparison.Ordinal)) return null;
        var name = InputDialog.Prompt(Loc.Get("RenameItemTitle"), Loc.Get("RenameItemLabel"), Path.GetFileName(path))?.Trim();
        if (string.IsNullOrEmpty(name) || name == Path.GetFileName(path)) return null;
        // Only ever a new name in the same folder: no separators ("..\x" would move the file elsewhere),
        // no characters Windows doesn't allow, and not "." or "..".
        if (!FileNames.IsValidName(name))
        {
            MessageBox.Show(Loc.Format("InvalidName", name), Loc.Get("GardensName"));
            return null;
        }
        var target = Path.Combine(Path.GetDirectoryName(path)!, name);
        try
        {
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
            return target;
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.Format("CouldNotRename", Path.GetFileName(path), ex.Message), Loc.Get("GardensName"));
            return null;
        }
    }

    /// <summary>Asks for a new title (also used right after drawing a new garden).</summary>
    public void PromptRename()
    {
        var title = InputDialog.Prompt(Loc.Get("RenameGardenTitle"), Loc.Get("GardenTitleLabel"), Model.Title);
        if (string.IsNullOrWhiteSpace(title)) return;
        Model.Title = title.Trim();
        ApplyAppearance();
        _manager.RequestSave();
    }

    private void EditRules() => SettingsPanel.OpenRules(_manager, Model);

    private void Delete()
    {
        var detail = IsPortal ? Loc.Get("DeleteDetailPortal")
            : IsWidgets ? Loc.Get("DeleteDetailWidgets")
            : Loc.Get("DeleteDetailGarden");
        if (MessageBox.Show(Loc.Format("ConfirmDelete", Model.Title, detail), Loc.Get("GardensName"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _manager.DeleteGarden(Model);
        }
    }
}
