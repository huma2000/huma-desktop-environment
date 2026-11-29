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

public sealed class FenceItemView
{
    public required string Path { get; init; }
    public required string DisplayName { get; init; }
    public ImageSource? Icon { get; init; }
}

public partial class FenceWindow : Window
{
    private const double CollapsedHeight = 30;
    private const string InternalFormat = "Jardines.FenceItems";
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private static readonly (string Name, string Hex)[] Palette =
    {
        ("Charcoal", "#202020"), ("Slate blue", "#1E3A5F"), ("Forest", "#1E4D2B"), ("Teal", "#1E5555"),
        ("Plum", "#3B1E5F"), ("Wine", "#5F1E2A"), ("Amber", "#6B4A12"), ("Black", "#000000"),
    };

    private readonly FenceManager _manager;
    private readonly ObservableCollection<FenceItemView> _items = new();
    private FileSystemWatcher? _portalWatcher;
    private DispatcherTimer? _portalRefresh;
    private bool _hoverExpanded;
    private bool _collapsedView;
    private Point? _dragStart;

    public FenceWindow(FenceModel model, FenceManager manager)
    {
        InitializeComponent();
        Model = model;
        _manager = manager;
        ItemsList.ItemsSource = _items;
        Root.ContextMenu = new ContextMenu();
        Root.ContextMenu.Closed += (_, _) => { if (!IsMouseOver) CollapseHover(); };

        ApplyAppearance();
        ApplyRollState();
        RefreshItems();
        SetupPortalWatcher();
    }

    public FenceModel Model { get; }

    /// <summary>Height in DIPs when not rolled up (comes from the active display layout).</summary>
    public double ExpandedHeight { get; set; } = 230;

    /// <summary>Height in DIPs the window should have right now (rolled up or not).</summary>
    public double VisibleHeightDip => _collapsedView ? CollapsedHeight : ExpandedHeight;

    public IntPtr Hwnd => new WindowInteropHelper(this).EnsureHandle();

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

    // ------------------------------------------------------------ desktop attachment

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;

