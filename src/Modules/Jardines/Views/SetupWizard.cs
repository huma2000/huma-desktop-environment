using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jardines.Services;

namespace Jardines.Views;

/// <summary>
/// First-run setup (also available later from the settings and the tray menu): looks at what's on
/// the desktop and creates a garden for each kind of item there, with the rules that keep sorting
/// new items the same way. Kinds with nothing on the desktop are not offered. Run again later, it
/// can either sort only what isn't in a garden yet, or start over and replace the gardens. A page
/// also chooses the search and quick look: Jardines' own, or PowerToys' (and can install PowerToys).
/// </summary>
public sealed class SetupWizard : Window
{
    private static SetupWizard? _open;

    private readonly GardenManager _manager;
    private readonly bool _firstRun;
    private readonly List<Row> _rows = new();
    private readonly ContentControl _page = new();
    private readonly TextBlock _heading = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Button _skip, _back, _next;
    private readonly CheckBox _keepSorting;
    private readonly CheckBox _startWithWindows;
    /// <summary>Also a "New on the desktop" garden (offered when this page has none).</summary>
    private readonly CheckBox _newItems;
    private readonly RadioButton? _addMode, _startOverMode;
    private int _step;
    private const int LastStep = 3;
    private PowerToysPanel? _powerToys;
    private bool _done;

    /// <param name="Loose">This kind's desktop items that aren't in a garden yet.</param>
    /// <param name="All">All of this kind's desktop items (starting over).</param>
    private sealed record Row(SetupCategory Category, List<string> Loose, List<string> All, CheckBox Box, TextBox Title);

    /// <summary>Starting over: the current gardens are replaced, so every desktop item is sorted again.</summary>
    private bool StartOver => _startOverMode?.IsChecked == true;

    private List<string> ItemsOf(Row r) => StartOver ? r.All : r.Loose;

    private SetupWizard(GardenManager manager, bool firstRun)
    {
        _manager = manager;
        _firstRun = firstRun;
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

        // What's on the desktop now, by kind: all of it, and what isn't in a garden yet.
        var now = DateTime.Now;
        var all = DesktopSetup.DesktopItems().ToList();
        var loose = DesktopSetup.Group(all.Where(p => !manager.IsGrouped(p)), p => RuleEngine.Read(p), now);
        var grouped = DesktopSetup.Group(all, p => RuleEngine.Read(p), now);
        for (var i = 0; i < grouped.Count; i++)
        {
            var box = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var title = new TextBox { Text = grouped[i].Category.Title, Width = 230 };
            box.Click += (_, _) => title.IsEnabled = box.IsChecked == true;
            _rows.Add(new Row(grouped[i].Category, loose[i].Items, grouped[i].Items, box, title));
        }
        _keepSorting = new CheckBox { Content = Loc.Get("SetupKeepSorting"), IsChecked = true, Margin = new Thickness(0, 14, 0, 0) };
        _newItems = new CheckBox { Content = Loc.Get("SetupNewItems"), Margin = new Thickness(0, 8, 0, 0) };
        _startWithWindows = new CheckBox { Content = Loc.Get("StartWithWindows"), IsChecked = firstRun || StartupRegistration.IsEnabled };

        // Run again with gardens already there: sort only what's left, or start over.
        var gardens = manager.StandardGardenCount;
        if (!firstRun && gardens > 0)
        {
            _addMode = new RadioButton { Content = Loc.Get("SetupModeAdd"), GroupName = "SetupMode", Margin = new Thickness(0, 4, 0, 0) };
            _startOverMode = new RadioButton { Content = Loc.Format("SetupModeStartOver", gardens), GroupName = "SetupMode", Margin = new Thickness(0, 8, 0, 0) };
            // Nothing left to sort: starting over is the only thing that does anything.
            (loose.All(g => g.Items.Count == 0) ? _startOverMode : _addMode).IsChecked = true;
            _addMode.Checked += (_, _) => ResetRows();
            _startOverMode.Checked += (_, _) => ResetRows();
        }
        ResetRows();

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
            // Skipped on the very first run: start with one empty garden, as before the wizard existed.
            if (_firstRun && !_done && _manager.Config.Gardens.Count == 0) _manager.CreateGarden(Loc.Get("NewGarden"));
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

    private IEnumerable<Row> Chosen => _rows.Where(r => r.Box.IsChecked == true && ItemsOf(r).Count > 0);

    /// <summary>Every kind that has items is ticked; empty ones can't be.</summary>
    private void ResetRows()
    {
        foreach (var r in _rows)
        {
            var any = ItemsOf(r).Count > 0;
            r.Box.IsChecked = any;
            r.Box.IsEnabled = any;
            r.Title.IsEnabled = any;
        }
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
                _page.Content = GardensPage();
                _next.Content = Loc.Get("SetupNext");
                break;
            case 2:
                _heading.Text = Loc.Get("PtHeading");
                _page.Content = PowerToysPage();
                _next.Content = Loc.Get("SetupNext");
                break;
            default:
                _heading.Text = Loc.Get("SetupFinishHeading");
                _page.Content = FinishPage();
                _next.Content = Loc.Get(Chosen.Any() ? "SetupCreate" : "SetupFinish");
                break;
        }
    }

