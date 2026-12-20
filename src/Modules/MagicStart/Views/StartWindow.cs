using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using Huma.Core.Answers;
using MagicStart.Models;
using MagicStart.Services;

namespace MagicStart.Views;

/// <summary>
/// HUMA's Start menu: the installed apps (a list or a grid, by name or in the user's order), a
/// search box, and the account and power buttons. It appears beside the dock whose button opened it,
/// on any screen edge, or at the bottom of the screen the user works on: centred on the button, to its
/// left or to its right (<see cref="StartPlace"/>). It closes as soon as something else is clicked.
/// </summary>
internal sealed class StartWindow : Window
{
    private const string DragFormat = "HumaStartItem";
    /// <summary>Its usual size (at 100 %, with the theme's usual font size).</summary>
    private const double BaseWidth = 460, BaseHeight = 640;

    private static ControlTemplate? _flat;

    private readonly StartMenu _menu;
    private readonly TextBox _search;
    private readonly ScrollViewer _scroller;
    /// <summary>What's shown comes from the menu's memory, filled in the background when HDE starts (<see cref="StartMenu.Memory"/>): nothing to wait for.</summary>
    private Dictionary<string, ImageSource?> _icons => _menu.Memory.Icons;
    private IReadOnlyList<InstalledApp> _apps { get => _menu.Memory.Apps; set => _menu.Memory.Apps = value; }
    /// <summary>What a search looks through: the apps, with their programs' file names, and the programs found outside the Apps folder.</summary>
    private IReadOnlyList<InstalledApp> _searchable { get => _menu.Memory.Searchable; set => _menu.Memory.Searchable = value; }
    /// <summary>The Command Palette's extensions' commands (through HUMA's palette bridge), when the setting has them searched.</summary>
    private IReadOnlyList<BridgeItem> _palette = Array.Empty<BridgeItem>();
    /// <summary>The folder open in place; null: the top level.</summary>
    private string? _folder;
    /// <summary>What's shown at the top level, in order (headings included).</summary>
    private List<StartEntry> _shown = new();
    /// <summary>The letters to jump to are shown instead of the apps, opened from this heading; null: they aren't.</summary>
    private string? _lettersFrom;
    private bool _closing;

    public StartWindow(StartMenu menu)
    {
        _menu = menu;
        Title = "HUMA Start";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        SetResourceReference(FontFamilyProperty, "Huma.FontFamily");
        SetResourceReference(FontSizeProperty, "Huma.FontSize");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");

        _search = new TextBox { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 6, 8, 6), VerticalContentAlignment = VerticalAlignment.Center };
        // In the theme's colours and the decor's box (not Windows' white one, also in the dark theme).
        _search.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        _search.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        _search.SetResourceReference(TextBox.CaretBrushProperty, "Huma.MenuForeground");
        _search.SetResourceReference(BorderBrushProperty, "Huma.InputBorder");
        _search.SetResourceReference(TemplateProperty, "Huma.T.TextBox");
        _search.TextChanged += (_, _) => Fill();
        _search.PreviewKeyDown += OnSearchKey;
        var placeholder = new TextBlock { Text = Loc.Get("StartSearchHint"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
        _search.TextChanged += (_, _) => placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searchBox = new Grid { Children = { _search, placeholder } };

        var view = Flat(new TextBlock { Text = Loc.Get("StartView") + "  \uE70D", FontFamily = new FontFamily("Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets") }, Loc.Get("StartViewTip"));
        view.Padding = new Thickness(10, 6, 10, 6);
        view.Click += (_, _) => OpenMenu(ViewMenu(), view);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(view, Dock.Right);
        top.Children.Add(view);
        top.Children.Add(searchBox);

        // The theme's own scroll bar, not Windows' light one.
        var controls = new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") };
        _scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _scroller.Resources.Add(typeof(ScrollBar), controls[typeof(ScrollBar)]);
        _scroller.AllowDrop = true;
        _scroller.ScrollChanged += (_, e) =>
        {
            if (e.ViewportWidthChange != 0) FitGrid();
        };
        _scroller.DragOver += OnDragOver;
        _scroller.Drop += OnDrop;

        var bottom = Bottom();
        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        body.Children.Add(top);
        body.Children.Add(bottom);
        body.Children.Add(_scroller);

        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(14), Child = body };
        frame.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        frame.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        frame.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerPopup");
        Content = frame;

        PreviewKeyDown += OnKey;
        PreviewTextInput += OnText;
        Deactivated += (_, _) => Dismiss();
        // Currency rates arriving while a conversion is typed: shown at once. Followed only while Start is on screen.
        IsVisibleChanged += (_, e) =>
        {
            SearchAnswers.Changed -= OnAnswersChanged;
            if (e.NewValue is true) SearchAnswers.Changed += OnAnswersChanged;
        };
    }

