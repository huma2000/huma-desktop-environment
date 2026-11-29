using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Jardines.Models;
using Jardines.Native;
using Jardines.Services;
using static Jardines.Native.NativeMethods;

namespace Jardines.Views;

public sealed class GardenItemView
{
    public required string Path { get; init; }
    public required string DisplayName { get; init; }
    public ImageSource? Icon { get; init; }
}

/// <summary>
/// The part of a garden that sits above the desktop icons: title bar, frame and resize edges.
/// For a standard garden the body is see-through and click-through (the real icons live there,
/// over a backdrop drawn behind them). A portal garden draws its folder's contents itself.
/// </summary>
public partial class GardenWindow : Window
{
    private const double TitleDip = 28;
    /// <summary>Invisible resize frame around the visible garden.</summary>
    public const double HitFrameDip = 5;
    /// <summary>Smallest garden that drawing one on the desktop creates.</summary>
    public const double MinGardenWidthDip = 120;
    public const double MinGardenHeightDip = 80;
    private const double CollapsedHeight = TitleDip + 2 + 2 * HitFrameDip;
    /// <summary>Width kept free at the right of a scrolling garden's body for its scrollbar.</summary>
    public const double ScrollBarDip = 12;

    private static readonly (string Key, string Hex)[] Palette =
    {
        ("ColorCharcoal", "#202020"), ("ColorSlateBlue", "#1E3A5F"), ("ColorForest", "#1E4D2B"), ("ColorTeal", "#1E5555"),
        ("ColorPlum", "#3B1E5F"), ("ColorWine", "#5F1E2A"), ("ColorAmber", "#6B4A12"), ("ColorBlack", "#000000"),
    };

    private readonly GardenManager _manager;
    private readonly ObservableCollection<GardenItemView> _items = new();
    private FileSystemWatcher? _portalWatcher;
    private DispatcherTimer? _portalRefresh;
    private bool _hoverExpanded;
    private bool _collapsedView;
    private Point? _dragStart;
    private int _refreshVersion;
    private bool _constructed;
    private DispatcherTimer? _hoverWatch;
    private int _hoverOutsideTicks;
    private int _scrollFirst, _scrollShown, _scrollTotal;

    public GardenWindow(GardenModel model, GardenManager manager)
    {
        InitializeComponent();
        Model = model;
        _manager = manager;
        ItemsList.ItemsSource = _items;
        ItemsList.Visibility = IsPortal ? Visibility.Visible : Visibility.Collapsed;
        Root.ContextMenu = new ContextMenu();
        Root.ContextMenu.Closed += (_, _) => { if (!IsMouseOver) OnPointerLeft(); };

        ApplyAppearance();
        ApplyRollState();
        RefreshItems();
        SetupPortalWatcher();
        SetupPortalDrop();

        LocationChanged += (_, _) => _manager.OnGardenGeometryChanged(this);
        SizeChanged += (_, _) => _manager.OnGardenGeometryChanged(this);
        IsVisibleChanged += (_, _) => _manager.OnGardenGeometryChanged(this);
        ScrollTrack.SizeChanged += (_, _) => UpdateScrollThumb();
        _constructed = true;
    }

    public GardenModel Model { get; }

    private bool IsPortal => Model.Kind == GardenKind.Portal;

    /// <summary>Showing only the title bar right now (rolled up and not being peeked at).</summary>
    public bool IsCollapsedView => _collapsedView;

    /// <summary>Highest first row a scrolling garden can show.</summary>
    public int ScrollMaxRow => Math.Max(0, _scrollTotal - _scrollShown);

    /// <summary>Height in DIPs when not rolled up (comes from the active display layout).</summary>
    public double ExpandedHeight { get; set; } = 230;

    /// <summary>Height in DIPs the window should have right now (rolled up or not).</summary>
    public double VisibleHeightDip => _collapsedView ? CollapsedHeight : ExpandedHeight;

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

    /// <summary>Height of the title bar (plus top border) in pixels.</summary>
    public int TitlePx => (int)Math.Round((TitleDip + 1) * Scale);

    /// <summary>Positions the window in physical pixels (works across monitors with different DPI).</summary>
    public void Place(RECT r)
    {
        var hwnd = Hwnd;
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
        if (!IsPortal) SetEmptyHint(EmptyHint.Visibility == Visibility.Visible);
    }

