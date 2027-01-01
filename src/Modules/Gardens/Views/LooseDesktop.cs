using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Gardens.Native;
using Gardens.Services;
using static Huma.Core.Native.NativeMethods;

namespace Gardens.Views;

/// <summary>
/// The loose items of HDE's own desktop (those in no garden), drawn in their cells: a see-through
/// window over each screen's work area, at the bottom of the windows like the gardens. Only the
/// items take the mouse; clicks anywhere else go through to the desktop underneath. An item is
/// selected with a click (Ctrl adds), opened with a double click, has Windows' own menu on a right
/// click, and can be dragged into a garden, into a folder, or to another spot on the desktop.
/// </summary>
internal sealed partial class LooseDesktop
{
    /// <summary>One item and its cell (screen pixels) on a monitor.</summary>
    public sealed record Item(string Path, MonitorInfo Monitor, RECT Cell);

    /// <summary>What the shell calls an item and its icon (looked up off the UI thread, again when the file changes).</summary>
    private sealed record Look(string Name, int IconIndex, DateTime Stamp);

    /// <summary>Marks a drag that started here (the items may not be files: Recycle Bin, This PC…).</summary>
    internal const string DragFormat = "HdeLooseItems";

    private readonly GardenManager _manager;
    private readonly Dictionary<string, Layer> _layers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Look> _looks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _describing = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _selected = new();
    private IReadOnlyList<Item> _items = Array.Empty<Item>();
    private int _iconSize = 48;

    public LooseDesktop(GardenManager manager) => _manager = manager;

    /// <summary>The items selected, the one clicked last first.</summary>
    public IReadOnlyList<string> Selected => _selected;

    /// <summary>Whether this window is one of the layers (for drops "on the desktop").</summary>
    public bool IsLayer(IntPtr hwnd) => _layers.Values.Any(l => l.Hwnd == hwnd);

