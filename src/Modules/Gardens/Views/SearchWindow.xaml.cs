using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Huma.Core.Answers;
using Gardens.Native;
using Gardens.Services;
using static Huma.Core.Native.NativeMethods;

namespace Gardens.Views;

/// <summary>
/// Finds anything in any garden: every tab, every desktop page, and the top level of every portal.
/// Enter opens the item; Alt+Enter shows it in its garden (switching page and tab as needed).
/// </summary>
public partial class SearchWindow : Window
{
    private const int MaxResults = 40;
    private static SearchWindow? _open;
    /// <summary>The Command Palette was chosen but isn't there: said once, then Gardens' own search just opens.</summary>
    private static bool _toldPaletteMissing;

    private readonly GardenManager _manager;
    private readonly List<GardenManager.SearchEntry> _entries;
    private bool _closing;
    /// <summary>A magic look from here is open: losing the keyboard to it doesn't close the search.</summary>
    private bool _previewing;

    /// <summary>One line in the results. Its icon arrives a moment later (looked up off the UI thread).</summary>
    public sealed class Result : System.ComponentModel.INotifyPropertyChanged
    {
        private ImageSource? _icon;

        public Result(GardenManager.SearchEntry entry, ImageSource? icon)
        {
            Entry = entry;
            _icon = icon;
        }

        /// <summary>An answer (a sum, a conversion, the web search) among the results.</summary>
        public Result(SearchAnswer answer, ImageSource icon)
        {
            Answer = answer;
            _icon = icon;
        }

        /// <summary>The desktop item; null for an answer.</summary>
        public GardenManager.SearchEntry? Entry { get; }
        public SearchAnswer? Answer { get; }
        public string Name => Entry?.Name ?? Answer!.Title;
        public string Where => Entry?.Where ?? Answer!.Subtitle;

        public ImageSource? Icon
        {
            get => _icon;
            set
            {
                _icon = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Icon)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private SearchWindow(GardenManager manager)
    {
        InitializeComponent();
        Title = Loc.Get("GardensName");
        _manager = manager;
        _entries = manager.SearchEntries();
        LoadPortalsInBackground();
        Placeholder.Text = Loc.Get("SearchPlaceholder");
        var k = manager.Config.Shortcuts;
        Hint.Text = Loc.Format("SearchHint", k.SearchOpen, k.SearchReveal, k.SearchClose, k.SearchPreview);
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (!_closing && !_previewing) Close(); }; // clicking elsewhere dismisses it
        Closing += (_, _) => _closing = true;
        Closed += (_, _) =>
        {
            _open = null;
            MemoryTrim.Soon(TimeSpan.FromSeconds(3));
        };
        Loaded += (_, _) => PlaceOnScreen();
        // Currency rates arriving while a conversion is typed: shown at once.
        SearchAnswers.Changed += OnAnswersChanged;
        Closed += (_, _) => SearchAnswers.Changed -= OnAnswersChanged;
    }

    private void OnAnswersChanged() => Dispatcher.BeginInvoke(() => { if (!_closing) OnQueryChanged(this, null!); });

