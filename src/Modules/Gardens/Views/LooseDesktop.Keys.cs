using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Gardens.Native;
using Gardens.Services;
using static Huma.Core.Native.NativeMethods;

namespace Gardens.Views;

/// <summary>
/// HDE's own desktop by keyboard, as Explorer's desktop is: the arrow keys and Home/End move the
/// selection (Shift adds), typing a name's first letters goes to it, Enter opens, Delete recycles
/// (Shift+Delete deletes for good, after asking), F2 renames, Ctrl+A selects everything, Ctrl+C / X / V
/// copy, cut and paste, Ctrl+Z undoes the last of those, Shift+F10 or the menu key opens Windows'
/// menu, Esc clears the selection. The keys arrive through the desktop key hook while the desktop
/// is the window in front (a click on an item puts it there, as a click on Explorer's icons does).
/// Also a rectangle dragged on empty desktop selects what it touches (from the mouse hook), and each
/// item is named and selectable for screen readers.
/// </summary>
internal sealed partial class LooseDesktop
{
    private const uint VK_BACK = 0x08, VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26,
        VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_DELETE = 0x2E, VK_APPS = 0x5D, VK_F2 = 0x71, VK_F10 = 0x79;

    /// <summary>Read by the key hook's thread: whether keys that need a selection have one.</summary>
    private volatile bool _hasSelection;
    public bool HasSelection => _hasSelection;

    /// <summary>
    /// Whether the desktop takes this key (decided on the key hook's thread, so it touches nothing but
    /// its arguments). Letters only when something is selected, or typing on the desktop doesn't
    /// open the search.
    /// </summary>
    public static bool Takes(uint vk, Gestures.Mods held, bool hasSelection, char? typed, bool typeToSearch)
    {
        if (held == Gestures.Mods.Ctrl) return vk is 'A' or 'V' or 'Z' || (hasSelection && vk is 'C' or 'X');
        if (held is not (Gestures.Mods.None or Gestures.Mods.Shift)) return false;
        switch (vk)
        {
            case VK_LEFT or VK_UP or VK_RIGHT or VK_DOWN or VK_HOME or VK_END:
                return true;
            case VK_RETURN or VK_DELETE or VK_F2 or VK_APPS or VK_ESCAPE:
                return hasSelection;
            case VK_F10:
                return hasSelection && held == Gestures.Mods.Shift;
        }
        return typed is { } c && char.IsLetterOrDigit(c) && (hasSelection || !typeToSearch);
    }

    /// <summary>A key the desktop took (see <see cref="Takes"/>), on the UI thread.</summary>
    public void Key(uint vk, Gestures.Mods held, char? typed)
    {
        var shift = held == Gestures.Mods.Shift;
        if (held == Gestures.Mods.Ctrl)
        {
            switch (vk)
            {
                case 'A': SelectAll(); break;
                case 'C': ToClipboard(cut: false); break;
                case 'X': ToClipboard(cut: true); break;
                case 'V': Paste(); break;
                case 'Z': UndoLast(); break;
            }
            return;
        }
        switch (vk)
        {
            case VK_LEFT: Step(-1, 0, shift); return;
            case VK_RIGHT: Step(1, 0, shift); return;
            case VK_UP: Step(0, -1, shift); return;
            case VK_DOWN: Step(0, 1, shift); return;
            case VK_HOME: Edge(first: true, shift); return;
            case VK_END: Edge(first: false, shift); return;
            case VK_RETURN: foreach (var p in _selected.ToList()) Open(p); return;
            case VK_DELETE: Delete(forever: shift); return;
            case VK_F2: if (_selected.FirstOrDefault() is { } r) Rename(r); return;
            case VK_APPS or VK_F10: MenuForSelection(); return;
            case VK_ESCAPE: ClearSelection(); return;
        }
        if (typed is { } c) TypeAhead(c);
    }

    /// <summary>The desktop becomes the window in front, so the keys come to its items.</summary>
    private static void GiveKeysToDesktop()
    {
        var defView = DesktopShell.FindDefView();
        if (defView == IntPtr.Zero) return;
        var root = GetAncestor(defView, GA_ROOT);
        if (GetForegroundWindow() != root) SetForegroundWindow(root);
    }

    // ------------------------------------------------------------ moving the selection