    public void Show(IReadOnlyList<Item> items, int iconSize)
    {
        _items = items;
        _iconSize = iconSize;
        _selected.RemoveAll(p => !items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase)));
        _hasSelection = _selected.Count > 0;
        DescribeMissing(items);

        var byMonitor = items.GroupBy(i => i.Monitor.Device, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        // A screen with nothing loose now keeps its layer, hidden: made again each time, it would flicker
        // and cost a window each time (a screen that's gone keeps its hidden one until it's back).
        foreach (var (device, layer) in _layers)
            if (!byMonitor.ContainsKey(device) && layer.IsVisible) layer.Hide();
        foreach (var (device, list) in byMonitor)
        {
            if (!_layers.TryGetValue(device, out var layer))
            {
                layer = new Layer(this, list[0].Monitor);
                _layers[device] = layer;
            }
            layer.Draw(list[0].Monitor, list);
            if (!layer.IsVisible) layer.Show();
        }
    }

    public void HideAll()
    {
        foreach (var l in _layers.Values) l.Hide();
        _selected.Clear();
        _hasSelection = false;
    }

    public void ClearSelection()
    {
        if (_selected.Count == 0) return;
        _selected.Clear();
        Redraw();
    }

    private void Redraw()
    {
        _hasSelection = _selected.Count > 0;
        foreach (var l in _layers.Values) l.UpdateSelection();
        AnnounceSelection();
    }

    /// <summary>Names and icons of items not looked up yet, on a worker thread: the icons are made there too, at the
    /// size and on the screen they're shown on, so drawing them only takes them from the cache.</summary>
    private void DescribeMissing(IReadOnlyList<Item> items)
    {
        // Items no longer shown are forgotten; one replaced in place (a shortcut now to another
        // program, a folder given a new icon) is looked up again.
        var shown = items.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _looks.Keys.Where(p => !shown.Contains(p)).ToList()) _looks.Remove(p);
        var missing = items.Where(i => (!_looks.TryGetValue(i.Path, out var look) || look.Stamp != StampOf(i.Path)) && _describing.Add(i.Path)).Select(i => (i.Path, Scale: i.Monitor.Scale > 0 ? i.Monitor.Scale : 1)).ToList();
        if (missing.Count == 0) return;
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var iconSize = _iconSize;
        Task.Run(() =>
        {
            var found = new List<(string, Look)>();
            foreach (var (p, scale) in missing)
            {
                try
                {
                    var stamp = StampOf(p);
                    var (name, _, icon) = ShellInfo.Describe(p.StartsWith("::", StringComparison.Ordinal) ? "shell:" + p : p);
                    found.Add((p, new Look(string.IsNullOrEmpty(name) ? Path.GetFileName(p) : name, icon, stamp)));
                    ShellInfo.Icon(icon, iconSize, scale); // made now, taken from the cache when drawn
                }
                catch (Exception ex)
                {
                    Log.Error("Describing a desktop item failed", ex);
                    found.Add((p, new Look(Path.GetFileName(p), -1, StampOf(p))));
                }
            }
            return found;
        }).ContinueWith(t => ui.InvokeAsync(() =>
        {
            foreach (var (p, _) in missing) _describing.Remove(p);
            if (t.IsFaulted) return;
            foreach (var (p, look) in t.Result) _looks[p] = look;
            foreach (var l in _layers.Values) l.Redraw();
        }), TaskScheduler.Default);
    }

    /// <summary>When the item last changed (a folder's desktop.ini counts, for its icon); none for shell items.</summary>
    private static DateTime StampOf(string path)
    {
        if (path.StartsWith("::", StringComparison.Ordinal)) return default;
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            var ini = Path.Combine(path, "desktop.ini");
            if (Directory.Exists(path) && File.Exists(ini) && File.GetLastWriteTimeUtc(ini) is var i && i > stamp) stamp = i;
            return stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    // ------------------------------------------------------------ what the items do

    private void Click(string path, bool add)
    {
        _manager.OnLooseItemClicked();
        GiveKeysToDesktop();
        var at = _selected.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (add)
        {
            if (at >= 0) _selected.RemoveAt(at);
            else _selected.Insert(0, path);
        }
        else if (at < 0)
        {
            _selected.Clear();
            _selected.Add(path);
        }
        else
        {
            _selected.RemoveAt(at);
            _selected.Insert(0, path);
        }
        Redraw();
    }

    private void SelectOnly(string path)
    {
        _selected.Clear();
        _selected.Add(path);
        Redraw();
    }

    private void Open(string path)
    {
        _manager.CountOpen(path);
        try { Launch.Open(path.StartsWith("::", StringComparison.Ordinal) ? "shell:" + path : path); }
        catch (Exception ex) { MessageBox.Show(Loc.Format("CouldNotOpen", path, ex.Message), Loc.Get("GardensName")); }
    }

    /// <summary>The drag going on ended on a folder of the desktop, which took the items.</summary>
    private bool _droppedInFolder;

    private void Drag(Layer from)
    {
        var paths = _selected.ToList();
        if (paths.Count == 0) return;
        var files = paths.Where(p => !p.StartsWith("::", StringComparison.Ordinal)).ToArray();
        var data = new DataObject();
        data.SetData(DragFormat, string.Join("\n", paths));
        if (files.Length > 0) data.SetData(DataFormats.FileDrop, files);
        _droppedInFolder = false;
        try
        {
            DragDrop.DoDragDrop(from, data, files.Length > 0
                ? DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link
                : DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            Log.Error("Drag failed", ex);
        }

        // Dropped on the desktop (or on an item of it): they move there. A garden that took them,
        // or a folder they were moved into, has them already: those are no longer loose.
        if (!_droppedInFolder && GetCursorPos(out var at) && WindowFromPoint(at) is var h && (DesktopShell.IsDesktopWindow(h) || IsLayer(GetAncestor(h, GA_ROOT))))
        {
            var still = paths.Where(p => _items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))).ToList();
            if (still.Count > 0) _manager.MoveLoose(still, at);
        }
    }

    private void Menu(Layer on, string path, POINT? where = null)
    {
        if (!_selected.Contains(path, StringComparer.OrdinalIgnoreCase)) SelectOnly(path);
        var paths = _selected.ToList();
        POINT at;
        if (where is { } w) at = w;
        else GetCursorPos(out at);
        var extras = new List<ShellContextMenu.Extra>
        {
            new(Loc.Get("MagicLookTitle"), () => MagicLook(path)),
        };
        on.ShellMenu = new ShellContextMenu();
        try
        {
            if (!on.ShellMenu.Show(on.Hwnd, paths, at, p => Rename(p), extras,
                    Gestures.HeldAll(_manager.Config.Shortcuts.ExtendedMenuModifiers)))
                Open(path); // Windows couldn't build its menu: nothing better to offer than opening it
        }
        finally
        {
            on.ShellMenu = null;
        }
    }

    /// <summary>A magic look at an item, the arrow keys going through the desktop's items in reading order.</summary>
    public void MagicLook(string? path = null)
    {
        path ??= _selected.FirstOrDefault();
        if (path is null) return;
        var order = Ordered();
        var index = Math.Max(0, order.FindIndex(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)));
        var cell = order.Count > 0 ? order[index].Cell : default;
        MagicLookWindow.Show(order.Count > 0 ? order.Select(i => i.Path).ToList() : new List<string> { path }, index,
            new POINT((cell.Left + cell.Right) / 2, (cell.Top + cell.Bottom) / 2), opened: _manager.CountOpen);
    }

    // ------------------------------------------------------------ a screen's layer

    private sealed class Layer : Window
    {
        private static readonly Brush Clear = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // takes the mouse, shows nothing
        private static readonly Brush Hover = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        private static readonly Brush Chosen = new SolidColorBrush(Color.FromArgb(0x55, 0x99, 0xCC, 0xFF));
        private static readonly Brush ChosenEdge = new SolidColorBrush(Color.FromArgb(0x90, 0x99, 0xCC, 0xFF));

        private readonly LooseDesktop _owner;
        private readonly Canvas _canvas = new();
        private readonly Dictionary<string, Border> _cells = new(StringComparer.OrdinalIgnoreCase);
        private MonitorInfo _monitor;
        private List<Item> _items = new();
        private Point? _dragStart;
        private string? _pressed;

        public Layer(LooseDesktop owner, MonitorInfo monitor)
        {
            _owner = owner;
            _monitor = monitor;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent; // see-through, and the mouse goes through to the desktop
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Focusable = false;
            Title = "HDE desktop";
            Content = _canvas;
            AllowDrop = true;
            DragOver += OnDragOver;
            DragEnter += OnDragOver;
            Drop += OnDrop;
        }

        public IntPtr Hwnd => new WindowInteropHelper(this).Handle;
        public ShellContextMenu? ShellMenu { get; set; }

        private double Scale => _monitor.Scale > 0 ? _monitor.Scale : 1;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var hwnd = Hwnd;
            var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW));
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            DesktopLayer.Add(hwnd); // docks go above it
            Place();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            Place(); // Windows suggests a size for the new scale: the layer keeps covering its screen
        }

        private void Place()
        {
            var w = _monitor.Work;
            SetWindowPos(Hwnd, HWND_BOTTOM, w.Left, w.Top, w.Width, w.Height, SWP_NOACTIVATE);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (ShellMenu is not null && ShellMenu.HandleMenuMessage(msg, wParam, lParam, out var menuResult))
            {
                handled = true;
                return menuResult;
            }
            const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
            switch (msg)
            {
                case WM_MOUSEACTIVATE:
                    handled = true;
                    return new IntPtr(MA_NOACTIVATE);
                case WM_WINDOWPOSCHANGING:
                {
                    // Kept at the bottom, just above the desktop (as the gardens are).
                    var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                    if ((wp.flags & SWP_NOZORDER) == 0 && wp.hwndInsertAfter != HWND_BOTTOM)
                    {
                        wp.hwndInsertAfter = HWND_BOTTOM;
                        Marshal.StructureToPtr(wp, lParam, false);
                    }
                    break;
                }
            }
            return IntPtr.Zero;
        }

        public void Draw(MonitorInfo monitor, List<Item> items)
        {
            var moved = !monitor.Work.Equals(_monitor.Work) || monitor.Scale != _monitor.Scale;
            _monitor = monitor;
            _items = items;
            if (moved && IsLoaded) Place();
            Redraw();
        }

        /// <summary>Builds the cells again (items, places, names or icons changed).</summary>
        public void Redraw()
        {
            var keep = new HashSet<string>(_items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
            foreach (var gone in _cells.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                _canvas.Children.Remove(_cells[gone]);
                _cells.Remove(gone);
            }
            foreach (var item in _items)
            {
                if (!_cells.TryGetValue(item.Path, out var cell))
                {
                    cell = NewCell(item.Path);
                    _cells[item.Path] = cell;
                    _canvas.Children.Add(cell);
                }
                Fill(cell, item);
            }
            UpdateSelection();
        }

        private Border NewCell(string path)
        {
            var cell = new ItemCell(_owner, path) { Background = Clear, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), Tag = path, AllowDrop = true };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new Image { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 2) });
            stack.Children.Add(new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(2, 0, 2, 2),
                Effect = Shadow,
            });
            cell.Child = stack;
            cell.MouseEnter += (_, _) => Paint(cell);
            cell.MouseLeave += (_, _) => Paint(cell);
            cell.MouseLeftButtonDown += OnDown;
            cell.MouseMove += OnMove;
            cell.MouseLeftButtonUp += OnUp;
            cell.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                _owner.Menu(this, path);
            };
            return cell;
        }

        private static readonly DropShadowEffect Shadow = new() { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1, Opacity = 0.9 };
        private static readonly object Static = Freeze();

        private static object Freeze()
        {
            foreach (var b in new[] { Clear, Hover, Chosen, ChosenEdge }) b.Freeze();
            Shadow.Freeze();
            return new object();
        }

        private void Fill(Border cell, Item item)
        {
            var s = Scale;
            var w = item.Cell.Width / s;
            var h = item.Cell.Height / s;
            Canvas.SetLeft(cell, (item.Cell.Left - _monitor.Work.Left) / s);
            Canvas.SetTop(cell, (item.Cell.Top - _monitor.Work.Top) / s);
            cell.Width = Math.Max(1, w - 2);
            cell.Height = Math.Max(1, h - 2);

            var stack = (StackPanel)cell.Child;
            var image = (Image)stack.Children[0];
            var label = (TextBlock)stack.Children[1];
            var size = Math.Min(_owner._iconSize, Math.Max(16, h - 40));
            image.Width = image.Height = size;
            label.MaxWidth = Math.Max(10, w - 6);
            label.MaxHeight = label.FontSize * 1.34 * 2; // two lines, as Explorer shows unselected icons
            if (_owner._looks.TryGetValue(item.Path, out var look))
            {
                label.Text = look.Name;
                System.Windows.Automation.AutomationProperties.SetName(cell, look.Name);
                if (look.IconIndex >= 0 && (image.Tag as (int, int, double)?) != (look.IconIndex, _owner._iconSize, s))
                {
                    image.Source = ShellInfo.Icon(look.IconIndex, _owner._iconSize, s);
                    image.Tag = (look.IconIndex, _owner._iconSize, s);
                }
            }
            else
            {
                label.Text = Path.GetFileName(item.Path);
            }
            cell.ToolTip = null;
        }

        public void UpdateSelection()
        {
            foreach (var cell in _cells.Values) Paint(cell);
        }

        /// <summary>The cell showing an item, if it's on this screen.</summary>
        public Border? CellOf(string path) => _cells.GetValueOrDefault(path);

        public MonitorInfo Monitor => _monitor;

        private System.Windows.Shapes.Rectangle? _box;

        /// <summary>The selection rectangle being dragged (screen pixels), or none.</summary>
        public void ShowBox(RECT? r)
        {
            if (r is not { } box)
            {
                if (_box is not null) _box.Visibility = Visibility.Collapsed;
                return;
            }
            _box ??= NewBox();
            var w = _monitor.Work;
            var s = Scale;
            var left = Math.Max(box.Left, w.Left);
            var top = Math.Max(box.Top, w.Top);
            var right = Math.Min(box.Right, w.Right);
            var bottom = Math.Min(box.Bottom, w.Bottom);
            if (right <= left || bottom <= top)
            {
                _box.Visibility = Visibility.Collapsed;
                return;
            }
            Canvas.SetLeft(_box, (left - w.Left) / s);
            Canvas.SetTop(_box, (top - w.Top) / s);
            _box.Width = (right - left) / s;
            _box.Height = (bottom - top) / s;
            _box.Visibility = Visibility.Visible;
        }

        private System.Windows.Shapes.Rectangle NewBox()
        {
            var accent = SystemParameters.WindowGlassColor;
            var box = new System.Windows.Shapes.Rectangle
            {
                Fill = new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B)),
                Stroke = new SolidColorBrush(Color.FromArgb(0xC0, accent.R, accent.G, accent.B)),
                StrokeThickness = 1,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(box, 1000);
            _canvas.Children.Add(box);
            return box;
        }

        private void Paint(Border cell)
        {
            var chosen = _owner._selected.Contains((string)cell.Tag, StringComparer.OrdinalIgnoreCase);
            cell.Background = chosen ? Chosen : cell.IsMouseOver ? Hover : Clear;
            cell.BorderBrush = chosen ? ChosenEdge : null;
            if (cell.Child is StackPanel { Children: [_, TextBlock label] })
                label.MaxHeight = chosen ? double.PositiveInfinity : label.FontSize * 1.34 * 2; // the whole name once selected
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border { Tag: string path }) return;
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                _dragStart = null;
                _owner.Open(path);
                return;
            }
            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl || !_owner._selected.Contains(path, StringComparer.OrdinalIgnoreCase)) _owner.Click(path, ctrl);
            _pressed = ctrl ? null : path;
            _dragStart = e.GetPosition(this);
            ((UIElement)sender).CaptureMouse();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragStart = null;
            _pressed = null;
            ((UIElement)sender).ReleaseMouseCapture();
            _owner.Drag(this);
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            ((UIElement)sender).ReleaseMouseCapture();
            // A click (no drag) on one of several selected items selects just that one.
            if (_dragStart is not null && _pressed is { } path && _owner._selected.Count > 1) _owner.SelectOnly(path);
            _dragStart = null;
            _pressed = null;
        }

        private const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";

        /// <summary>The folder (or Recycle Bin) item under the mouse, if the files can go into it.</summary>
        private static string? IntoItem(DragEventArgs e, string[]? files)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d is not null and not Border { Tag: string })
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            if (d is not Border { Tag: string target } || files is not { Length: > 0 }) return null;
            if (files.Any(f => string.Equals(f, target, StringComparison.OrdinalIgnoreCase))) return null; // onto itself
            if (string.Equals(target, RecycleBin, StringComparison.OrdinalIgnoreCase)) return target;
            return Directory.Exists(target) ? target : null;
        }

        private DragDropEffects IntoEffect(string target, string[] files, DragDropEffects allowed) =>
            target == RecycleBin
                ? (allowed & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.None
                : PortalDrop.Choose(files, target, Gestures.HeldAll(_owner._manager.Config.Shortcuts.DropCopyModifiers),
                    Gestures.HeldAll(_owner._manager.Config.Shortcuts.DropMoveModifiers), allowed);

        // Dropped on an item: on a folder (or the Recycle Bin) the files go into it; on anything else,
        // files from elsewhere are moved (or copied) onto the desktop, and appear there.
        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            var dropped = PortalDrop.FilesIn(e.Data);
            if (IntoItem(e, dropped) is { } into) e.Effects = IntoEffect(into, dropped!, e.AllowedEffects);
            else if (e.Data.GetDataPresent(DragFormat)) e.Effects = DragDropEffects.Move; // one of ours: it moves (see Drag)
            else if (dropped is { } files)
            {
                var outside = files.Where(f => !OnDesktop(f)).ToArray();
                e.Effects = outside.Length == 0
                    ? DragDropEffects.Move // out of a drawn garden: the garden lets it go (it checks where it landed)
                    : PortalDrop.Choose(outside, DesktopPaths.UserDesktop, Gestures.HeldAll(_owner._manager.Config.Shortcuts.DropCopyModifiers),
                        Gestures.HeldAll(_owner._manager.Config.Shortcuts.DropMoveModifiers), e.AllowedEffects);
            }
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (IntoItem(e, PortalDrop.FilesIn(e.Data)) is { } into)
            {
                var all = PortalDrop.FilesIn(e.Data)!;
                var how = IntoEffect(into, all, e.AllowedEffects);
                if (how != DragDropEffects.None)
                {
                    if (e.Data.GetDataPresent(DragFormat)) _owner._droppedInFolder = true;
                    // After the drop returns: the drag source (often Explorer) waits for it, and
                    // recycling many files, with its error dialogs, takes a while.
                    if (into == RecycleBin)
                        Dispatcher.BeginInvoke(() => _owner.Remember(new Undo.Recycled(Services.RecycleBin.Recycle(all))));
                    else
                    {
                        var moved = Landing(all, into); // what was there already isn't undone
                        PortalDrop.Run(all, into, how);
                        if (how == DragDropEffects.Move) _owner.Remember(new Undo.Moved(moved));
                    }
                }
                e.Effects = how == DragDropEffects.Move ? DragDropEffects.None : how;
                return;
            }
            if (e.Data.GetDataPresent(DragFormat) || PortalDrop.FilesIn(e.Data) is not { } files)
            {
                e.Effects = DragDropEffects.None;
                return;
            }
            var outside = files.Where(f => !OnDesktop(f)).ToArray();
            if (outside.Length == 0)
            {
                e.Effects = DragDropEffects.None; // the garden it came from does the rest
                return;
            }
            var effect = PortalDrop.Choose(outside, DesktopPaths.UserDesktop, Gestures.HeldAll(_owner._manager.Config.Shortcuts.DropCopyModifiers),
                Gestures.HeldAll(_owner._manager.Config.Shortcuts.DropMoveModifiers), e.AllowedEffects);
            if (effect != DragDropEffects.None)
            {
                if (GetCursorPos(out var at)) _owner._manager.ExpectDropped(at);
                PortalDrop.Run(outside, DesktopPaths.UserDesktop, effect);
            }
            // We did the move ourselves: reporting "move" could make the source delete the originals.
            e.Effects = effect == DragDropEffects.Move ? DragDropEffects.None : effect;
        }

        private static bool OnDesktop(string path) =>
            path.StartsWith("::", StringComparison.Ordinal) ||
            string.Equals(Path.GetDirectoryName(path), DesktopPaths.UserDesktop, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetDirectoryName(path), DesktopPaths.PublicDesktop, StringComparison.OrdinalIgnoreCase);
    }
}
