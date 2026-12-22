using System.Windows;
using System.Windows.Controls;
using Gardens.Services;

namespace Gardens.Views;

/// <summary>
/// The gardens' setup in a window of its own: from the settings and the tray menu, and the first
/// time the gardens run if HDE itself isn't new (then HDE's welcome has these pages). Its choices
/// and pages are <see cref="GardenSetup"/>'s; this adds a welcome and a last page.
/// </summary>
public sealed class SetupWizard : Window
{
    private static SetupWizard? _open;

    private readonly GardenSetup _setup;
    private readonly bool _firstRun;
    private readonly ContentControl _page = new();
    private readonly TextBlock _heading = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Button _skip, _back, _next;
    private readonly CheckBox _startWithWindows;
    private int _step;
    private const int LastStep = 3;
    private bool _done;

    private SetupWizard(GardenManager manager, bool firstRun)
    {
        _firstRun = firstRun;
        _setup = new GardenSetup(manager, firstRun);
        Title = Loc.Get("SetupTitle");
        Width = 640;
        Height = 600;
        MinWidth = 520;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(FontSizeProperty, "Huma.SettingsFontSize");
        _heading.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeTitle");
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        _startWithWindows = new CheckBox { Content = Loc.Get("StartWithWindows"), IsChecked = firstRun || StartupRegistration.IsEnabled };
        _skip = new Button { Content = Loc.Get("SetupSkip"), IsCancel = true };
        _back = new Button { Content = Loc.Get("SetupBack") };
        _next = new Button { Content = Loc.Get("SetupNext"), IsDefault = true, Margin = new Thickness(0) };
        _skip.Click += (_, _) => Close();
        _back.Click += (_, _) => GoTo(_step - 1);
        _next.Click += (_, _) => { if (_step < LastStep) GoTo(_step + 1); else Finish(); };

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
            // Closed by HDE exiting, not by the person: no window can be made now,
            // and the next start makes the first garden as usual.
            if (!_done && !Dispatcher.HasShutdownStarted) _setup.Skipped();
            MemoryTrim.Soon(TimeSpan.FromSeconds(3));
        };
    }

    /// <summary>Opens the wizard (or brings it to the front).</summary>
    public static void Run(GardenManager manager, bool firstRun = false)
    {
        _open ??= new SetupWizard(manager, firstRun);
        if (!_open.IsVisible) _open.Show();
        _open.Activate();
    }

    private void GoTo(int step)
    {
        _step = Math.Clamp(step, 0, LastStep);
        _back.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
        _back.Margin = new Thickness(0, 0, 8, 0);
        switch (_step)
        {
            case 0:
                _heading.Text = Loc.Get("SetupWelcomeHeading");
                _page.Content = WelcomePage();
                _next.Content = Loc.Get("SetupNext");
                break;
            case 1:
                _heading.Text = Loc.Get("SetupGardensHeading");
                _page.Content = _setup.GardensPage();
                _next.Content = Loc.Get("SetupNext");
                break;
            case 2:
                _heading.Text = Loc.Get("PtHeading");
                _page.Content = _setup.PowerToysPage();
                _next.Content = Loc.Get("SetupNext");
                break;
            default:
                _heading.Text = Loc.Get("SetupFinishHeading");
                _page.Content = FinishPage();
                _next.Content = Loc.Get(_setup.MakesGardens ? "SetupCreate" : "SetupFinish");
                break;
        }
    }

    private UIElement WelcomePage()
    {
        var panel = GardenSetup.Paragraphs(Loc.Get("SetupWelcomeText"));
        if (_setup.AddMode is not { } add || _setup.StartOverMode is not { } startOver) return panel;
        panel.Children.Add(new TextBlock { Text = Loc.Get("SetupModeHeading"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        GardenSetup.Detach(add);
        GardenSetup.Detach(startOver);
        panel.Children.Add(add);
        panel.Children.Add(startOver);
        var hint = GardenSetup.Hint(Loc.Get("SetupModeStartOverHint"));
        hint.Margin = new Thickness(20, 2, 0, 0);
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
        panel.Children.Add(hint);
        return panel;
    }

    private UIElement FinishPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(GardenSetup.Paragraphs(_setup.Summary()));
        GardenSetup.Detach(_startWithWindows);
        panel.Children.Add(_startWithWindows);
        var tips = GardenSetup.Paragraphs(_setup.Tips());
        tips.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(tips);
        return panel;
    }

    private void Finish()
    {
        _setup.Apply();
        if (_startWithWindows.IsChecked != StartupRegistration.IsEnabled)
            StartupRegistration.Set(_startWithWindows.IsChecked == true);
        _done = true;
        Close();
    }
}
