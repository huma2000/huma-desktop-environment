using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Huma;

/// <summary>
/// HDE's welcome at its very first start, made for all of HDE: what HDE is, its look (a theme,
/// light or dark, shown at once), the modules to use (the desktop's and the magic ones), then a page
/// for each module chosen, with its main choices, and a last page with what will happen and whether
/// HDE starts with Windows. The steps are listed down the side, the one shown marked.
///
/// A module that isn't running yet (one that starts off, ticked here) is loaded only to ask its
/// questions: its answers go to its settings file, and HDE starts again at the end to turn it on.
/// Nothing is done before Finish; closing it keeps HDE as it started (the look too).
/// </summary>
internal sealed class WelcomeWindow : Window
{
    private static WelcomeWindow? _open;

    private readonly HostSettings _settings;
    private readonly Action _restart;
    private readonly List<(ModuleCatalog.Entry Entry, CheckBox Box)> _modules = new();
    private readonly IReadOnlyList<IHumaModule> _started;
    private readonly Dictionary<string, WelcomePart?> _parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ContentControl _page = new() { Focusable = false }; // its controls take the focus, not the page (no focus frame around it all)
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _heading = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _stepList = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Button _skip, _back, _next;
    private readonly CheckBox _startWithWindows;
    private readonly ThemeSpec _themeBefore = Theme.Spec;
    private readonly ComboBox _preset = new() { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _mode = new() { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private bool _themeChanged;
    /// <summary>Magic look as chosen here: HDE's own from Finish on.</summary>
    private readonly MagicLookSettings _look;
    private UIElement? _lookPage, _powerToysPage;
    private readonly bool _offerPowerToys = !PowerToys.IsInstalled; // as it was when the welcome opened: the page stays once it's installed there
    private List<(string Title, Func<UIElement> Page)> _steps = new();
    private int _step;
    private bool _done;

    /// <summary>The modules of the desktop itself; the others are the magic ones.</summary>
    private static readonly HashSet<string> DesktopModules = new(StringComparer.OrdinalIgnoreCase) { "gardens", "magicstart", "magicdocks", "quicksettings" };

    private WelcomeWindow(IReadOnlyList<IHumaModule> started, HostSettings settings, Action restart, bool modulesStarted)
    {
        _started = started;
        _settings = settings;
        _look = settings.MagicLook.Copy();
        _restart = restart;
        Title = Loc.Get("WelcomeTitle");
        Width = 900;
        Height = 680;
        MinWidth = 680;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(FontSizeProperty, "Huma.SettingsFontSize");
        _heading.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeTitle");
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        // As the modules' page shows them: the desktop's first, then the magic ones (the steps follow).
        foreach (var entry in ModuleCatalog.Choosable.OrderBy(e => DesktopModules.Contains(e.Id) ? 0 : 1))
        {
            var box = new CheckBox { Content = ModuleLabel(entry), IsChecked = settings.IsOn(entry.Id), Margin = new Thickness(0, 4, 0, 6) };
            box.Click += (_, _) => ListSteps(); // the side list follows the modules ticked
            _modules.Add((entry, box));
        }
        _startWithWindows = new CheckBox { Content = Loc.Get("HumaTrayStartWithWindows"), IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
        MakeLookChoices();

        _skip = new Button { Content = Loc.Get("WelcomeSkip"), IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
        _back = new Button { Content = Loc.Get("WelcomeBack"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 4, 14, 4) };
        _next = new Button { Content = Loc.Get("WelcomeNext"), IsDefault = true, IsEnabled = modulesStarted, Padding = new Thickness(18, 4, 18, 4) };
        _skip.IsEnabled = modulesStarted;
        _skip.Click += (_, _) => Close();
        _back.Click += (_, _) => GoTo(_step - 1);
        _next.Click += (_, _) => { if (_step < _steps.Count - 1) GoTo(_step + 1); else Finish(); };

        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_skip, Dock.Left);
        DockPanel.SetDock(_next, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        footer.Children.Add(_skip);
        footer.Children.Add(_next);
        footer.Children.Add(_back);

        // The side: HDE's name, then the steps.
        var side = new DockPanel { Width = 210 };
        var brand = new TextBlock { Text = "HUMA", FontWeight = FontWeights.Bold, Margin = new Thickness(20, 22, 0, 14) };
        brand.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeLarge");
        brand.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Accent");
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        side.Children.Add(new ScrollViewer { Content = _stepList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var sideBack = new Border { Child = side, BorderThickness = new Thickness(0, 0, 1, 0) };
        sideBack.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        sideBack.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorderSolid");

        var main = new DockPanel { Margin = new Thickness(30, 22, 30, 20) };
        DockPanel.SetDock(_heading, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        main.Children.Add(_heading);
        main.Children.Add(footer);
        _scroll = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) };
        main.Children.Add(_scroll);

        var root = new DockPanel();
        DockPanel.SetDock(sideBack, Dock.Left);
        root.Children.Add(sideBack);
        root.Children.Add(main);
        Content = root;

        WelcomeKit.Uses = Chosen;
        ListSteps();
        GoTo(0);
        Closed += (_, _) =>
        {
            _open = null;
            WelcomeKit.Uses = null;
            if (!_done)
            {
                if (_themeChanged) Theme.Set(_themeBefore, save: false); // closed: the look as it was
                foreach (var (id, part) in _parts) if (part is not null) Safely(id, () => part.Skipped?.Invoke());
            }
            MemoryTrim.Soon(TimeSpan.FromSeconds(3));
        };
    }

    /// <summary>Opens the welcome (or brings it to the front). It can open before the modules start (<paramref name="started"/> fills in
    /// as they do), so it shows at once: its first pages need only the list of modules; <see cref="ModulesStarted"/> lets it go on.</summary>
    public static void Show(IReadOnlyList<IHumaModule> started, HostSettings settings, Action restart, bool modulesStarted = true)
    {
        _open ??= new WelcomeWindow(started, settings, restart, modulesStarted);
        var window = _open;
        window.Topmost = true; // above what's already open, even when Windows won't hand HDE the focus
        if (!window.IsVisible) window.Show();
        window.Activate();
        window.Dispatcher.InvokeAsync(() => window.Topmost = false, System.Windows.Threading.DispatcherPriority.ApplicationIdle); // then an ordinary window again
    }

    /// <summary>The modules have started: their pages can be asked for, so Next and Skip work.</summary>
    public static void ModulesStarted()
    {
        if (_open is not { } window) return;
        window._next.IsEnabled = true;
        window._skip.IsEnabled = true;
        window.ListSteps();
    }

    // ------------------------------------------------------------ the modules' parts

    /// <summary>A module's part: the running module's, or (a module that is off) one loaded only to ask. Asked once.</summary>
    private WelcomePart? PartOf(string id)
    {
        if (_parts.TryGetValue(id, out var known)) return known;
        var module = _started.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        if (module is null && !_settings.IsOn(id))
            module = Safely(id, () => ModuleCatalog.Load(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)).FirstOrDefault());
        var part = module is null ? null : Safely(id, module.Welcome);
        _parts[id] = part;
        return part;
    }

    /// <summary>Whether a module is ticked on the modules' page.</summary>
    private bool Chosen(string id) => _modules.FirstOrDefault(m => m.Entry.Id == id).Box?.IsChecked == true;

    /// <summary>The chosen modules' parts, in the modules' order (only once the modules have started: before, none is asked).</summary>
    private IEnumerable<(string Id, ModuleCatalog.Entry Entry, WelcomePart Part)> ChosenParts =>
        !_next.IsEnabled ? [] : _modules.Where(m => m.Box.IsChecked == true)
            .Select(m => (m.Entry.Id, m.Entry, Part: PartOf(m.Entry.Id))).Where(p => p.Part is not null).Select(p => (p.Id, p.Entry, p.Part!));

    /// <summary>Whether a module was turned on or off: HDE starts again at the end.</summary>
    private bool ModulesChanged => _modules.Any(m => (m.Box.IsChecked == true) != _settings.IsOn(m.Entry.Id));

    // ------------------------------------------------------------ the steps

    /// <summary>The steps as they are now: welcome, look, modules, each chosen module's pages, all set.</summary>
    private void ListSteps()
    {
        var current = _steps.Count > 0 && _step < _steps.Count ? _steps[_step].Title : null;
        var steps = new List<(string Title, Func<UIElement> Page)>
        {
            (Loc.Get("WelcomeStepWelcome"), OverviewPage),
            (Loc.Get("WelcomeStepLook"), LookPage),
            (Loc.Get("HumaModulesHeading"), ModulesPage),
        };
        if (_offerPowerToys) steps.Add(("PowerToys", PowerToysPage)); // before the pages that can use it (the search, magic look)
        foreach (var (_, _, part) in ChosenParts)
            foreach (var s in part.Steps) steps.Add((s.Heading, s.Page));
        if (Chosen("gardens")) steps.Add((Loc.Get("MagicLookTitle"), MagicLookPage)); // HDE's own; its key works on the desktop's items, which the gardens follow
        steps.Add((Loc.Get("WelcomeLastHeading"), LastPage));
        _steps = steps;
        if (current is not null && _steps.FindIndex(s => s.Title == current) is >= 0 and var at) _step = at;
        _step = Math.Clamp(_step, 0, _steps.Count - 1);
        DrawStepList();
    }

    private void DrawStepList()
    {
        _stepList.Children.Clear();
        for (var i = 0; i < _steps.Count; i++)
        {
            var index = i;
            var here = i == _step;
            var pill = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 10, 0), Opacity = here ? 1 : 0 };
            pill.SetResourceReference(Border.BackgroundProperty, "Huma.Accent");
            var text = new TextBlock { Text = _steps[i].Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = here ? FontWeights.SemiBold : FontWeights.Normal, Opacity = i < _step || here ? 1 : 0.65 };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(pill);
            row.Children.Add(text);
            var item = new Border { Child = row, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(4), Cursor = i < _step ? System.Windows.Input.Cursors.Hand : null };
            if (here) item.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
            else item.Background = Brushes.Transparent;
            if (i < _step) item.MouseLeftButtonUp += (_, _) => GoTo(index); // back to a step done
            System.Windows.Automation.AutomationProperties.SetName(item, _steps[i].Title);
            _stepList.Children.Add(item);
        }
    }

    private void GoTo(int step)
    {
        if (step > _step && _step == 2) ListSteps(); // leaving the modules' page: their pages as now ticked
        _step = Math.Clamp(step, 0, _steps.Count - 1);
        var last = _step == _steps.Count - 1;
        _back.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _next.Content = Loc.Get(last ? "WelcomeFinish" : "WelcomeNext");
        _heading.Text = _step == 0 ? Loc.Get("WelcomeHeading") : _steps[_step].Title;
        var page = _steps[_step].Page();
        if (page is FrameworkElement { Parent: ContentControl old } && old != _page) old.Content = null;
        _page.Content = page;
        _scroll.ScrollToTop();
        DrawStepList();
    }

    // ------------------------------------------------------------ the pages

    private static TextBlock ModuleLabel(ModuleCatalog.Entry entry)
    {
        // "Name: what it does": the name in bold, then the rest.
        var text = Loc.Get(entry.DescriptionKey);
        var colon = text.IndexOf(':');
        var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (colon <= 0) label.Text = text;
        else
        {
            label.Inlines.Add(new System.Windows.Documents.Run(text[..colon]) { FontWeight = FontWeights.SemiBold });
            label.Inlines.Add(new System.Windows.Documents.Run(" — " + text[(colon + 1)..].TrimStart()));
        }
        return label;
    }

    private UIElement OverviewPage()
    {
        var page = WelcomeKit.Page(Loc.Get("WelcomeText"));
        page.Children.Add(WelcomeKit.Hint(Loc.Get("WelcomeSteps")));
        return page;
    }

    /// <summary>The theme presets and light or dark: chosen ones are shown at once, kept at Finish.</summary>
    private void MakeLookChoices()
    {
        _preset.Items.Add(new ComboBoxItem { Content = Loc.Get("WelcomeLookKeep"), Tag = null, IsSelected = true });
        foreach (var (key, make) in ThemePresets.All) _preset.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = make });
        foreach (var (key, mode) in new[] { ("HumaModeAuto", AppTheme.Auto), ("HumaModeLight", AppTheme.Light), ("HumaModeDark", AppTheme.Dark) })
            _mode.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = mode, IsSelected = _themeBefore.Mode == mode });
        System.Windows.Automation.AutomationProperties.SetName(_preset, Loc.Get("HumaThemePreset"));
        System.Windows.Automation.AutomationProperties.SetName(_mode, Loc.Get("HumaThemeMode"));
        _preset.SelectionChanged += (_, _) => ShowLook();
        _mode.SelectionChanged += (_, _) => ShowLook();
    }

    private void ShowLook()
    {
        var spec = _preset.SelectedItem is ComboBoxItem { Tag: Func<ThemeSpec> make } ? make() : _themeBefore.Copy();
        if (_mode.SelectedItem is ComboBoxItem { Tag: AppTheme mode }) spec.Mode = mode;
        Theme.Set(spec, save: false);
        _themeChanged = true;
    }

    private UIElement LookPage()
    {
        foreach (var c in new FrameworkElement[] { _preset, _mode })
            if (c.Parent is Panel old) old.Children.Remove(c);
        var page = WelcomeKit.Page(Loc.Get("WelcomeLookText"));
        page.Children.Add(WelcomeKit.Subheading(Loc.Get("HumaThemePreset")));
        page.Children.Add(_preset);
        page.Children.Add(WelcomeKit.Subheading(Loc.Get("HumaThemeMode")));
        page.Children.Add(_mode);
        page.Children.Add(WelcomeKit.Hint(Loc.Get("WelcomeLookHint")));
        return page;
    }

    private UIElement ModulesPage()
    {
        var page = WelcomeKit.Page(Loc.Get("WelcomeModulesText"));
        foreach (var (heading, desktop) in new[] { (Loc.Get("WelcomeModulesDesktop"), true), (Loc.Get("WelcomeModulesMagic"), false) })
        {
            page.Children.Add(WelcomeKit.Subheading(heading));
            foreach (var (entry, box) in _modules.Where(m => DesktopModules.Contains(m.Entry.Id) == desktop))
            {
                if (box.Parent is Panel old) old.Children.Remove(box);
                page.Children.Add(box);
            }
        }
        page.Children.Add(WelcomeKit.Hint(Loc.Get("WelcomeModulesHint")));
        return page;
    }

    /// <summary>HDE's preview of an item: HDE's own window or PowerToys Peek, and its key.</summary>
    private UIElement MagicLookPage() => _lookPage ??= WelcomeKit.Page(Loc.Get("MagicLookHint"), new MagicLookPanel(_look, () => { }));

    /// <summary>PowerToys isn't installed: an offer to, for those who want it.</summary>
    private UIElement PowerToysPage() => _powerToysPage ??= WelcomeKit.Page(Loc.Get("WelcomePtText"), WelcomeKit.Hint(Loc.Get("WelcomePtHint")), new PowerToysOffer());

    private UIElement LastPage()
    {
        var lines = new List<string>();
        var chosen = _modules.Where(m => m.Box.IsChecked == true).Select(m => Loc.Get(m.Entry.DescriptionKey).Split(':')[0]).ToList();
        if (chosen.Count > 0) lines.Add(Loc.Format("WelcomeLastModules", string.Join(", ", chosen)));
        foreach (var (id, _, part) in ChosenParts)
            if (part.Summary is { } summary && Safely(id, summary) is { Length: > 0 } line) lines.Add(line);
        if (ModulesChanged) lines.Add(Loc.Get("WelcomeRestarts"));
        var page = WelcomeKit.Page(string.Join("\n\n", lines.Append(Loc.Get("WelcomeLastText"))));
        if (_startWithWindows.Parent is Panel old) old.Children.Remove(_startWithWindows);
        page.Children.Add(_startWithWindows);
        return page;
    }

    // ------------------------------------------------------------ the end

    private void Finish()
    {
        _done = true;
        if (_themeChanged) Theme.Set(Theme.Spec); // the look chosen, kept
        // The gardens last: the docks have taken their edge of the screen by then, and the gardens are laid out in what's left.
        foreach (var (id, _, part) in ChosenParts.OrderBy(p => p.Id == "gardens" ? 1 : 0).ToList()) Safely(id, part.Finish);
        // A part turned off: what it would do without its choices (left as it started, but off from now on).
        foreach (var (id, part) in _parts.Where(p => p.Value is not null && !Chosen(p.Key))) Safely(id, () => part!.Skipped?.Invoke());
        if (_look.With != _settings.MagicLook.With || _look.Key != _settings.MagicLook.Key)
        {
            MagicLook.Settings = _settings.MagicLook = _look;
            _settings.Save();
        }
        if (_startWithWindows.IsChecked != StartupRegistration.IsEnabled) StartupRegistration.Set(_startWithWindows.IsChecked == true);
        var restart = ModulesChanged;
        if (restart)
        {
            foreach (var (entry, box) in _modules) _settings.Modules[entry.Id] = box.IsChecked == true;
            _settings.Save();
        }
        Close();
        if (restart) _restart();
    }

    private static void Safely(string id, Action action) => Safely<object?>(id, () => { action(); return null; });

    private static T? Safely<T>(string id, Func<T> what)
    {
        try { return what(); }
        catch (Exception ex)
        {
            Log.Error($"The {id} module's part of the welcome failed", ex);
            return default;
        }
    }
}