    /// <summary>The items in reading order: the main screen first, then the others from the left; on each, row by row.</summary>
    private List<Item> Ordered() => _items.OrderBy(i => i.Monitor.IsPrimary ? 0 : 1).ThenBy(i => i.Monitor.Bounds.Left)
        .ThenBy(i => i.Cell.Top).ThenBy(i => i.Cell.Left).ToList();

    private Item? Focused => _selected.FirstOrDefault() is { } p ? _items.FirstOrDefault(i => Same(i.Path, p)) : null;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void SelectAll()
    {
        var focus = _selected.FirstOrDefault();
        _selected.Clear();
        _selected.AddRange(Ordered().Select(i => i.Path));
        if (focus is not null && _selected.RemoveAll(p => Same(p, focus)) > 0) _selected.Insert(0, focus);
        Redraw();
    }

    /// <summary>Goes to the nearest item that way (by the cells' middles), adding it with Shift.</summary>
    private void Step(int dx, int dy, bool add)
    {
        if (Focused is not { } from)
        {
            if (Ordered().FirstOrDefault() is { } first) Go(first.Path, add: false);
            return;
        }
        var fx = (from.Cell.Left + from.Cell.Right) / 2.0;
        var fy = (from.Cell.Top + from.Cell.Bottom) / 2.0;
        Item? best = null;
        var bestScore = double.MaxValue;
        foreach (var i in _items)
        {
            if (ReferenceEquals(i, from)) continue;
            var x = (i.Cell.Left + i.Cell.Right) / 2.0 - fx;
            var y = (i.Cell.Top + i.Cell.Bottom) / 2.0 - fy;
            var along = dx != 0 ? x * dx : y * dy;
            if (along <= 1) continue; // not that way
            var across = Math.Abs(dx != 0 ? y : x);
            var score = along + across * 3; // keep to the row or column when there's something on it
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        if (best is not null) Go(best.Path, add);
    }

    private void Edge(bool first, bool add)
    {
        var order = Ordered();
        if (order.Count > 0) Go((first ? order[0] : order[^1]).Path, add);
    }

    /// <summary>Selects an item (only it, or added with <paramref name="add"/>), focused.</summary>
    private void Go(string path, bool add)
    {
        if (!add) _selected.Clear();
        _selected.RemoveAll(p => Same(p, path));
        _selected.Insert(0, path);
        Redraw();
    }

    private string _typed = "";
    private long _typedAt;

    /// <summary>Typing a name's first letters goes to it; the same letter again goes on to the next one with it.</summary>
    private void TypeAhead(char c)
    {
        var now = Environment.TickCount64;
        _typed = now - _typedAt > 1000 ? c.ToString() : _typed + c;
        _typedAt = now;
        var repeat = _typed.Length > 1 && _typed.All(ch => char.ToLowerInvariant(ch) == char.ToLowerInvariant(_typed[0]));
        var prefix = repeat ? _typed[..1] : _typed;

        var order = Ordered();
        if (order.Count == 0) return;
        var at = Focused is { } f ? order.IndexOf(f) : -1;
        // A new first letter (or the same one again) starts after the selected item; more letters refine from it.
        var start = prefix.Length == 1 ? at + 1 : Math.Max(0, at);
        for (var n = 0; n < order.Count; n++)
        {
            var item = order[(start + n) % order.Count];
            if (NameOf(item.Path).StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            {
                Go(item.Path, add: false);
                return;
            }
        }
    }

    private string NameOf(string path) => _looks.TryGetValue(path, out var look) ? look.Name : Path.GetFileName(path);

    private void MenuForSelection()
    {
        if (Focused is not { } item || !_layers.TryGetValue(item.Monitor.Device, out var layer)) return;
        Menu(layer, item.Path, new POINT((item.Cell.Left + item.Cell.Right) / 2, (item.Cell.Top + item.Cell.Bottom) / 2));
    }

    // ------------------------------------------------------------ changing the items

    /// <summary>Only real files and folders (not This PC, the Recycle Bin…) are deleted, cut or renamed.</summary>
    private List<string> SelectedFiles() =>
        _selected.Where(p => !p.StartsWith("::", StringComparison.Ordinal) && (File.Exists(p) || Directory.Exists(p))).ToList();

    private void Delete(bool forever)
    {
        var files = SelectedFiles();
        if (files.Count == 0) return;
        if (forever)
        {
            var question = files.Count == 1 ? Loc.Format("DeleteForeverOne", NameOf(files[0])) : Loc.Format("DeleteForeverMany", files.Count);
            if (MessageBox.Show(question, "HDE", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            RecycleBin.DeleteForever(files);
        }
        else
        {
            Remember(new Undo.Recycled(RecycleBin.Recycle(files)));
        }
        _selected.Clear();
        Redraw();
        _manager.RequestPoll();
    }

    /// <summary>Renames an item (F2, or Windows' menu); undone with Ctrl+Z.</summary>
    private void Rename(string path)
    {
        if (GardenWindow.RenameItem(path) is not { } now) return;
        Remember(new Undo.Renamed(path, now));
        if (_selected.FindIndex(p => Same(p, path)) is var i and >= 0) _selected[i] = now;
        _manager.RequestPoll();
    }

    private void ToClipboard(bool cut)
    {
        var files = SelectedFiles();
        if (files.Count == 0) return;
        var list = new StringCollection();
        list.AddRange(files.ToArray());
        var data = new DataObject();
        data.SetFileDropList(list);
        // As Explorer marks them: 2 for cut (the paste moves them), 5 for copy.
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        try { Clipboard.SetDataObject(data, copy: true); }
        catch (Exception ex) { Log.Error("Putting desktop items on the clipboard failed", ex); }
    }

    /// <summary>Files on the clipboard come onto the desktop: moved if they were cut, copied otherwise.</summary>
    private void Paste()
    {
        string[] files;
        var move = false;
        try
        {
            if (!Clipboard.ContainsFileDropList()) return;
            files = Clipboard.GetFileDropList().Cast<string>().ToArray();
            if (Clipboard.GetData("Preferred DropEffect") is MemoryStream effect && effect.Length >= 4)
                move = (BitConverter.ToInt32(effect.ToArray(), 0) & 2) != 0;
        }
        catch (Exception ex)
        {
            Log.Error("Reading the clipboard failed", ex);
            return;
        }
        if (files.Length == 0) return;
        var desktop = DesktopPaths.UserDesktop;
        var outside = files.Where(f => !string.Equals(Path.GetDirectoryName(f), desktop, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (move && outside.Length == 0) return; // cut and pasted where they are: nothing to do
        // Only what lands where nothing was can be undone: a name already on the desktop is the
        // user's own file, whether the shell then replaced it or skipped it.
        var moved = Landing(outside, desktop);
        var made = Landing(files, desktop).Select(i => i.To).ToList();
        PortalDrop.Run(move ? outside : files, desktop, move ? DragDropEffects.Move : DragDropEffects.Copy);
        if (move) Remember(new Undo.Moved(moved));
        else if (outside.Length == files.Length) Remember(new Undo.Copied(made));
        if (move) try { Clipboard.Clear(); } catch (Exception) { /* as Explorer: a cut is pasted once */ }
    }

    // ------------------------------------------------------------ undo

    /// <summary>What Ctrl+Z can undo: the desktop's own changes, the latest last.</summary>
    internal abstract record Undo
    {
        public sealed record Renamed(string From, string To) : Undo;
        public sealed record Moved(List<(string From, string To)> Items) : Undo;
        public sealed record Copied(List<string> Made) : Undo;
        public sealed record Recycled(List<string> Paths) : Undo;
    }

    private readonly List<Undo> _undo = new();

    /// <summary>Nothing is at <paramref name="path"/>.</summary>
    internal static bool Free(string path) => !File.Exists(path) && !Directory.Exists(path);

    /// <summary>
    /// Where <paramref name="files"/> will land in <paramref name="folder"/>, if nothing is there yet:
    /// what a copy or move about to start can undo. Called before it starts.
    /// </summary>
    internal static List<(string From, string To)> Landing(IEnumerable<string> files, string folder) =>
        files.Select(f => (From: f, To: Path.Combine(folder, Path.GetFileName(f)))).Where(i => Free(i.To)).ToList();

    internal void Remember(Undo step)
    {
        if (step is Undo.Recycled { Paths.Count: 0 } or Undo.Moved { Items.Count: 0 } or Undo.Copied { Made.Count: 0 }) return;
        _undo.Add(step);
        if (_undo.Count > 30) _undo.RemoveAt(0);
    }

    private void UndoLast()
    {
        if (_undo.Count == 0) return;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        try
        {
            switch (step)
            {
                case Undo.Renamed r when !File.Exists(r.From) && !Directory.Exists(r.From):
                    if (Directory.Exists(r.To)) Directory.Move(r.To, r.From);
                    else if (File.Exists(r.To)) File.Move(r.To, r.From);
                    break;
                case Undo.Moved m:
                    foreach (var group in m.Items.Where(i => !Free(i.To) && Free(i.From)) // never over something made since
                                 .GroupBy(i => Path.GetDirectoryName(i.From) ?? "", StringComparer.OrdinalIgnoreCase))
                        if (group.Key.Length > 0) PortalDrop.Run(group.Select(i => i.To).ToArray(), group.Key, DragDropEffects.Move);
                    break;
                case Undo.Copied c:
                    RecycleBin.Recycle(c.Made);
                    break;
                case Undo.Recycled d:
                    foreach (var p in d.Paths) RecycleBin.Restore(p);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Undoing a change on the desktop failed", ex);
        }
        _manager.RequestPoll();
    }

    // ------------------------------------------------------------ box selection

    private List<string>? _boxBefore;

    /// <summary>
    /// A rectangle dragged on empty desktop (screen pixels, from the mouse hook): the items it touches
    /// are selected (with Ctrl, added to what was). <paramref name="done"/>: the button was released.
    /// </summary>
    public void Box(POINT a, POINT b, bool add, bool done)
    {
        var r = new RECT { Left = Math.Min(a.X, b.X), Top = Math.Min(a.Y, b.Y), Right = Math.Max(a.X, b.X) + 1, Bottom = Math.Max(a.Y, b.Y) + 1 };
        _boxBefore ??= add ? _selected.ToList() : new List<string>();
        var touched = Ordered().Where(i => i.Cell.Left < r.Right && r.Left < i.Cell.Right && i.Cell.Top < r.Bottom && r.Top < i.Cell.Bottom)
            .Select(i => i.Path).ToList();
        _selected.Clear();
        _selected.AddRange(touched);
        foreach (var p in _boxBefore) if (!_selected.Any(s => Same(s, p))) _selected.Add(p);
        Redraw();

        // Drawn on each screen it crosses (a screen without items gets a layer for the while).
        foreach (var m in _manager.Display.Monitors)
        {
            var crosses = m.Work.Left < r.Right && r.Left < m.Work.Right && m.Work.Top < r.Bottom && r.Top < m.Work.Bottom;
            if (!_layers.TryGetValue(m.Device, out var layer))
            {
                if (!crosses || done) continue;
                layer = new Layer(this, m);
                _layers[m.Device] = layer;
                layer.Draw(m, new List<Item>());
                layer.Show();
            }
            layer.ShowBox(done || !crosses ? null : r);
        }
        if (done) _boxBefore = null;
    }

    // ------------------------------------------------------------ screen readers

    /// <summary>Tells screen readers which item is selected now (the focused one).</summary>
    private void AnnounceSelection()
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.SelectionItemPatternOnElementSelected) || Focused is not { } item) return;
        if (_layers.GetValueOrDefault(item.Monitor.Device)?.CellOf(item.Path) is { } cell &&
            UIElementAutomationPeer.CreatePeerForElement(cell) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
    }

    /// <summary>An item's cell: a list item to screen readers, named and selectable.</summary>
    private sealed class ItemCell : Border
    {
        public ItemCell(LooseDesktop owner, string path)
        {
            Owner = owner;
            PathShown = path;
        }

        public LooseDesktop Owner { get; }
        public string PathShown { get; }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : FrameworkElementAutomationPeer, ISelectionItemProvider
        {
            private readonly ItemCell _cell;

            public Peer(ItemCell cell) : base(cell) => _cell = cell;

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
            protected override string GetClassNameCore() => "HdeDesktopItem";
            protected override bool IsControlElementCore() => true;
            protected override bool IsContentElementCore() => true;
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.SelectionItem ? this : base.GetPattern(pattern);

            public bool IsSelected => _cell.Owner._selected.Any(p => Same(p, _cell.PathShown));
            public IRawElementProviderSimple? SelectionContainer => null;
            public void Select() => _cell.Owner.Go(_cell.PathShown, add: false);
            public void AddToSelection() => _cell.Owner.Go(_cell.PathShown, add: true);

            public void RemoveFromSelection()
            {
                _cell.Owner._selected.RemoveAll(p => Same(p, _cell.PathShown));
                _cell.Owner.Redraw();
            }
        }
    }
}
