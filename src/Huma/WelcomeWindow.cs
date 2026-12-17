using System.Windows;
using System.Windows.Controls;

namespace Huma;

/// <summary>
/// HDE's welcome at its very first start: what HDE is and which of its parts to use, then each
/// part's own questions (the first dock's place, a garden for each kind of thing on the desktop…),
/// then a last page with what will happen and whether HDE starts with Windows. Nothing is done
/// before Finish; closing it keeps HDE as it started (each part decides what that means for it).
/// </summary>
internal sealed class WelcomeWindow : Window
{
    private static WelcomeWindow? _open;

    private readonly HostSettings _settings;
    private readonly Action _restart;
    private readonly List<(ModuleCatalog.Entry Entry, CheckBox Box)> _modules = new();
    private readonly IReadOnlyList<IHumaModule> _started;
    private List<(string Id, WelcomePart Part)>? _parts;
    private readonly ContentControl _page = new();
    private readonly TextBlock _heading = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Button _skip, _back, _next;
    private readonly CheckBox _startWithWindows;
    private List<WelcomeStep> _steps = new();
    private int _step;
    private bool _done;

    private WelcomeWindow(IReadOnlyList<IHumaModule> started, HostSettings settings, Action restart, bool modulesStarted)
    {
        _started = started;
        _settings = settings;
        _restart = restart;
        Title = Loc.Get("WelcomeTitle");
        Width = 680;
        Height = 640;
        MinWidth = 520;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(FontSizeProperty, "Huma.SettingsFontSize");
        _heading.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeTitle");
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        foreach (var entry in ModuleCatalog.Choosable)
        {
            var box = new CheckBox { Content = new TextBlock { Text = Loc.Get(entry.DescriptionKey), TextWrapping = TextWrapping.Wrap }, IsChecked = settings.IsOn(entry.Id), Margin = new Thickness(0, 4, 0, 4) };
            _modules.Add((entry, box));
        }
        _startWithWindows = new CheckBox { Content = Loc.Get("HumaTrayStartWithWindows"), IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };

        _skip = new Button { Content = Loc.Get("WelcomeSkip"), IsCancel = true };
        _back = new Button { Content = Loc.Get("WelcomeBack"), Margin = new Thickness(0, 0, 8, 0) };
        _next = new Button { Content = Loc.Get("WelcomeNext"), IsDefault = true, IsEnabled = modulesStarted };
        _skip.IsEnabled = modulesStarted;
        _skip.Click += (_, _) => Close();
        _back.Click += (_, _) => GoTo(_step - 1);
        _next.Click += (_, _) => { if (_step < _steps.Count + 1) GoTo(_step + 1); else Finish(); };

        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_skip, Dock.Left);
        DockPanel.SetDock(_next, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        footer.Children.Add(_skip);
        footer.Children.Add(_next);
        footer.Children.Add(_back);

        var root = new DockPanel { Margin = new Thickness(28, 22, 28, 20) };
        DockPanel.SetDock(_heading, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(_heading);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        GoTo(0);
        Closed += (_, _) =>
        {
            _open = null;
            if (!_done)
                foreach (var (id, part) in Parts) Safely(id, () => part.Skipped?.Invoke());
            MemoryTrim.Soon(TimeSpan.FromSeconds(3));
        };
    }

    /// <summary>Opens the welcome (or brings it to the front). It can open before the modules start (<paramref name="started"/> fills in
    /// as they do), so it shows at once: its first page needs only the list of modules; <see cref="ModulesStarted"/> lets it go on.</summary>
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
    }

    /// <summary>The running modules' parts, by module id: asked once the modules have started (on Next, at the latest when it closes).</summary>
    private List<(string Id, WelcomePart Part)> Parts => _parts ??= _started.SelectMany(module =>
    {
        try
        {
            return module.Welcome() is { } part ? [(module.Id, part)] : Array.Empty<(string, WelcomePart)>();
        }
        catch (Exception ex)
        {
            Log.Error($"The {module.Id} module's part of the welcome failed", ex);
            return [];
        }
    }).ToList();

    /// <summary>Whether a module is ticked on the first page (its pages and its part are left out if not).</summary>
    private bool Chosen(string id) => _modules.FirstOrDefault(m => m.Entry.Id == id).Box?.IsChecked != false;

    private IEnumerable<(string Id, WelcomePart Part)> ChosenParts => Parts.Where(p => Chosen(p.Id));

    /// <summary>Whether a module was turned on or off on the first page: HDE starts again at the end.</summary>
    private bool ModulesChanged => _modules.Any(m => (m.Box.IsChecked == true) != _settings.IsOn(m.Entry.Id));

    /// <summary>0: HDE and its parts; then the chosen parts' pages; last: what will happen.</summary>
    private void GoTo(int step)
    {
        if (step >= 1 && (step == 1 || _step == 0)) _steps = ChosenParts.SelectMany(p => p.Part.Steps).ToList(); // the parts chosen may have changed
        _step = Math.Clamp(step, 0, _steps.Count + 1);
        _back.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _next.Content = Loc.Get(_step == _steps.Count + 1 ? "WelcomeFinish" : "WelcomeNext");
        if (_step == 0)
        {
            _heading.Text = Loc.Get("WelcomeHeading");
            _page.Content = OverviewPage();
        }
        else if (_step <= _steps.Count)
        {
            var step2 = _steps[_step - 1];
            _heading.Text = step2.Heading;
            _page.Content = step2.Page();
        }
        else
        {
            _heading.Text = Loc.Get("WelcomeLastHeading");
            _page.Content = LastPage();
        }
    }

    private static StackPanel Paragraphs(string text)
    {
        var panel = new StackPanel();
        foreach (var p in text.Split("\n\n"))
            panel.Children.Add(new TextBlock { Text = p, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        return panel;
    }

    private UIElement OverviewPage()
    {
        var panel = Paragraphs(Loc.Get("WelcomeText"));
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaModulesHeading"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
        foreach (var (_, box) in _modules)
        {
            if (box.Parent is Panel old) old.Children.Remove(box);
            panel.Children.Add(box);
        }
        var hint = new TextBlock { Text = Loc.Get("WelcomeModulesHint"), TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(hint);
        return panel;
    }

    private UIElement LastPage()
    {
        var lines = new List<string>();
        foreach (var (id, part) in ChosenParts)
            if (part.Summary is { } summary && Safely(id, summary) is { Length: > 0 } line) lines.Add(line);
        if (ModulesChanged) lines.Add(Loc.Get("WelcomeRestarts"));
        var panel = Paragraphs(string.Join("\n\n", lines.Append(Loc.Get("WelcomeLastText"))));
        if (_startWithWindows.Parent is Panel old) old.Children.Remove(_startWithWindows);
        panel.Children.Add(_startWithWindows);
        return panel;
    }

    private void Finish()
    {
        _done = true;
        foreach (var (id, part) in ChosenParts) Safely(id, part.Finish);
        // A part turned off: what it would do without its choices (left as it started, but off from now on).
        foreach (var (id, part) in Parts.Where(p => !Chosen(p.Id))) Safely(id, () => part.Skipped?.Invoke());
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