    private static StackPanel Paragraphs(string text)
    {
        var panel = new StackPanel();
        foreach (var p in text.Split("\n\n"))
            panel.Children.Add(new TextBlock { Text = p, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        return panel;
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHint");
        return hint;
    }

    private UIElement WelcomePage()
    {
        var panel = Paragraphs(Loc.Get("SetupWelcomeText"));
        if (_addMode is null || _startOverMode is null) return panel;
        panel.Children.Add(new TextBlock { Text = Loc.Get("SetupModeHeading"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        Detach(_addMode);
        Detach(_startOverMode);
        panel.Children.Add(_addMode);
        panel.Children.Add(_startOverMode);
        var hint = Hint(Loc.Get("SetupModeStartOverHint"));
        hint.Margin = new Thickness(20, 2, 0, 0);
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
        panel.Children.Add(hint);
        return panel;
    }

    private UIElement GardensPage()
    {
        var panel = new StackPanel();
        if (_rows.All(r => ItemsOf(r).Count == 0))
        {
            panel.Children.Add(Paragraphs(Loc.Get("SetupNothing") + (_firstRun ? "\n\n" + Loc.Get("SetupNothingFirstRun") : "")));
            AddNewItemsChoice(panel); // a tidy desktop is where it helps most
            return panel;
        }

        panel.Children.Add(new TextBlock { Text = Loc.Get("SetupGardensHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var row in _rows)
        {
            var items = ItemsOf(row);
            Detach(row.Box);
            Detach(row.Title);
            var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
            line.Children.Add(row.Box);
            line.Children.Add(row.Title);
            var count = new TextBlock
            {
                Text = items.Count > 0 ? Loc.Format("SetupItemCount", items.Count) : Loc.Get("SetupEmpty"),
                Margin = new Thickness(12, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
            line.Children.Add(count);
            line.Opacity = items.Count > 0 ? 1 : 0.6;
            panel.Children.Add(line);

            if (items.Count > 0)
            {
                var examples = string.Join(", ", items.Take(4).Select(Path.GetFileNameWithoutExtension)) + (items.Count > 4 ? ", …" : "");
                var hint = Hint(Loc.Format("SetupExamples", examples));
                hint.Margin = new Thickness(26, 2, 0, 2);
                hint.TextTrimming = TextTrimming.CharacterEllipsis;
                hint.TextWrapping = TextWrapping.NoWrap;
                hint.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
                panel.Children.Add(hint);
            }
        }
        Detach(_keepSorting);
        panel.Children.Add(_keepSorting);
        AddNewItemsChoice(panel);
        return panel;
    }

    private void AddNewItemsChoice(Panel panel)
    {
        Detach(_newItems);
        if (_manager.NewItemsGardenNow() is not null && !StartOver) return; // there is one already
        panel.Children.Add(_newItems);
        var hint = Hint(Loc.Get("SetupNewItemsHint"));
        hint.Margin = new Thickness(22, 2, 0, 0);
        panel.Children.Add(hint);
    }

    /// <summary>Search and quick look: Jardines' own or PowerToys' (applied as chosen, like in the settings).</summary>
    private UIElement PowerToysPage()
    {
        var panel = Paragraphs(Loc.Format("SetupPowerToysText", _manager.Config.Shortcuts.Search, _manager.Config.Shortcuts.QuickLook));
        _powerToys ??= new PowerToysPanel(_manager, heading: false);
        Detach(_powerToys);
        _powerToys.Refresh();
        panel.Children.Add(_powerToys);
        return panel;
    }

    private UIElement FinishPage()
    {
        var panel = new StackPanel();
        var chosen = Chosen.ToList();
        var summary = chosen.Count > 0
            ? Loc.Format("SetupSummary", chosen.Count, chosen.Sum(r => ItemsOf(r).Count))
            : _firstRun ? Loc.Get("SetupSummaryEmpty") : Loc.Get("SetupSummaryNone");
        if (StartOver && chosen.Count > 0) summary += "\n\n" + Loc.Format("SetupSummaryStartOver", _manager.StandardGardenCount);
        panel.Children.Add(Paragraphs(summary));
        Detach(_startWithWindows);
        panel.Children.Add(_startWithWindows);
        var s = _manager.Config.Shortcuts;
        var tips = Paragraphs(Loc.Format("SetupTips", s.DrawGarden.Enabled ? Gestures.Describe(s.DrawGarden, drag: true) : Loc.Get("NewGarden")));
        tips.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(tips);
        return panel;
    }

    /// <summary>Controls are kept across pages (so choices survive Back); take one out of its old page first.</summary>
    private static void Detach(FrameworkElement e)
    {
        if (e.Parent is Panel p) p.Children.Remove(e);
    }

    private void Finish()
    {
        var plan = Chosen
            .Select(r => new SetupGarden(r.Category, string.IsNullOrWhiteSpace(r.Title.Text) ? r.Category.Title : r.Title.Text.Trim(), ItemsOf(r)))
            .ToList();
        // Starting over with nothing chosen does nothing: the gardens are only replaced by new ones.
        if (plan.Count > 0) _manager.CreateSetupGardens(plan, _keepSorting.IsChecked == true, startOver: StartOver);
        else if (_firstRun && _manager.Config.Gardens.Count == 0 && _newItems.IsChecked != true) _manager.CreateGarden(Loc.Get("NewGarden"));
        if (_newItems.IsChecked == true && _manager.NewItemsGardenNow() is null)
            _manager.SetNewItemsGarden(_manager.CreateGarden(Loc.Get("NewItemsGardenTitle")), 7);

        if (_startWithWindows.IsChecked != StartupRegistration.IsEnabled)
            StartupRegistration.Set(_startWithWindows.IsChecked == true);
        _done = true;
        Close();
    }
}