    public void SetEmptyHint(bool empty)
    {
        if (IsPortal) return;
        EmptyHint.Text = Loc.Get("EmptyGarden");
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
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

        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_ENTERSIZEMOVE:
                _manager.OnInteractionStarted(this);
                break;
            case WM_EXITSIZEMOVE:
                // The user finished moving or resizing: remember it for the current display setup.
                if (!_collapsedView) ExpandedHeight = ActualHeight;
                _manager.OnGardenArrangedByUser(this);
                break;
            case WM_WINDOWPOSCHANGING:
                // Pin to the bottom of the z-order (just above the desktop that owns us).
                var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((wp.flags & SWP_NOZORDER) == 0)
                {
                    wp.hwndInsertAfter = HWND_BOTTOM;
                    Marshal.StructureToPtr(wp, lParam, false);
                }
                break;
        }
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        _portalWatcher?.Dispose();
        _portalRefresh?.Stop();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------ appearance & layout

    private void ApplyAppearance()
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(Model.Color); }
        catch { c = Colors.Black; }

        var opacity = Math.Clamp(Model.Opacity, 0.05, 1.0);
        // Standard gardens: the body stays fully transparent so clicks reach the real icons; the
        // color is painted by the backdrop behind the icons. Portals paint their own background.
        Root.Background = IsPortal ? new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), c.R, c.G, c.B)) : null;
        TitleBar.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Min(255, opacity * 255 + 60), c.R, c.G, c.B));

        TitleText.Text = Model.Title;
        TitleBar.ToolTip = IsPortal ? Model.PortalPath : null;
        _manager.OnAppearanceChanged(this);
    }

    private void ApplyRollState()
    {
        var collapsed = Model.IsRolledUp && !_hoverExpanded;
        var changed = collapsed != _collapsedView;
        _collapsedView = collapsed;
        Body.Visibility = _collapsedView ? Visibility.Collapsed : Visibility.Visible;
        TitleBar.CornerRadius = _collapsedView ? new CornerRadius(7) : new CornerRadius(7, 7, 0, 0);
        Height = VisibleHeightDip;

        // A standard garden's icons are parked while it's rolled up: lay them out right away rather
        // than leave them floating below the title bar until the next look at the desktop.
        if (changed && _constructed && !IsPortal) _manager.RequestLayout(Model);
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
        if (!Model.IsRolledUp || _hoverExpanded) return;
        _hoverExpanded = true;
        ApplyRollState();
    }

    private void CollapseHover()
    {
        _hoverWatch?.Stop();
        if (!_hoverExpanded) return;
        _hoverExpanded = false;
        ApplyRollState();
    }

    private void OnMouseEnterWindow(object sender, MouseEventArgs e)
    {
        _hoverOutsideTicks = 0;
        ExpandHover();
    }

    private void OnMouseLeaveWindow(object sender, MouseEventArgs e) => OnPointerLeft();

    private void OnPointerLeft()
    {
        if (Root.ContextMenu?.IsOpen == true) return;
        if (IsPortal)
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
            ToggleRoll();
            e.Handled = true;
            return;
        }
        try { DragMove(); }
        catch (InvalidOperationException) { /* mouse already released */ }
    }

    // ------------------------------------------------------------ scrolling (standard gardens)

    /// <summary>Shows where a scrolling garden is: first row shown, rows that fit, rows in total.</summary>
    public void SetScrollState(int first, int shown, int total)
    {
        (_scrollFirst, _scrollShown, _scrollTotal) = (first, shown, total);
        ScrollTrack.Visibility = shown > 0 && total > shown ? Visibility.Visible : Visibility.Collapsed;
        UpdateScrollThumb();
    }

    private void UpdateScrollThumb()
    {
        if (ScrollTrack.Visibility != Visibility.Visible || _scrollTotal <= 0) return;
        var track = ScrollTrack.ActualHeight;
        var thumb = Math.Min(track, Math.Max(18, track * _scrollShown / _scrollTotal));
        var max = ScrollMaxRow;
        ScrollThumb.Height = thumb;
        ScrollThumb.Margin = new Thickness(0, max > 0 ? (track - thumb) * _scrollFirst / max : 0, 0, 0);
    }

    private void ScrollToPointer(MouseEventArgs e)
    {
        var track = ScrollTrack.ActualHeight;
        var thumb = ScrollThumb.ActualHeight;
        if (track <= thumb) return;
        var fraction = Math.Clamp((e.GetPosition(ScrollTrack).Y - thumb / 2) / (track - thumb), 0, 1);
        _manager.ScrollTo(Model, (int)Math.Round(fraction * ScrollMaxRow));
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

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Over the title or the scrollbar; over the icons, the mouse hook passes the wheel on.
        if (!IsPortal && Model.Overflow == GardenOverflow.Scroll)
        {
            _manager.ScrollWheel(Model.Id, e.Delta);
            e.Handled = true;
        }
        base.OnMouseWheel(e);
    }

    // ------------------------------------------------------------ portal items

    /// <summary>
    /// Re-reads the portal's folder. Listing it and asking the shell for names and icons can be slow
    /// (big or network folders), so that runs on a worker thread; only the result is applied here.
    /// </summary>
    public void RefreshItems()
    {
        if (!IsPortal) return;
        var version = ++_refreshVersion;
        var path = Model.PortalPath;

        Task.Run(() =>
        {
            var exists = !string.IsNullOrEmpty(path) && Directory.Exists(path);
            var entries = exists ? EnumeratePortal(path!).Select(p => (Path: p, Info: ShellInfo.Describe(p))).ToList() : new();
            return (exists, entries);
        }).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (version != _refreshVersion || t.IsFaulted) return; // a newer refresh is on its way
            var (exists, entries) = t.Result;

            _items.Clear();
            foreach (var (p, info) in entries)
                _items.Add(new GardenItemView { Path = p, DisplayName = info.DisplayName, Icon = ShellInfo.Icon(info.IconIndex) });

            EmptyHint.Text = exists ? Loc.Get("EmptyFolder") : Loc.Format("FolderNotFound", path ?? "");
            EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }));
    }

    private static List<string> EnumeratePortal(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderBy(i => i is FileInfo)              // folders first
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(i => i.FullName)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error($"Reading portal {folder} failed", ex);
            return new();
        }
    }

    private void SetupPortalWatcher()
    {
        if (!IsPortal || !Directory.Exists(Model.PortalPath)) return;

        _portalRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _portalRefresh.Tick += (_, _) => { _portalRefresh.Stop(); RefreshItems(); };

        _portalWatcher = new FileSystemWatcher(Model.PortalPath!)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes,
        };
        void Bump() => Dispatcher.InvokeAsync(() => { _portalRefresh.Stop(); _portalRefresh.Start(); });
        _portalWatcher.Created += (_, _) => Bump();
        _portalWatcher.Deleted += (_, _) => Bump();
        _portalWatcher.Changed += (_, _) => Bump();
        _portalWatcher.Renamed += (_, _) => Bump();
        _portalWatcher.EnableRaisingEvents = true;
    }

    // ------------------------------------------------------------ dropping files into a portal

    private void SetupPortalDrop()
    {
        if (!IsPortal) return;
        Root.AllowDrop = true;
        Root.DragEnter += OnPortalDragOver;
        Root.DragOver += OnPortalDragOver;
        Root.DragLeave += (_, _) => SetDropHighlight(false);
        Root.Drop += OnPortalDrop;
    }

    /// <summary>A folder in the portal under the mouse takes the drop; anywhere else, the portal's folder does.</summary>
    private string? DropTarget(DragEventArgs e) =>
        ItemAt(e.OriginalSource) is { } item && Directory.Exists(item.Path) ? item.Path : Model.PortalPath;

    private DragDropEffects DropEffect(DragEventArgs e, out string[]? files, out string? target)
    {
        files = PortalDrop.FilesIn(e.Data);
        target = DropTarget(e);
        return files is null || target is null
            ? DragDropEffects.None
            : PortalDrop.Choose(files, target, e.KeyStates, e.AllowedEffects);
    }

    private void OnPortalDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DropEffect(e, out _, out _);
        SetDropHighlight(e.Effects != DragDropEffects.None);
        e.Handled = true;
    }

    private void OnPortalDrop(object sender, DragEventArgs e)
    {
        SetDropHighlight(false);
        var effect = DropEffect(e, out var files, out var target);
        if (effect != DragDropEffects.None) PortalDrop.Run(files!, target!, effect);
        // After a move we did the work ourselves; reporting "move" could make the source delete
        // the originals on its own, so report nothing for it.
        e.Effects = effect == DragDropEffects.Move ? DragDropEffects.None : effect;
        e.Handled = true;
    }

    private void SetDropHighlight(bool on) =>
        Root.BorderBrush = new SolidColorBrush(on ? Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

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
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(Loc.Format("CouldNotOpen", path, ex.Message), "Jardines"); }
    }

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is { } item) Open(item.Path);
    }

    private void Items_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _dragStart = ItemAt(e.OriginalSource) is not null ? e.GetPosition(this) : null;

    private void Items_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _dragStart.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragStart = null;
        var paths = SelectedPaths();
        if (paths.Count == 0) return;
        try
        {
            DragDrop.DoDragDrop(ItemsList, new DataObject(DataFormats.FileDrop, paths.ToArray()),
                DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex)
        {
            Log.Error("Drag failed", ex);
        }
    }

    // ------------------------------------------------------------ context menu

    private void Root_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = Root.ContextMenu!;
        menu.Items.Clear();

        if (ItemAt(e.OriginalSource) is { } item)
        {
            if (!ItemsList.SelectedItems.Contains(item)) ItemsList.SelectedItem = item;
            var selected = SelectedPaths();
            Add(menu, Loc.Get("Open"), () => selected.ForEach(Open));
            Add(menu, Loc.Get("OpenFileLocation"), () => Process.Start(DesktopPaths.Explorer, $"/select,\"{item.Path}\""));
            return;
        }

        Add(menu, Loc.Get("RenameGardenMenu"), PromptRename);

        var color = new MenuItem { Header = Loc.Get("Color") };
        foreach (var (key, hex) in Palette)
            Add(color, Loc.Get(key), () => { Model.Color = hex; ApplyAppearance(); _manager.RequestSave(); },
                string.Equals(Model.Color, hex, StringComparison.OrdinalIgnoreCase));
        menu.Items.Add(color);

        var opacity = new MenuItem { Header = Loc.Get("Opacity") };
        foreach (var v in new[] { 0.15, 0.3, 0.45, 0.6, 0.75, 0.9 })
            Add(opacity, $"{v * 100:0}%", () => { Model.Opacity = v; ApplyAppearance(); _manager.RequestSave(); },
                Math.Abs(Model.Opacity - v) < 0.01);
        menu.Items.Add(opacity);

        Add(menu, Loc.Get(Model.IsRolledUp ? "Unroll" : "RollUp"), ToggleRoll);
        if (IsPortal)
        {
            Add(menu, Loc.Get("OpenFolder"), () => Open(Model.PortalPath!));
        }
        else
        {
            var overflow = new MenuItem { Header = Loc.Get("OverflowMenu") };
            Add(overflow, Loc.Get("OverflowGrow"), () => _manager.SetOverflow(Model, GardenOverflow.Grow),
                Model.Overflow == GardenOverflow.Grow);
            Add(overflow, Loc.Get("OverflowScroll"), () => _manager.SetOverflow(Model, GardenOverflow.Scroll),
                Model.Overflow == GardenOverflow.Scroll);
            menu.Items.Add(overflow);

            var sort = new MenuItem { Header = Loc.Get("SortIcons") };
            Add(sort, Loc.Get("SortByName"), () => SortBy(p => Path.GetFileName(p).ToLowerInvariant()));
            Add(sort, Loc.Get("SortByType"), () => SortBy(p =>
                (Directory.Exists(p) ? "0" : "1" + Path.GetExtension(p).ToLowerInvariant()) + "|" + Path.GetFileName(p).ToLowerInvariant()));
            Add(sort, Loc.Get("SortByDate"), () => SortBy(p => -File.GetLastWriteTimeUtc(p).Ticks));
            menu.Items.Add(sort);
            Add(menu, Loc.Get("AutoSortRulesMenu"), EditRules);
        }

        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("NewGarden"), () => _manager.CreateGarden(Loc.Get("NewGarden")));
        Add(menu, Loc.Get("DeleteGarden"), Delete);
    }

    private static void Add(ItemsControl parent, string header, Action action, bool isChecked = false)
    {
        var mi = new MenuItem { Header = header, IsChecked = isChecked };
        mi.Click += (_, _) => action();
        parent.Items.Add(mi);
    }

    private void SortBy<TKey>(Func<string, TKey> key)
    {
        var sorted = Model.Items.OrderBy(key).ToList();
        Model.Items.Clear();
        Model.Items.AddRange(sorted);
        _manager.RequestLayout(Model);
        _manager.RequestSave();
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

    private void EditRules()
    {
        // Rules are stored with the language-neutral keyword "folder"; show and accept the translated one too.
        var keyword = Loc.Get("FolderKeyword");
        var text = InputDialog.Prompt(Loc.Get("AutoSortRulesTitle"),
            Loc.Format("AutoSortRulesPrompt", Model.Title, keyword),
            string.Join(", ", Model.AutoCollect.Select(r => r == "folder" ? keyword : r)));
        if (text is null) return;

        Model.AutoCollect = text
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(r => r.ToLowerInvariant())
            .Select(r => r == "folder" || r == keyword.ToLowerInvariant() ? "folder" : r.StartsWith('.') ? r : "." + r)
            .Distinct()
            .ToList();
        _manager.RequestSave();

        if (Model.AutoCollect.Count > 0 &&
            MessageBox.Show(Loc.Get("ConfirmSortExisting"), "Jardines",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _manager.ApplyRulesNow();
        }
    }

    private void Delete()
    {
        var detail = IsPortal
            ? Loc.Get("DeleteDetailPortal")
            : Loc.Get("DeleteDetailGarden");
        if (MessageBox.Show(Loc.Format("ConfirmDelete", Model.Title, detail), "Jardines",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _manager.DeleteGarden(Model);
        }
    }
}