    /// <summary>An answer's glyph as a picture, in the menu's text colour, for the results' icon column.</summary>
    private ImageSource GlyphImage(string glyph)
    {
        var brush = TryFindResource("Huma.MenuForeground") as Brush ?? Brushes.Gray;
        var text = new FormattedText(glyph, Loc.Culture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            20, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var drawing = new GeometryDrawing(brush, null, text.BuildGeometry(new Point(2, 2)));
        var image = new DrawingImage(new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))), drawing } });
        image.Freeze();
        return image;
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

    /// <summary>
    /// Fills in icons for results that don't have one yet. Asking the shell can be slow (network
    /// paths), so that runs on a worker thread; only the cached image lookup runs here.
    /// </summary>
    private void LoadIcons(List<Result> results)
    {
        var missing = results.Where(r => r.Entry is { } e && !_icons.ContainsKey(e.Path)).Select(r => r.Entry!.Path).Distinct().ToList();
        if (missing.Count == 0) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Task.Run(() => missing.Select(p => (Path: p, Index: ShellInfo.Describe(p.StartsWith("::", StringComparison.Ordinal) ? "shell:" + p : p).IconIndex)).ToList())
            .ContinueWith(t => Dispatcher.InvokeAsync(() =>
            {
                if (_closing || t.IsFaulted) return;
                foreach (var (path, index) in t.Result) _icons[path] = ShellInfo.Icon(index, 24, scale);
                foreach (var r in Results.Items.OfType<Result>())
                    if (r.Icon is null && r.Entry is { } entry && _icons.TryGetValue(entry.Path, out var icon)) r.Icon = icon;
            }));
    }

    /// <summary>
    /// The search: this window, or PowerToys' Command Palette on the Gardens page when that is the
    /// choice (and it and the extension are installed; this window otherwise).
    /// </summary>
    /// <param name="text">Text to start with (typed on the desktop), the caret after it.</param>
    public static void Open(GardenManager manager, string? text = null)
    {
        if (manager.Config.SearchWith == Models.SearchWith.CommandPalette && _open is null)
        {
            if (PowerToys.TryOpenCommandPalette(text)) return;
            if (!_toldPaletteMissing)
            {
                _toldPaletteMissing = true;
                GardensModule.ShowBalloon(Loc.Get("CmdPalMissing"));
            }
        }
        _open ??= new SearchWindow(manager);
        if (!_open.IsVisible) _open.Show();
        _open.Activate();
        _open.Query.Focus();
        if (string.IsNullOrEmpty(text)) return;
        _open.Query.Text = text;
        _open.Query.CaretIndex = text.Length;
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
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var selected = (Results.SelectedItem as Result)?.Entry; // kept when portal results arrive mid-typing
        Results.Items.Clear();

        // Answers first (a sum, a conversion), then names starting with the text, a word starting
        // with it, containing it; last, the web search.
        foreach (var answer in SearchAnswers.For(Query.Text)) Results.Items.Add(new Result(answer, GlyphImage(answer.Glyph)));
        var shown = SearchRanking.Rank(_entries, Query.Text, MaxResults).Select(e => new Result(e, _icons.GetValueOrDefault(e.Path))).ToList();
        foreach (var r in shown) Results.Items.Add(r);
        LoadIcons(shown);
        if (SearchAnswers.Web(Query.Text) is { } web) Results.Items.Add(new Result(web, GlyphImage(web.Glyph)));
        if (Results.Items.Count == 0) return;
        var keep = selected is null ? null : Results.Items.Cast<Result>().FirstOrDefault(r => r.Entry == selected);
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
        else if (Gestures.Matches(keys.SearchPreview, e))
        {
            if (Results.SelectedItem is Result r) Preview(r);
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
        if (r.Answer is { } answer)
        {
            if (!_closing) Close();
            answer.Run();
            return;
        }
        if (r.Entry is null) return;
        var path = r.Entry.Path.StartsWith("::", StringComparison.Ordinal) ? "shell:" + r.Entry.Path : r.Entry.Path;
        if (!_closing) Close();
        _manager.CountOpen(r.Entry.Path);
        try { Launch.Open(path); }
        catch (Exception ex) { MessageBox.Show(Loc.Format("CouldNotOpen", path, ex.Message), Loc.Get("GardensName")); }
    }

    /// <summary>A magic look at a result; the arrow keys there go through the results shown.</summary>
    private void Preview(Result r)
    {
        if (r.Entry is null) return; // an answer: nothing to look at
        var items = Results.Items.Cast<Result>().Where(x => x.Entry is not null).ToList();
        var paths = items.Select(x => x.Entry!.Path).ToList();
        var hwnd = new WindowInteropHelper(this).Handle;
        GetWindowRect(hwnd, out var rect);
        _previewing = true;
        MagicLookWindow.Show(paths, items.IndexOf(r), new POINT((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2), () =>
        {
            _previewing = false;
            if (_closing) return;
            Activate();
            Query.Focus();
        }, opened: _manager.CountOpen);
    }

    private void ShowInGarden(Result r)
    {
        if (r.Entry is null) return;
        if (!_closing) Close();
        _manager.Reveal(r.Entry.Garden, r.Entry.Tab, r.Entry.Path);
    }
}