        // No taskbar/Alt-Tab entry, and clicking a fence never steals focus from your apps.
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = (ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_EXITSIZEMOVE)
        {
            // The user finished moving or resizing: remember it for the current display setup.
            if (!_collapsedView) ExpandedHeight = ActualHeight;
            _manager.OnFenceArrangedByUser(this);
        }
        else if (msg == WM_WINDOWPOSCHANGING)
        {
            // Pin to the bottom of the z-order (just above the desktop that owns us).
            var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((wp.flags & SWP_NOZORDER) == 0)
            {
                wp.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(wp, lParam, false);
            }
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

        // Never fully transparent: a 0-alpha layered window lets clicks fall through.
        var alpha = (byte)(Math.Clamp(Model.Opacity, 0.05, 1.0) * 255);
        Root.Background = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));

        TitleText.Text = Model.Title;
        TitleBar.ToolTip = Model.Kind == FenceKind.Portal ? Model.PortalPath : null;
    }

    private void ApplyRollState()
    {
        _collapsedView = Model.IsRolledUp && !_hoverExpanded;
        Body.Visibility = _collapsedView ? Visibility.Collapsed : Visibility.Visible;
        TitleBar.CornerRadius = _collapsedView ? new CornerRadius(7) : new CornerRadius(7, 7, 0, 0);
        Height = VisibleHeightDip;
    }

    private void ToggleRoll()
    {
        Model.IsRolledUp = !Model.IsRolledUp;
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
        if (!_hoverExpanded) return;
        _hoverExpanded = false;
        ApplyRollState();
    }

    private void OnMouseEnterWindow(object sender, MouseEventArgs e) => ExpandHover();

    private void OnMouseLeaveWindow(object sender, MouseEventArgs e)
    {
        if (Root.ContextMenu?.IsOpen == true) return;
        CollapseHover();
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

    // ------------------------------------------------------------ items

    public void RefreshItems()
    {
        var paths = Model.Kind == FenceKind.Portal
            ? EnumeratePortal()
            : Model.Items.Where(DesktopItems.Exists).ToList();

        _items.Clear();
        foreach (var p in paths)
        {
            var (name, icon) = ShellInfo.Get(p);
            _items.Add(new FenceItemView { Path = p, DisplayName = name, Icon = icon });
        }

        EmptyHint.Text = Model.Kind == FenceKind.Portal
            ? (Directory.Exists(Model.PortalPath) ? "This folder is empty" : "Folder not found:\n" + Model.PortalPath)
            : "Drag desktop items here";
        EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private List<string> EnumeratePortal()
    {
        if (string.IsNullOrEmpty(Model.PortalPath) || !Directory.Exists(Model.PortalPath)) return new();
        try
        {
            return new DirectoryInfo(Model.PortalPath).EnumerateFileSystemInfos()
                .Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderBy(i => i is FileInfo)              // folders first
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(i => i.FullName)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error($"Reading portal {Model.PortalPath} failed", ex);
            return new();
        }
    }

    private void SetupPortalWatcher()
    {
        if (Model.Kind != FenceKind.Portal || !Directory.Exists(Model.PortalPath)) return;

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

    private static FenceItemView? ItemAt(object source)
    {
        var d = source as DependencyObject;
        while (d is not null and not ListBoxItem)
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (d as ListBoxItem)?.DataContext as FenceItemView;
    }

    private List<string> SelectedPaths() =>
        ItemsList.SelectedItems.Cast<FenceItemView>().Select(i => i.Path).ToList();

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show($"Couldn't open {path}\n\n{ex.Message}", "Jardines"); }
    }

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is { } item) Open(item.Path);
    }

    // ------------------------------------------------------------ drag out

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
        if (paths.Count > 0) StartDrag(paths);
    }

    private void StartDrag(List<string> paths)
    {
        var standard = Model.Kind == FenceKind.Standard;

        // Unhide first so a real move to another folder doesn't carry our Hidden flag along.
        if (standard) foreach (var p in paths) _manager.Desktop.Unhide(p);

        _manager.DropHandledByFence = false;
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths.ToArray());
        data.SetData(InternalFormat, Model.Id.ToString());

        var effect = DragDropEffects.None;
        try
        {
            effect = DragDrop.DoDragDrop(ItemsList, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex)
        {
            Log.Error("Drag failed", ex);
        }

        if (!standard) return;

        // Dropped on the desktop or moved into a folder → it leaves the fence.
        if (!_manager.DropHandledByFence &&
            (effect.HasFlag(DragDropEffects.Move) || DesktopShell.IsDesktopUnderCursor()))
        {
            _manager.RemoveItems(Model, paths.Where(p => Model.Items.Contains(p, PathComparer)));
        }
        // Anything still fenced (cancelled, copied, or dropped on a fence) gets hidden again.
        _manager.EnsureHidden(paths);
    }

    // ------------------------------------------------------------ drop in

    private DragDropEffects DropEffectFor(DragEventArgs e)
    {
        if (Model.Kind != FenceKind.Standard || !e.Data.GetDataPresent(DataFormats.FileDrop))
            return DragDropEffects.None;
        if (e.Data.GetDataPresent(InternalFormat))
            return e.AllowedEffects & DragDropEffects.Move;
        // Never report "Move" to Explorer: a non-optimized move would make it delete the source.
        if (e.AllowedEffects.HasFlag(DragDropEffects.Link)) return DragDropEffects.Link;
        return e.AllowedEffects & DragDropEffects.Copy;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        ExpandHover();
        OnDragOver(sender, e);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DropEffectFor(e);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var effect = DropEffectFor(e);
        if (effect == DragDropEffects.None || e.Data.GetData(DataFormats.FileDrop) is not string[] paths)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        if (e.Data.GetDataPresent(InternalFormat)) _manager.DropHandledByFence = true;
        _manager.AddItems(Model, paths);
        e.Effects = effect;
        e.Handled = true;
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
            Add(menu, "Open", () => selected.ForEach(Open));
            Add(menu, "Open file location", () => Process.Start("explorer.exe", $"/select,\"{item.Path}\""));
            if (Model.Kind == FenceKind.Standard)
            {
                menu.Items.Add(new Separator());
                Add(menu, "Remove from fence", () => _manager.RemoveItems(Model, selected));
            }
            return;
        }

        Add(menu, "Rename fence…", Rename);

        var color = new MenuItem { Header = "Color" };
        foreach (var (name, hex) in Palette)
            Add(color, name, () => { Model.Color = hex; ApplyAppearance(); _manager.RequestSave(); },
                string.Equals(Model.Color, hex, StringComparison.OrdinalIgnoreCase));
        menu.Items.Add(color);

        var opacity = new MenuItem { Header = "Background opacity" };
        foreach (var v in new[] { 0.15, 0.3, 0.45, 0.6, 0.75, 0.9 })
            Add(opacity, $"{v * 100:0}%", () => { Model.Opacity = v; ApplyAppearance(); _manager.RequestSave(); },
                Math.Abs(Model.Opacity - v) < 0.01);
        menu.Items.Add(opacity);

        Add(menu, Model.IsRolledUp ? "Unroll" : "Roll up", ToggleRoll);

        if (Model.Kind == FenceKind.Standard)
        {
            var sort = new MenuItem { Header = "Sort items" };
            Add(sort, "By name", () => SortBy(p => Path.GetFileName(p).ToLowerInvariant()));
            Add(sort, "By type", () => SortBy(p =>
                (Directory.Exists(p) ? "0" : "1" + Path.GetExtension(p).ToLowerInvariant()) + "|" + Path.GetFileName(p).ToLowerInvariant()));
            Add(sort, "By date modified (newest first)", () => SortBy(p => -File.GetLastWriteTimeUtc(p).Ticks));
            menu.Items.Add(sort);
            Add(menu, "Auto-sort rules…", EditRules);
        }
        else
        {
            Add(menu, "Open folder", () => Open(Model.PortalPath!));
        }

        menu.Items.Add(new Separator());
        Add(menu, "New fence", () => _manager.CreateFence("New Fence"));
        Add(menu, "Delete fence", Delete);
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
        RefreshItems();
        _manager.RequestSave();
    }

    private void Rename()
    {
        var title = InputDialog.Prompt("Rename fence", "Fence title:", Model.Title);
        if (string.IsNullOrWhiteSpace(title)) return;
        Model.Title = title.Trim();
        ApplyAppearance();
        _manager.RequestSave();
    }

    private void EditRules()
    {
        var text = InputDialog.Prompt("Auto-sort rules",
            $"New desktop items of these types will be moved into \"{Model.Title}\" automatically.\n" +
            "Separate with commas, e.g.  .pdf, .docx, folder",
            string.Join(", ", Model.AutoCollect));
        if (text is null) return;

        Model.AutoCollect = text
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(r => r.ToLowerInvariant())
            .Select(r => r == "folder" || r.StartsWith('.') ? r : "." + r)
            .Distinct()
            .ToList();
        _manager.RequestSave();

        if (Model.AutoCollect.Count > 0 &&
            MessageBox.Show("Sort matching items that are already on the desktop now?", "Jardines",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _manager.ApplyRulesNow();
        }
    }

    private void Delete()
    {
        var detail = Model.Kind == FenceKind.Portal
            ? "The folder itself is not touched."
            : "Its items go back to the desktop. Nothing is deleted from disk.";
        if (MessageBox.Show($"Delete the fence \"{Model.Title}\"?\n{detail}", "Jardines",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _manager.DeleteFence(Model);
        }
    }
}