    private void OnAnswersChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (IsVisible && _search.Text.Trim().Length > 0) Fill();
    });

    // ------------------------------------------------------------ showing

    /// <summary>Shows it beside <paramref name="origin"/> (a dock's start button) or, without one, at the bottom of the screen in front.</summary>
    public void Present(ActionOrigin? origin)
    {
        _closing = false;
        _folder = null;
        _lettersFrom = null;
        _search.Text = "";
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var setup = DisplaySetup.Current();
        MonitorInfo screen;
        if (origin is { } o) screen = setup.FromRect(Pixels(o.Bounds));
        else
        {
            NativeMethods.GetWindowRect(NativeMethods.GetForegroundWindow(), out var front);
            screen = front.Right > front.Left ? setup.FromRect(front) : setup.AtCursor();
        }
        var work = screen.Work;
        var size = _menu.Settings.SizePercent / 100.0 * Theme.FontSize / ThemeSpec.DefaultFontSize;
        var gap = 8 * screen.Scale;
        var width = Math.Min(BaseWidth * size * screen.Scale, work.Right - work.Left - 2 * gap);
        var height = Math.Min(BaseHeight * size * screen.Scale, work.Bottom - work.Top - 2 * gap);
        var (x, y) = Spot(_menu.Settings.Place, origin, work, width, height, gap);
        // Moved onto its screen first, so WPF knows that screen's scale before the size is set.
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, (int)x, (int)y, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
        Width = width / screen.Scale;
        Height = height / screen.Scale;
        Fill();
        Show();
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, (int)x, (int)y, (int)width, (int)height, 0x0004 | 0x0010);
        Activate();
        NativeMethods.SetForegroundWindow(hwnd);
        _search.Focus();
        _ = Refresh();
    }

    /// <summary>
    /// Its top-left corner, in pixels: beside the button, away from the edge it's on, and along that
    /// edge centred on the button, to its left (up, on a side edge) or to its right (down). Without a
    /// button: at the bottom of the screen, in the middle or at that side. Always inside the work area.
    /// </summary>
    internal static (double X, double Y) Spot(StartPlace place, ActionOrigin? origin, NativeMethods.RECT work, double width, double height, double gap)
    {
        var edge = origin?.Edge ?? Dock.Bottom;
        var at = origin?.Bounds ?? new Rect(place switch { StartPlace.Left => work.Left + gap + width, StartPlace.Right => work.Right - gap - width, _ => (work.Left + work.Right) / 2.0 }, work.Bottom, 0, 0);
        var x = edge switch
        {
            Dock.Left => at.Right + gap,
            Dock.Right => at.Left - gap - width,
            _ => place switch { StartPlace.Center => at.Left + (at.Width - width) / 2, StartPlace.Left => at.Right - width, _ => at.Left },
        };
        var y = edge switch
        {
            Dock.Top => at.Bottom + gap,
            Dock.Bottom => at.Top - gap - height,
            _ => place switch { StartPlace.Center => at.Top + (at.Height - height) / 2, StartPlace.Left => at.Bottom - height, _ => at.Top },
        };
        return (Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - gap - width)),
            Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - gap - height)));
    }

    /// <summary>
    /// Reads everything Start shows and makes its first page once, off the screen: the apps, their
    /// icons and what a search looks through stay in the menu's memory, so it opens at once.
    /// </summary>
    public async Task Warm()
    {
        await Refresh();
        if (Content is UIElement content)
        {
            content.Measure(new Size(BaseWidth, BaseHeight));
            content.Arrange(new Rect(0, 0, BaseWidth, BaseHeight));
        }
        await Task.WhenAll(_loading.ToArray());
    }

    /// <summary>The icons being read (for <see cref="Warm"/>).</summary>
    private readonly List<Task> _loading = new();

    private static NativeMethods.RECT Pixels(Rect r) => new() { Left = (int)r.Left, Top = (int)r.Top, Right = (int)Math.Max(r.Left + 1, r.Right), Bottom = (int)Math.Max(r.Top + 1, r.Bottom) };

    /// <summary>Reads the apps again (one may have been installed); shown again if anything changed.</summary>
    private async Task Refresh()
    {
        var apps = await InstalledApps.ReadAsync();
        if (apps.Count == 0) return; // couldn't be read: what's there stays
        var changed = StartList.Track(_menu.Settings, apps);
        var same = apps.Count == _apps.Count && apps.Select(a => (a.Id, a.Name, a.Folder)).SequenceEqual(_apps.Select(a => (a.Id, a.Name, a.Folder)));
        _apps = apps;
        if (!same) _menu.Memory.KeepOnly(apps);
        if (changed) _menu.Save();
        if (!same || changed) Fill();
        var searchable = await InstalledApps.SearchableAsync(apps);
        var more = searchable.Count != _searchable.Count;
        _searchable = searchable;
        _paletteLoading = null; // asked again at the next search (kept a minute by HUMA)
        if (more && _search.Text.Trim().Length > 0) Fill();
    }

    /// <summary>Closes it (the menu decides whether it's let go or kept ready).</summary>
    /// <summary>Types <paramref name="text"/> in the search box (its results show).</summary>
    public void Type(string text)
    {
        _search.Text = text;
        _search.CaretIndex = text.Length;
        _search.Focus();
    }

    public void Dismiss()
    {
        if (_closing || !IsVisible) return;
        _closing = true;
        _menu.Dismissed(this);
    }

    // ------------------------------------------------------------ contents

    /// <summary>Shows the search's results, the open folder, or the apps.</summary>
    private void Fill()
    {
        var grid = _menu.Settings.View == StartView.Grid;
        var panel = new StackPanel();
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Contained);
        if (_search.Text.Trim().Length > 0 || _menu.Settings.Order != StartOrder.Alphabetical) _lettersFrom = null;
        if (_search.Text.Trim().Length > 0) FillResults(panel, grid);
        else if (_lettersFrom is not null) FillLetters(panel);
        else if (_folder is { } name && _apps.Count > 0 && Items().OfType<StartFolder>().FirstOrDefault(f => f.Name == name) is { } folder)
        {
            var back = Flat(new TextBlock { Text = "←  " + folder.Name, FontWeight = FontWeights.SemiBold }, Loc.Get("StartBack"));
            back.Click += (_, _) => OpenFolder(null);
            Describe(back, Loc.Get("StartBack"), "back");
            back.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(back);
            AddItems(panel, folder.Apps, grid, top: false);
        }
        else
        {
            _folder = null;
            var items = Items();
            _shown = _menu.Settings.Order == StartOrder.Alphabetical
                ? StartList.Alphabetical(items, Loc.Get("StartAll"))
                : StartList.UserDefined(items, _menu.Settings.UserOrder);
            if (_apps.Count == 0) panel.Children.Add(Note(Loc.Get("StartLoading")));
            AddItems(panel, _shown, grid, top: true);
        }
        _scroller.Content = panel;
        _scroller.ScrollToTop();
        FitGrid();
    }

    /// <summary>A grid's cells share the width out evenly, as many to a row as fit.</summary>
    private void FitGrid()
    {
        if (_scroller.Content is not Panel panel) return;
        var width = _scroller.ViewportWidth > 0 ? _scroller.ViewportWidth : _scroller.ActualWidth - SystemParameters.VerticalScrollBarWidth;
        if (width <= 0) return;
        var smallest = Theme.Scaled(92) + 4;
        var cell = width / Math.Max(1, Math.Floor(width / smallest));
        foreach (var wrap in panel.Children.OfType<WrapPanel>()) wrap.ItemWidth = Math.Floor(cell);
    }

    private List<StartEntry> Items() => StartList.Items(_apps, _menu.Settings.NewApps);

    /// <summary>The entries, a heading starting a new block (a new row of icons in a grid).</summary>
    private void AddItems(Panel panel, IEnumerable<StartEntry> entries, bool grid, bool top)
    {
        Panel? block = null;
        foreach (var entry in entries)
        {
            if (entry is StartHeading heading)
            {
                // A letter (not "All") opens the letters to jump to.
                panel.Children.Add(ReferenceEquals(entry, _shown[0]) ? Heading(heading.Text) : LetterHeading(heading));
                block = null;
                continue;
            }
            if (block is null)
            {
                block = grid ? new WrapPanel() : new StackPanel();
                panel.Children.Add(block);
            }
            var view = entry switch
            {
                StartFolder f => FolderView(f, grid),
                StartApp a => AppView(a, grid),
                _ => null,
            };
            if (view is null) continue;
            if (top && _menu.Settings.Order == StartOrder.UserDefined) Draggable(view, entry.Key);
            block.Children.Add(view);
        }
    }

    /// <summary>
    /// Windows' settings by task, read the first time a search needs them (while this window lives):
    /// with their English names too when Windows is in another language.
    /// </summary>
    private IReadOnlyList<WindowsSetting>? _settings;
    private Task? _settingsLoading;

    private async Task LoadSettingsAsync()
    {
        try
        {
            _settings = await InstalledApps.ReadSettingsAsync();
            if (_search.Text.Trim().Length > 0) Fill();
        }
        catch (Exception ex)
        {
            Log.Error("Loading Start settings failed", ex);
        }
        finally
        {
            _settingsLoading = null;
        }
    }
    private CancellationTokenSource? _fileSearch;
    private readonly System.Windows.Threading.DispatcherTimer _fileDelay = new() { Interval = TimeSpan.FromMilliseconds(220) };

    /// <summary>The search's results: apps, then settings, files and HUMA's actions.</summary>
    private void FillResults(Panel panel, bool grid)
    {
        var query = _search.Text.Trim();
        // Answers first: a sum's result, a conversion (Enter copies it, as the first result).
        var answers = SearchAnswers.For(query);
        if (answers.Count > 0)
        {
            panel.Children.Add(Heading(Loc.Get("StartAnswer")));
            var list = new StackPanel();
            foreach (var answer in answers) list.Children.Add(ResultRow("answer", Glyph(answer.Glyph, 20), answer.Title, answer.Run, answer.Subtitle));
            panel.Children.Add(list);
        }
        var apps = StartList.Find(_searchable.Count >= _apps.Count ? _searchable : _apps, query, _menu.Settings.Launches);
        var newApps = _menu.Settings.NewApps;
        if (apps.Count > 0)
        {
            panel.Children.Add(Heading(Loc.Get("StartApps")));
            AddItems(panel, apps.Select(a => (StartEntry)new StartApp(a, newApps.Contains(a.Id))), grid, top: false);
        }

        if (_settings is null)
        {
            _settingsLoading ??= LoadSettingsAsync();
        }
        var settings = _settings is null ? new List<WindowsSetting>() : StartList.Find(_settings, s => s.Name, query, english: s => s.English).Take(6).ToList();
        if (settings.Count > 0)
        {
            panel.Children.Add(Heading(Loc.Get("StartSettings")));
            var list = new StackPanel();
            foreach (var setting in settings)
            {
                // Found by its English name: that shown under it, so it's clear why it's here.
                var english = setting.English is { } en && !StartList.Matches(setting.Name, query) ? en : null;
                list.Children.Add(ResultRow("setting", Glyph("\uE713", 20), setting.Name, () => Launch.OpenItem(setting.Item), english));
            }
            panel.Children.Add(list);
        }

        // Files: from Windows Search's index, once typing pauses; they fill in when found.
        var files = new StackPanel();
        panel.Children.Add(files);
        _fileSearch?.Cancel();
        _fileDelay.Stop();
        _fileDelay.Tick -= OnFileDelay;
        _fileDelay.Tick += OnFileDelay;
        _fileDelay.Tag = (query, files);
        _fileDelay.Start();

        // HUMA's: every module's commands, the settings' sections, docks' tabs and widgets, radial
        // menus, garden pages, virtual desktops (the same as HUMA's page in the Command Palette).
        var actions = HumaSearch.Find(query, 40).Where(f => !f.Id.StartsWith("command:start.", StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
        if (actions.Count > 0)
        {
            panel.Children.Add(Heading(Loc.Get("StartActions")));
            var list = new StackPanel();
            foreach (var found in actions)
            {
                var item = HumaSearchServer.ToItem(found);
                list.Children.Add(ResultRow("action", Glyph(item.Glyph, 20), found.Title, found.Run, item.Subtitle));
            }
            panel.Children.Add(list);
        }
        // The Command Palette's extensions': their commands now, what their fallbacks offer once typing pauses.
        // Asked the first time something is typed, not when Start opens: that starts their programs.
        if (_menu.Settings.PaletteExtensions && _paletteLoading is null && PaletteExtensions.Available) _paletteLoading = LoadPalette();
        var palette = new StackPanel();
        var commands = _menu.Settings.PaletteExtensions
            ? StartList.Find(_palette, i => i.Title, query, i => i.Subtitle).Take(6).ToList()
            : new List<BridgeItem>();
        if (commands.Count > 0)
        {
            palette.Children.Add(Heading(Loc.Get("StartPalette")));
            foreach (var item in commands) palette.Children.Add(PaletteRow(item, query));
        }
        panel.Children.Add(palette);
        _paletteResults = (query, palette, commands.Select(c => c.Title).ToHashSet(StringComparer.CurrentCultureIgnoreCase));
        if (answers.Count == 0 && apps.Count == 0 && settings.Count == 0 && actions.Count == 0 && commands.Count == 0) panel.Children.Add(_nothingFound = Note(Loc.Format("StartNothingFound", query)));
        // Last (files and extensions' results fill in above it): the web address typed, or the words searched for on the web.
        if (SearchAnswers.Web(query) is { } web) panel.Children.Add(ResultRow("web", Glyph(web.Glyph, 20), web.Title, web.Run, web.Subtitle));
    }

    /// <summary>"Nothing found" as shown, taken away when results come in later.</summary>
    private FrameworkElement? _nothingFound;

    private void RemoveNothingFound()
    {
        if (_nothingFound?.Parent is Panel parent) parent.Children.Remove(_nothingFound);
        _nothingFound = null;
    }

    private Task? _paletteLoading;

    private async Task LoadPalette()
    {
        var palette = await PaletteExtensions.ListAsync(Theme.IsDark);
        var changed = palette.Count != _palette.Count;
        _palette = palette;
        if (changed && _search.Text.Trim().Length > 0) Fill();
    }

    /// <summary>Where the extensions' fallback results go for the search shown: its text, its list, and the titles already in it.</summary>
    private (string Query, StackPanel List, HashSet<string> Shown)? _paletteResults;

    /// <summary>What the extensions' fallback commands offer for the text, added under their commands (if it's still the search shown).</summary>
    private async Task AddPaletteFallbacks(string query)
    {
        if (!_menu.Settings.PaletteExtensions || !PaletteExtensions.Available) return;
        var found = await PaletteExtensions.FallbacksAsync(query, Theme.IsDark);
        if (_paletteResults is not { } shown || shown.Query != query || _search.Text.Trim() != query) return;
        var added = false;
        foreach (var item in found.Where(f => shown.Shown.Add(f.Title)).Take(6))
        {
            if (shown.List.Children.Count == 0) shown.List.Children.Add(Heading(Loc.Get("StartPalette")));
            shown.List.Children.Add(PaletteRow(item, query));
            added = true;
        }
        if (added) RemoveNothingFound();
    }

    /// <summary>An extension's command: its icon, title, and the extension (and what it says of itself); a click runs it.</summary>
    private Button PaletteRow(BridgeItem item, string query)
    {
        FrameworkElement icon = item.Glyph is { Length: > 0 } glyph ? Glyph(glyph, 20) : new Image { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        if (icon is Image image && LocalFile.Find(item.IconPath) is { } path) // another program says where: only a file on this PC
        {
            try
            {
                var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
                image.Source = extension is ".exe" or ".dll"
                    ? ShellInfo.Icon(ShellInfo.Describe(path).IconIndex, 20, VisualTreeHelper.GetDpi(this).DpiScaleX)
                    : new System.Windows.Media.Imaging.BitmapImage(new Uri(path));
            }
            catch (Exception) { /* no icon: the space stays */ }
        }
        var detail = item.Subtitle.Length > 0 && item.Subtitle != item.Title ? item.Extension + " · " + item.Subtitle : item.Extension;
        return ResultRow("palette", icon, item.Title, () => _ = PaletteExtensions.RunAsync(item, query), detail);
    }

    private async void OnFileDelay(object? sender, EventArgs e)
    {
        _fileDelay.Stop();
        if (_fileDelay.Tag is not (string query, StackPanel files)) return;
        _ = AddPaletteFallbacks(query);
        var cancel = new CancellationTokenSource();
        _fileSearch = cancel;
        IReadOnlyList<FileSearch.Found> found;
        try { found = await FileSearch.FindAsync(query, 8, cancel.Token); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested || _search.Text.Trim() != query || found.Count == 0) return;
        files.Children.Add(Heading(Loc.Get("StartFiles")));
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var file in found)
        {
            var icon = new Image { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
            try { icon.Source = ShellInfo.Icon(ShellInfo.Describe(file.Path).IconIndex, 28, scale); }
            catch (Exception) { /* no icon: the space stays */ }
            var row = ResultRow("file", icon, file.Name, () => Launch.Open(file.Path), System.IO.Path.GetDirectoryName(file.Path));
            row.MouseRightButtonUp += (_, args) =>
            {
                args.Handled = true;
                var menu = new ContextMenu();
                Add(menu, Loc.Get("StartOpen"), () => { Dismiss(); Launch.Open(file.Path); });
                Add(menu, Loc.Get("StartFileLocation"), () => { Dismiss(); Launch.Explorer($"/select,\"{file.Path}\""); });
                OpenMenu(menu, row);
            };
            files.Children.Add(row);
        }
    }

    /// <summary>A search result's row: its icon and name (and where it is, for files); a click runs it and closes Start.</summary>
    private Button ResultRow(string kind, FrameworkElement icon, string name, Action run, string? detail = null)
    {
        var row = Flat(Row(icon, name, null, detail), detail is null ? null : name + "\n" + detail);
        System.Windows.Automation.AutomationProperties.SetName(row, name);
        System.Windows.Automation.AutomationProperties.SetAutomationId(row, kind);
        row.Click += (_, _) =>
        {
            Dismiss();
            try { run(); }
            catch (Exception ex) { Log.Error($"Opening a search result from Start failed", ex); }
        };
        return row;
    }


    private FrameworkElement Heading(string text)
    {
        var heading = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 10, 0, 4) };
        heading.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHeading");
        return heading;
    }

    /// <summary>A letter's heading among the apps: a click shows every letter, to jump to one.</summary>
    private Button LetterHeading(StartHeading heading)
    {
        var text = new TextBlock { Text = heading.Text, FontWeight = FontWeights.SemiBold };
        text.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHeading");
        var button = Flat(text, Loc.Get("StartLetters"));
        button.Tag = heading;
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 6, 0, 2);
        button.Padding = new Thickness(8, 4, 12, 4);
        Describe(button, heading.Text, heading.Key);
        System.Windows.Automation.AutomationProperties.SetHelpText(button, Loc.Get("StartLetters"));
        button.Click += (_, _) => ShowLetters(heading.Text);
        return button;
    }

    /// <summary>Every letter in a grid, as Windows' Start has them; those with no apps are dimmed.</summary>
    private void FillLetters(Panel panel)
    {
        var back = Flat(new TextBlock { Text = "\uE76B   " + Loc.Get("StartLettersBack"), FontFamily = new FontFamily("Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets") }, Loc.Get("StartBack"));
        back.Padding = new Thickness(10, 6, 10, 6);
        back.VerticalAlignment = VerticalAlignment.Center;
        back.Margin = new Thickness(0, 6, 0, 0); // level with the heading, which has more room above
        Describe(back, Loc.Get("StartBack"), "back");
        back.Click += (_, _) => JumpTo(_lettersFrom);
        var top = new DockPanel();
        DockPanel.SetDock(back, Dock.Right);
        top.Children.Add(back);
        top.Children.Add(Heading(Loc.Get("StartAll")));
        panel.Children.Add(top);

        var letters = new UniformGrid { Columns = 4, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 8) };
        var size = Theme.Scaled(48);
        foreach (var (letter, any) in StartList.Letters(Items()))
        {
            var text = new TextBlock { Text = letter, FontSize = Theme.Scaled(17) };
            if (!any) text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
            var button = Flat(text, null);
            button.Width = button.Height = size;
            button.Margin = new Thickness(2);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.IsEnabled = any;
            button.Tag = letter;
            Describe(button, letter, "letter:" + letter);
            button.Click += (_, _) => JumpTo(letter);
            letters.Children.Add(button);
        }
        panel.Children.Add(letters);
    }

    private void ShowLetters(string from)
    {
        _lettersFrom = from;
        Fill();
        Dispatcher.BeginInvoke(() => FindButton(_scroller.Content as DependencyObject, b => b.Tag is string letter && letter == from)?.Focus(),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Back to the apps, the letter's heading at the top.</summary>
    private void JumpTo(string? letter)
    {
        _lettersFrom = null;
        Fill();
        _scroller.UpdateLayout();
        if (_scroller.Content is not Panel panel || FindButton(panel, b => b.Tag is StartHeading h && h.Text == letter) is not { } heading) return;
        heading.Focus(); // the arrows go on from here
        _scroller.ScrollToVerticalOffset(heading.TranslatePoint(new Point(), panel).Y - heading.Margin.Top);
    }

    private static FrameworkElement Note(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
        return note;
    }

    private int IconSize(bool grid) => grid ? 40 : 28;

    private Button AppView(StartApp app, bool grid)
    {
        var icon = AppIcon(app.App.Id, IconSize(grid));
        var mark = app.IsNew ? Loc.Get("StartNew") : null;
        var button = grid ? Flat(Cell(icon, app.App.Name, mark), app.App.Name) : Flat(Row(icon, app.App.Name, mark), null);
        Describe(button, app.App.Name, app.Key);
        button.Click += (_, _) => Open(app.App, elevated: false);
        button.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(AppMenu(app.App), button);
        };
        button.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            OpenMenu(AppMenu(app.App), button);
        };
        return button;
    }

    private Button FolderView(StartFolder folder, bool grid)
    {
        // A tile with its first apps' icons, small, as a folder in Windows' Start shows them.
        var size = IconSize(grid);
        var inner = size - 6;
        var tiles = new UniformGrid { Rows = 2, Columns = 2, Width = inner, Height = inner };
        foreach (var app in folder.Apps.Take(4))
        {
            var small = AppIcon(app.App.Id, inner / 2 - 2);
            small.Margin = new Thickness(1);
            tiles.Children.Add(small);
        }
        var tile = new Border { Width = size, Height = size, Padding = new Thickness(3), Child = tiles, VerticalAlignment = VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, "Huma.MenuSeparator");
        tile.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerSmall");
        var mark = folder.IsNew ? Loc.Get("StartNew") : null;
        var count = folder.Apps.Count == 1 ? Loc.Get("StartFolderOneApp") : Loc.Format("StartFolderApps", folder.Apps.Count);
        var button = grid ? Flat(Cell(tile, folder.Name, mark), folder.Name) : Flat(Row(tile, folder.Name, mark, count), null);
        Describe(button, folder.Name, folder.Key);
        button.Click += (_, _) => OpenFolder(folder.Name);
        return button;
    }

    /// <summary>What screen readers (and UI Automation) call it.</summary>
    private static void Describe(Button button, string name, string key)
    {
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        System.Windows.Automation.AutomationProperties.SetAutomationId(button, key);
    }

    private void OpenFolder(string? name)
    {
        _folder = name;
        Fill();
        Dispatcher.BeginInvoke(() =>
        {
            if (_scroller.Content is Panel panel) panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A list row: the icon, then the name with New (or how many apps a folder has) under it.</summary>
    private static FrameworkElement Row(FrameworkElement icon, string name, string? mark, string? detail = null)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        if (Mark(mark) is { } m) text.Children.Add(m);
        else if (detail is not null)
        {
            var d = new TextBlock { Text = detail };
            d.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
            d.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeSmall");
            text.Children.Add(d);
        }
        var row = new DockPanel { Margin = new Thickness(6, 4, 6, 4) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        return row;
    }

    /// <summary>A grid cell: the icon, the name under it (two lines at most, then "…"), New under that.</summary>
    private FrameworkElement Cell(FrameworkElement icon, string name, string? mark)
    {
        var width = Theme.Scaled(92);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var label = new TextBlock
        {
            Text = name, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0),
        };
        label.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeSmall");
        label.MaxHeight = Theme.Scaled(11) * 1.34 * 2 + 1; // two lines
        var cell = new StackPanel { Width = width, Margin = new Thickness(2, 6, 2, 6), HorizontalAlignment = HorizontalAlignment.Center };
        cell.Children.Add(icon);
        cell.Children.Add(label);
        if (Mark(mark) is { } m)
        {
            m.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(m);
        }
        return cell;
    }

    private static TextBlock? Mark(string? mark)
    {
        if (mark is null) return null;
        var text = new TextBlock { Text = mark, FontWeight = FontWeights.SemiBold };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Accent");
        text.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeSmall");
        return text;
    }

    /// <summary>The app's icon: empty at first, filled in when the shell has made it.</summary>
    private FrameworkElement AppIcon(string id, int size)
    {
        var image = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        // Asked at an icon size programs ship (an in-between size can come back as a smaller
        // icon with room around it), then scaled down here.
        var needed = (int)Math.Ceiling(size * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var pixels = new[] { 16, 24, 32, 48, 64, 96, 128, 256 }.FirstOrDefault(p => p >= needed, 256);
        var key = id + "|" + pixels;
        if (_icons.TryGetValue(key, out var known)) image.Source = known;
        else
        {
            _loading.RemoveAll(t => t.IsCompleted);
            _loading.Add(InstalledApps.IconAsync(id, pixels).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result is null) return; // asked again the next time it shows
                _icons[key] = t.Result;
                image.Source = t.Result;
            }, TaskScheduler.FromCurrentSynchronizationContext()));
        }
        return image;
    }

    private static TextBlock Glyph(string glyph, double size) => new()
    {
        Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size,
        Width = size + 8, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A flat button: no frame, the theme's highlight under the pointer or the keyboard.</summary>
    private static Button Flat(object content, string? tip)
    {
        _flat ??= (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
            "<Border x:Name='b' Background='Transparent' CornerRadius='{DynamicResource Huma.CornerSmall}' Padding='{TemplateBinding Padding}'>" +
            "<ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Huma.MenuHighlight}'/></Trigger>" +
            "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Huma.MenuHighlight}'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>");
        var button = new Button
        {
            Template = _flat, Content = content, ToolTip = tip, Padding = new Thickness(0), Cursor = Cursors.Arrow,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, FocusVisualStyle = null,
        };
        button.SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        return button;
    }

    // ------------------------------------------------------------ opening apps

    private void Open(InstalledApp app, bool elevated)
    {
        Dismiss();
        StartList.Opened(_menu.Settings, app.Id);
        StartList.Launched(_menu.Settings, app.Id);
        _menu.Save();
        if (elevated) HumaActions.Run(new HumaAction { Kind = HumaActionKind.Open, Target = app.Shortcut ?? app.OpenPath }, elevated: true);
        else HumaActions.Run(new HumaAction { Kind = HumaActionKind.Open, Target = app.OpenPath });
    }

    private ContextMenu AppMenu(InstalledApp app)
    {
        var menu = new ContextMenu();
        Add(menu, Loc.Get("StartOpen"), () => Open(app, elevated: false));
        if (!app.Packaged && (app.Shortcut ?? app.Program) is not null) Add(menu, Loc.Get("StartRunAsAdmin"), () => Open(app, elevated: true));
        if ((app.Shortcut ?? app.Program) is { } shortcut)
            Add(menu, Loc.Get("StartFileLocation"), () =>
            {
                Dismiss();
                Launch.Explorer($"/select,\"{shortcut}\"");
            });
        if (_menu.Settings.Order == StartOrder.UserDefined && _folder is null && _search.Text.Length == 0)
            Add(menu, Loc.Get("StartMoveToTop"), () =>
            {
                StartList.Move(_menu.Settings, _shown, TopKey(app), 0);
                _menu.Save();
                Fill();
            });
        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("StartUninstall"), () =>
        {
            Dismiss();
            // Packaged apps: their page in Settings, which has Uninstall; programs: Windows' list of them.
            if (app.Packaged) Launch.Open("ms-settings:appsfeatures-app?" + app.Id[..app.Id.IndexOf('!')]);
            else HumaActions.Run(new HumaAction { Kind = HumaActionKind.Run, Target = System.IO.Path.Combine(Environment.SystemDirectory, "control.exe"), Arguments = "appwiz.cpl" });
        });
        return menu;
    }

    /// <summary>What's moved when an app is moved in the user's order: its folder if it's in one.</summary>
    private static string TopKey(InstalledApp app) => app.Folder is { } folder ? StartList.FolderPrefix + folder : app.Id;

    private ContextMenu ViewMenu()
    {
        var menu = new ContextMenu();
        var s = _menu.Settings;
        Check(menu, Loc.Get("StartViewList"), s.View == StartView.List, () => s.View = StartView.List);
        Check(menu, Loc.Get("StartViewGrid"), s.View == StartView.Grid, () => s.View = StartView.Grid);
        menu.Items.Add(new Separator());
        Check(menu, Loc.Get("StartOrderName"), s.Order == StartOrder.Alphabetical, () => s.Order = StartOrder.Alphabetical);
        Check(menu, Loc.Get("StartOrderUser"), s.Order == StartOrder.UserDefined, () => s.Order = StartOrder.UserDefined);
        return menu;

        void Check(ContextMenu m, string text, bool on, Action set)
        {
            var item = new MenuItem { Header = text, IsCheckable = true, IsChecked = on };
            item.Click += (_, _) =>
            {
                set();
                _menu.Save();
                Fill();
            };
            m.Items.Add(item);
        }
    }

    private static void Add(ItemsControl menu, string text, Action action)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private static void OpenMenu(ContextMenu menu, FrameworkElement at)
    {
        menu.PlacementTarget = at;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------ the bottom row

    private FrameworkElement Bottom()
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        var picture = Account.Picture((int)Math.Ceiling(32 * 2.0));
        FrameworkElement face = picture is not null
            ? new Ellipse { Width = 32, Height = 32, Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill } }
            : Glyph("\uE77B", 20);
        var name = new TextBlock { Text = Account.Name(), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 180 };
        var account = Flat(new StackPanel { Orientation = Orientation.Horizontal, Children = { face, name }, Margin = new Thickness(6, 4, 10, 4) }, Loc.Get("StartAccount"));
        account.Click += (_, _) => OpenMenu(AccountMenu(), account);
        DockPanel.SetDock(account, Dock.Left);
        row.Children.Add(account);

        var power = Corner("\uE7E8", Loc.Get("StartPower"));
        power.Click += (_, _) => OpenMenu(PowerMenu(), power);
        foreach (var button in new[]
        {
            power,
            Corner("\uE713", Loc.Get("StartWindowsSettings"), () => Launch.Open("ms-settings:")),
            Corner("\uEC50", Loc.Get("StartFileManager"), () => Launch.Explorer("")),
            Corner("\uE771", Loc.Get("StartHumaSettings"), () => HumaSettings.Open()),
        })
        {
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        return row;

        Button Corner(string glyph, string tip, Action? run = null)
        {
            var button = Flat(Glyph(glyph, 16), tip);
            button.Padding = new Thickness(6, 8, 6, 8);
            if (run is not null)
                button.Click += (_, _) =>
                {
                    Dismiss();
                    try { run(); }
                    catch (Exception ex) { Log.Error($"{tip} from Start failed", ex); }
                };
            return button;
        }
    }

    private ContextMenu AccountMenu()
    {
        var menu = new ContextMenu();
        Add(menu, Loc.Get("StartAccountSettings"), () => { Dismiss(); Launch.Open("ms-settings:accounts"); });
        menu.Items.Add(new Separator());
        Add(menu, Loc.Get("StartLock"), () => { Dismiss(); Power.Lock(); });
        Add(menu, Loc.Get("StartSignOut"), () => { Dismiss(); Power.SignOut(); });
        Add(menu, Loc.Get("StartSwitchUser"), () => { Dismiss(); Power.SwitchUser(); });
        return menu;
    }

    private ContextMenu PowerMenu()
    {
        var menu = new ContextMenu();
        Add(menu, Loc.Get("StartSleep"), () => { Dismiss(); Power.Sleep(); });
        if (Power.CanHibernate) Add(menu, Loc.Get("StartHibernate"), () => { Dismiss(); Power.Hibernate(); });
        Add(menu, Loc.Get("StartShutDown"), () => { Dismiss(); Power.ShutDown(); });
        Add(menu, Loc.Get("StartRestart"), () => { Dismiss(); Power.Restart(); });
        return menu;
    }

    // ------------------------------------------------------------ keys

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (_search.Text.Length > 0) _search.Text = "";
        else if (_lettersFrom is not null) JumpTo(_lettersFrom);
        else if (_folder is not null) OpenFolder(null);
        else Dismiss();
    }

    /// <summary>Typing anywhere in it searches.</summary>
    private void OnText(object sender, TextCompositionEventArgs e)
    {
        if (_search.IsKeyboardFocusWithin || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        e.Handled = true;
        _search.Focus();
        _search.Text += e.Text;
        _search.CaretIndex = _search.Text.Length;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                e.Handled = true;
                // The first app, not the heading above it.
                FindButton(_scroller.Content as DependencyObject, b => b.IsEnabled && b.Tag is not StartHeading)?.Focus();
                break;
            case Key.Enter when _search.Text.Trim().Length > 0:
                // The first result.
                e.Handled = true;
                if (FindButton(_scroller.Content as DependencyObject, _ => true) is { } first) first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                break;
        }
    }

    /// <summary>The first button, in the order shown, that is what's looked for.</summary>
    private static Button? FindButton(DependencyObject? root, Func<Button, bool> wanted)
    {
        if (root is null) return null;
        if (root is Button button) return wanted(button) ? button : null;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (FindButton(child, wanted) is { } found) return found;
        return null;
    }

    // ------------------------------------------------------------ arranging (the user's order)

    private void Draggable(Button view, string key)
    {
        Point? down = null;
        view.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(this);
        view.PreviewMouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(this);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            view.Tag = key;
            DragDrop.DoDragDrop(view, new DataObject(DragFormat, key), DragDropEffects.Move);
        };
        view.PreviewMouseLeftButtonUp += (_, _) => down = null;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is not string key) return;
        e.Handled = true;
        StartList.Move(_menu.Settings, _shown, key, DropIndex(e));
        _menu.Save();
        Fill();
    }

    /// <summary>Where a drop lands among the items: before the first one whose middle is past the pointer.</summary>
    private int DropIndex(DragEventArgs e)
    {
        if (_scroller.Content is not Panel panel) return int.MaxValue;
        var index = 0;
        foreach (var block in panel.Children.OfType<Panel>())
            foreach (var child in block.Children.OfType<FrameworkElement>())
            {
                var p = e.GetPosition(child);
                var grid = block is WrapPanel;
                var before = grid
                    ? p.Y < 0 || (p.Y < child.ActualHeight && p.X < child.ActualWidth / 2)
                    : p.Y < child.ActualHeight / 2;
                if (before) return index;
                index++;
            }
        return index;
    }
}
