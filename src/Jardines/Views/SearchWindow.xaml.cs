using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Jardines.Native;
using Jardines.Services;
using static Jardines.Native.NativeMethods;

namespace Jardines.Views;

/// <summary>
/// Finds anything in any garden: every tab, every desktop page, and the top level of every portal.
/// Enter opens the item; Alt+Enter shows it in its garden (switching page and tab as needed).
/// </summary>
public partial class SearchWindow : Window
{
    private const int MaxResults = 40;
    private static SearchWindow? _open;

    private readonly GardenManager _manager;
    private readonly List<GardenManager.SearchEntry> _entries;
    private bool _closing;

    public sealed record Result(GardenManager.SearchEntry Entry, ImageSource? Icon)
    {
        public string Name => Entry.Name;
        public string Where => Entry.Where;
    }

    private SearchWindow(GardenManager manager)
    {
        InitializeComponent();
        _manager = manager;
        _entries = manager.SearchEntries();
        LoadPortalsInBackground();
        Placeholder.Text = Loc.Get("SearchPlaceholder");
        var k = manager.Config.Shortcuts;
        Hint.Text = Loc.Format("SearchHint", k.SearchOpen, k.SearchReveal, k.SearchClose);
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (!_closing) Close(); }; // clicking elsewhere dismisses it
        Closing += (_, _) => _closing = true;
        Closed += (_, _) => _open = null;
        Loaded += (_, _) => PlaceOnScreen();
    }

    /// <summary>Icons already looked up, so typing doesn't ask the shell again for the same items.</summary>
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Portal folders can be slow to list (network drives): they join the results when ready.</summary>
    private void LoadPortalsInBackground()
    {
        foreach (var (garden, folder, where) in _manager.SearchPortals())
        {
            Task.Run(() => GardenManager.ListPortal(garden, folder, where)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
            {
                if (_closing || t.IsFaulted || t.Result.Count == 0) return;
                _entries.AddRange(t.Result);
                OnQueryChanged(this, null!); // show matches from the portal too
            }));
        }
    }

    private ImageSource? IconOf(string path)
    {
        if (_icons.TryGetValue(path, out var icon)) return icon;
        var shellPath = path.StartsWith("::", StringComparison.Ordinal) ? "shell:" + path : path;
        return _icons[path] = ShellInfo.Icon(ShellInfo.Describe(shellPath).IconIndex, 32);
    }

    public static void Open(GardenManager manager)
    {
        if (_open is not null)
        {
            _open.Activate();
            _open.Query.Focus();
            return;
        }
        _open = new SearchWindow(manager);
        _open.Show();
        _open.Activate();
        _open.Query.Focus();
    }

    /// <summary>Centered horizontally, in the upper part of the monitor the mouse is on.</summary>
    private void PlaceOnScreen()
    {
        var monitor = _manager.Display.AtCursor();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(hwnd, out var r)) return;
        var x = monitor.Work.Left + (monitor.Work.Width - r.Width) / 2;
        var y = monitor.Work.Top + monitor.Work.Height / 6;
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER);
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        var q = Query.Text.Trim();
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var selected = (Results.SelectedItem as Result)?.Entry; // kept when portal results arrive mid-typing
        Results.Items.Clear();
        if (q.Length == 0) return;

        // Names starting with the text first, then a word starting with it, then containing it.
        int Score(string name)
        {
            var i = name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase);
            if (i < 0) return -1;
            if (i == 0) return 0;
            return char.IsLetterOrDigit(name[i - 1]) ? 2 : 1;
        }

        var matches = _entries
            .Select(e => (Entry: e, Score: Score(e.Name)))
            .Where(m => m.Score >= 0)
            .OrderBy(m => m.Score).ThenBy(m => m.Entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxResults);
        foreach (var (entry, _) in matches) Results.Items.Add(new Result(entry, IconOf(entry.Path)));
        if (Results.Items.Count == 0) return;
        var keep = Results.Items.Cast<Result>().FirstOrDefault(r => r.Entry == selected);
        if (keep is not null) Results.SelectedItem = keep;
        else Results.SelectedIndex = 0;
    }

    /// <summary>The search box's keys, as set in the shortcuts (Enter, Alt+Enter, Esc, ↓, ↑ by default).</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        var keys = _manager.Config.Shortcuts;
        if (Gestures.Matches(keys.SearchClose, e))
        {
            if (!_closing) Close();
        }
        else if (Gestures.Matches(keys.SearchNext, e) || Gestures.Matches(keys.SearchPrevious, e))
        {
            if (Results.Items.Count == 0) return;
            var step = Gestures.Matches(keys.SearchNext, e) ? 1 : -1;
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + step, 0, Results.Items.Count - 1);
            Results.ScrollIntoView(Results.SelectedItem);
        }
        // Checked before "open" so that a reveal shortcut that adds a key to the open one wins.
        else if (Gestures.Matches(keys.SearchReveal, e))
        {
            if (Results.SelectedItem is Result r) ShowInGarden(r);
        }
        else if (Gestures.Matches(keys.SearchOpen, e))
        {
            if (Results.SelectedItem is Result r) OpenItem(r);
        }
        else
        {
            return; // typing
        }
        e.Handled = true;
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Results.SelectedItem is Result r) OpenItem(r);
    }

    private void OpenItem(Result r)
    {
        var path = r.Entry.Path.StartsWith("::", StringComparison.Ordinal) ? "shell:" + r.Entry.Path : r.Entry.Path;
        if (!_closing) Close();
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(Loc.Format("CouldNotOpen", path, ex.Message), "Jardines"); }
    }

    private void ShowInGarden(Result r)
    {
        if (!_closing) Close();
        _manager.Reveal(r.Entry.Garden, r.Entry.Tab, r.Entry.Path);
    }
}
