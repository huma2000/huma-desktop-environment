using System.Windows;
using System.Windows.Controls;

namespace Huma;

/// <summary>
/// HUMA's one settings window: a list of pages on the left (the general ones, HDE's own, the module
/// choice, then the page of each module that's on),
/// the chosen page on the right. Pages are made when the window opens and let go when it closes.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private static SettingsWindow? _open;

    private readonly ListBox _nav = new() { MinWidth = 190, BorderThickness = new Thickness(0), Padding = new Thickness(6) };
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly Dictionary<string, FrameworkElement> _made = new();
    private readonly List<SettingsPage> _pages = new();

    private SettingsWindow(IReadOnlyList<IHumaModule> modules, HostSettings settings, Action restart)
    {
        Title = Loc.Get("HumaSettingsTitle");
        Width = 1040;
        Height = 680;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(FontSizeProperty, "Huma.SettingsFontSize");
        SetResourceReference(BackgroundProperty, "Huma.DialogBackground");
        SetResourceReference(ForegroundProperty, "Huma.MenuForeground");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });

        // HDE's own pages first, then each module's (only the modules that are on have one).
        _pages.AddRange(OwnPages(modules, settings, restart));
        var ownPages = _pages.Count;
        var icons = _pages.Select(p => p.Id).ToList(); // HDE's pages have their own icons; a module's pages, the module's
        foreach (var module in modules)
        {
            try { _pages.AddRange(module.SettingsPages()); }
            catch (Exception ex) { Log.Error($"The {module.Id} module's settings pages failed", ex); }
            while (icons.Count < _pages.Count) icons.Add(module.Id);
        }

        _nav.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        for (var i = 0; i < _pages.Count; i++)
        {
            // A thin line between HDE's own pages and the modules' pages.
            if (i == ownPages)
                _nav.Items.Add(new ListBoxItem { Content = new Separator(), IsEnabled = false, Focusable = false, Padding = new Thickness(4, 4, 4, 4) });
            var item = new ListBoxItem { Content = HumaIcons.Labelled(icons[i], _pages[i].Title), Tag = _pages[i], Padding = new Thickness(10, 6, 10, 6) };
            System.Windows.Automation.AutomationProperties.SetName(item, _pages[i].Title);
            TextSearch.SetText(item, _pages[i].Title); // typed letters go to it
            _nav.Items.Add(item);
        }
        _nav.SelectionChanged += (_, _) => ShowSelected();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_page, 1);
        grid.Children.Add(_nav);
        grid.Children.Add(_page);
        Content = grid;

        Activated += (_, _) => HumaSettings.RaiseActivated();
        Closed += (_, _) =>
        {
            _open = null;
            HumaSettings.RaiseClosed();
            MemoryTrim.Soon(TimeSpan.FromSeconds(3));
        };
    }

    /// <summary>HDE's own page's id: updates, answers, the shell, the palette, backups, the settings file.</summary>
    internal const string HdePageId = "huma";

    /// <summary>
    /// HDE's own pages, in the order they're listed: the general ones (appearance, shortcuts), HDE's
    /// own settings, then which modules are on. The modules' pages come after these.
    /// </summary>
    internal static IEnumerable<SettingsPage> OwnPages(IReadOnlyList<IHumaModule> modules, HostSettings settings, Action restart)
    {
        yield return new SettingsPage(AppearancePage.PageId, Loc.Get("HumaAppearanceTitle"), () => new AppearancePage(modules));
        yield return new SettingsPage(ShortcutsPage.PageId, Loc.Get("HumaShortcutsTitle"), () => new ShortcutsPage());
        yield return new SettingsPage(HdePageId, Loc.Get("HumaPageTitle"), () => new HumaPage(settings, restart));
        yield return new SettingsPage(ModulesPage.PageId, Loc.Get("HumaModulesHeading"), () => new ModulesPage(settings, restart));
    }

    /// <summary>Opens the window (or brings it forward) on a page; null: the one shown, or the first.</summary>
    public static void Open(IReadOnlyList<IHumaModule> modules, HostSettings settings, string? pageId, Action restart)
    {
        _open ??= new SettingsWindow(modules, settings, restart);
        var w = _open;
        var item = w._nav.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is SettingsPage p && p.Id == pageId)
                   ?? (w._nav.SelectedItem as ListBoxItem) ?? w._nav.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is SettingsPage);
        w._nav.SelectedItem = item;
        w.ShowSelected(); // made now, so the caller can adjust the page right after
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private void ShowSelected()
    {
        if (_nav.SelectedItem is not ListBoxItem { Tag: SettingsPage page }) return;
        if (!_made.TryGetValue(page.Id, out var content))
        {
            try { content = page.Create(); }
            catch (Exception ex)
            {
                Log.Error($"Making the settings page {page.Id} failed", ex);
                content = new TextBlock { Text = ex.Message, Margin = new Thickness(24) };
            }
            _made[page.Id] = content;
        }
        _page.Content = content;
    }
}

/// <summary>Which modules are on: a box each, and a restart button once something has changed.</summary>
internal sealed class ModulesPage : ScrollViewer
{
    public const string PageId = "modules";

    public ModulesPage(HostSettings settings, Action restart)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        var panel = new StackPanel { Margin = new Thickness(24, 8, 24, 20) };
        Content = panel;
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaModulesHeading"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaModulesHint"), Style = (Style)FindResource("Hint") });

        var note = new TextBlock { Text = Loc.Get("HumaRestartNeeded"), Margin = new Thickness(0, 10, 0, 6), Visibility = Visibility.Collapsed };
        var restartButton = new Button { Content = Loc.Get("HumaRestart"), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        restartButton.Click += (_, _) => restart();
        var startedWith = ModuleCatalog.Choosable.ToDictionary(e => e.Id, e => settings.IsOn(e.Id));
        foreach (var entry in ModuleCatalog.Choosable)
        {
            var box = new CheckBox { Content = ModuleLabel.Make(entry), IsChecked = settings.IsOn(entry.Id), Margin = new Thickness(0, 4, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(box, Loc.Get(entry.DescriptionKey));
            box.Click += (_, _) =>
            {
                settings.Modules[entry.Id] = box.IsChecked == true;
                settings.Save();
                var changed = ModuleCatalog.Choosable.Any(k => settings.IsOn(k.Id) != startedWith[k.Id]);
                note.Visibility = restartButton.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            };
            panel.Children.Add(box);
        }
        if (!ModuleCatalog.Choosable.Any(e => settings.IsOn(e.Id)))
            panel.Children.Add(new TextBlock { Text = Loc.Get("HumaNoModules"), Style = (Style)FindResource("Hint") });
        panel.Children.Add(note);
        panel.Children.Add(restartButton);
    }
}

/// <summary>HDE's own page: updates, answers, the shell, the palette, backups and the settings file.</summary>
internal sealed class HumaPage : ScrollViewer
{
    public HumaPage(HostSettings settings, Action restart)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        var panel = new StackPanel { Margin = new Thickness(24, 8, 24, 20) };
        Content = panel;

        AddUpdates(panel, settings);
        AddAnswers(panel, settings);
        panel.Children.Add(new TextBlock { Text = Loc.Get("MagicLookTitle"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Get("MagicLookHint"), Style = (Style)FindResource("Hint") });
        panel.Children.Add(new MagicLookPanel(settings.MagicLook, settings.Save));
        AddSplash(panel, settings);
        AddShellMode(panel);
        AddCommandPalette(panel);
        AddBackups(panel, restart);

        // All the settings in a file: uninstalling leaves nothing behind, so this is how to keep them.
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaSettingsFileHeading"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaSettingsFileHint"), Style = (Style)FindResource("Hint") });
        var save = new Button { Content = Loc.Get("HumaSettingsSave") };
        save.Click += (_, _) => SaveSettings();
        var load = new Button { Content = Loc.Get("HumaSettingsLoad") };
        load.Click += (_, _) => LoadSettings(restart);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4), Children = { save, load } });
    }

    /// <summary>Answers in HDE's searches: sums, units, currencies (fetched rates), and the web search with its engine.</summary>
    private void AddAnswers(StackPanel panel, HostSettings settings)
    {
        var answers = settings.Answers;
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaAnswersHeading"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaAnswersHint"), Style = (Style)FindResource("Hint") });
        CheckBox Box(string key, bool on, Action<bool> set)
        {
            var box = new CheckBox { Content = Loc.Get(key), IsChecked = on, Margin = new Thickness(0, 4, 0, 4) };
            box.Click += (_, _) =>
            {
                set(box.IsChecked == true);
                settings.Save();
            };
            panel.Children.Add(box);
            return box;
        }
        Box("HumaAnswersCalculator", answers.Calculator, on => answers.Calculator = on);
        Box("HumaAnswersUnits", answers.Units, on => answers.Units = on);
        Box("HumaAnswersCurrency", answers.Currency, on => answers.Currency = on);
        var web = Box("HumaAnswersWeb", answers.Web, on => answers.Web = on);

        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get("HumaAnswersEngine"), Style = (Style)FindResource("Label") });
        var engine = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var choice in Enum.GetValues<Huma.Core.Answers.WebEngine>())
            engine.Items.Add(new ComboBoxItem
            {
                Content = choice == Huma.Core.Answers.WebEngine.Custom ? Loc.Get("HumaAnswersCustom") : Huma.Core.Answers.SearchAnswers.EngineName(new() { Engine = choice }),
                Tag = choice, IsSelected = answers.Engine == choice,
            });
        System.Windows.Automation.AutomationProperties.SetName(engine, Loc.Get("HumaAnswersEngine"));
        row.Children.Add(engine);
        panel.Children.Add(row);

        var customRow = new DockPanel { Style = (Style)FindResource("Row") };
        customRow.Children.Add(new TextBlock { Text = Loc.Get("HumaAnswersAddress"), Style = (Style)FindResource("Label") });
        var custom = new TextBox { Text = answers.CustomAddress, MinWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(custom, Loc.Get("HumaAnswersAddress"));
        customRow.Children.Add(custom);
        panel.Children.Add(customRow);
        var customHint = new TextBlock { Style = (Style)FindResource("Hint") };
        panel.Children.Add(customHint);

        void Show()
        {
            engine.IsEnabled = answers.Web;
            var isCustom = answers.Engine == Huma.Core.Answers.WebEngine.Custom;
            customRow.Visibility = customHint.Visibility = answers.Web && isCustom ? Visibility.Visible : Visibility.Collapsed;
            customHint.Text = Loc.Get(Huma.Core.Answers.SearchAnswers.CustomValid(answers.CustomAddress) ? "HumaAnswersAddressHint" : "HumaAnswersAddressBad");
        }
        web.Click += (_, _) => Show();
        engine.SelectionChanged += (_, _) =>
        {
            if (engine.SelectedItem is not ComboBoxItem { Tag: Huma.Core.Answers.WebEngine choice }) return;
            answers.Engine = choice;
            settings.Save();
            Show();
        };
        custom.TextChanged += (_, _) =>
        {
            answers.CustomAddress = custom.Text.Trim();
            settings.Save();
            Show();
        };
        Show();
    }

    /// <summary>The splash screen while HDE starts, on or off.</summary>
    private void AddSplash(StackPanel panel, HostSettings settings)
    {
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaSplashHeading"), Style = (Style)FindResource("Heading") });
        var box = new CheckBox { Content = Loc.Get("HumaSplashOn"), IsChecked = settings.SplashScreen, Margin = new Thickness(0, 4, 0, 4) };
        box.Click += (_, _) =>
        {
            settings.SplashScreen = box.IsChecked == true;
            settings.Save();
        };
        panel.Children.Add(box);
    }

    /// <summary>
    /// HDE in Explorer's place at sign-in (experimental): the switch, behind a warning that says
    /// what's missing without Explorer and how to get it back. Takes effect at the next sign-in.
    /// </summary>
    private void AddShellMode(StackPanel panel)
    {
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaShellHeading"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaShellHint"), Style = (Style)FindResource("Hint") });
        var box = new CheckBox { Content = Loc.Get("HumaShellOn"), IsChecked = ShellMode.IsSet, Margin = new Thickness(0, 4, 0, 4) };
        var state = new TextBlock { Style = (Style)FindResource("Hint") };
        void Show() => state.Text = ShellMode.Active ? Loc.Get("HumaShellActive") : ShellMode.IsSet ? Loc.Get("HumaShellNext") : "";
        box.Click += (_, _) =>
        {
            var on = box.IsChecked == true;
            if (on && !ConfirmDialog.Ask(Loc.Get("HumaShellHeading"), Loc.Get("HumaShellConfirm")))
            {
                box.IsChecked = false;
                return;
            }
            try
            {
                ShellMode.Set(on);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
            {
                Log.Error("Changing this account's shell failed", ex);
            }
            box.IsChecked = ShellMode.IsSet;
            Show();
        };
        panel.Children.Add(box);
        panel.Children.Add(state);
        Show();
        // Win+arrows: HDE's halves, or FancyZones' zones when it takes the keys (it comes first).
        if (FancyZones.CouldTakeKeys())
        {
            panel.Children.Add(new TextBlock { Text = Loc.Get("HumaShellFancyZones"), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 8, 0, 4) });
            var open = new Button { Content = Loc.Get("HumaShellFancyZonesOpen"), HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += (_, _) => FancyZones.OpenSettings();
            panel.Children.Add(open);
        }
    }

    /// <summary>
    /// New versions: looking once a day (on or off), looking now, and the newest one's notes with
    /// buttons to install it or see its page. Installing only ever starts from here.
    /// </summary>
    private void AddUpdates(StackPanel panel, HostSettings settings)
    {
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaUpdatesHeading"), Style = (Style)FindResource("Heading") });
        var daily = new CheckBox { Content = Loc.Get("HumaUpdatesDaily"), IsChecked = settings.CheckForUpdates, Margin = new Thickness(0, 4, 0, 4) };
        daily.Click += (_, _) =>
        {
            settings.CheckForUpdates = daily.IsChecked == true;
            settings.Save();
        };
        panel.Children.Add(daily);
        var state = new TextBlock { Style = (Style)FindResource("Hint") };
        panel.Children.Add(state);
        var notes = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 180, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed,
        };
        System.Windows.Automation.AutomationProperties.SetName(notes, Loc.Get("HumaUpdateNotes"));
        panel.Children.Add(notes);
        var check = new Button { Content = Loc.Get("HumaUpdatesCheck"), Margin = new Thickness(0, 0, 8, 0) };
        var install = new Button { Content = Loc.Get("HumaUpdateInstall"), Margin = new Thickness(0, 0, 8, 0) };
        var page = new Button { Content = Loc.Get("HumaUpdatePage") };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4), Children = { check, install, page } });
        var busy = false;
        string? outcome = null;

        void Show()
        {
            var found = Updates.Available;
            var text = found is not null ? Loc.Format("HumaUpdateAvailable", found.Version, Updates.Current)
                : Updates.LastError is not null ? Loc.Format("HumaUpdatesFailed", Updates.LastError)
                : Updates.NoReleases ? Loc.Format("HumaUpdatesNone", Updates.Current)
                : settings.LastUpdateCheck is { } last ? Loc.Format("HumaUpdatesNewest", Updates.Current, last.ToLocalTime().ToString("g", Loc.Culture))
                : Loc.Format("HumaUpdatesNever", Updates.Current);
            state.Text = outcome is null ? text : outcome + "\n" + text;
            notes.Text = found?.Notes ?? "";
            notes.Visibility = string.IsNullOrEmpty(notes.Text) ? Visibility.Collapsed : Visibility.Visible;
            install.Visibility = page.Visibility = found is not null ? Visibility.Visible : Visibility.Collapsed;
            install.IsEnabled = !busy && found?.Installer is not null;
            check.IsEnabled = !busy;
        }

        check.Click += async (_, _) =>
        {
            busy = true;
            outcome = null;
            state.Text = Loc.Get("HumaUpdatesLooking");
            check.IsEnabled = install.IsEnabled = false;
            await Updates.CheckAsync(announce: false);
            busy = false;
            Show();
        };
        install.Click += async (_, _) =>
        {
            if (Updates.Available is not { } release) return;
            if (!ConfirmDialog.Ask(Loc.Get("HumaUpdateInstall"), Loc.Format("HumaUpdateConfirm", release.Version))) return;
            busy = true;
            outcome = null;
            check.IsEnabled = install.IsEnabled = false;
            var error = await Updates.InstallAsync(release, new Progress<double>(p => state.Text = Loc.Format("HumaUpdateDownloading", (int)(p * 100))));
            busy = false;
            outcome = error is null ? Loc.Get("HumaUpdateStarted") : Loc.Format("HumaUpdateFailed", error);
            Show();
        };
        page.Click += (_, _) =>
        {
            if (Updates.Available is { } release) Launch.Open(release.Page);
        };
        void OnChanged() => Dispatcher.BeginInvoke(() => { if (!busy) Show(); });
        Updates.Changed += OnChanged;
        Unloaded += (_, _) => Updates.Changed -= OnChanged;
        Loaded += (_, _) => { Updates.Changed -= OnChanged; Updates.Changed += OnChanged; };
        Show();
    }

    /// <summary>
    /// PowerToys' Command Palette: HUMA's extension (HUMA's page and the gardens' page), installed or
    /// removed here whatever modules are on. Read again whenever the page is shown.
    /// </summary>
    private void AddCommandPalette(StackPanel panel)
    {
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaPaletteHeading"), Style = (Style)FindResource("Heading") });
        var state = new TextBlock { Style = (Style)FindResource("Hint") };
        var install = new Button { Content = Loc.Get("HumaPaletteInstall"), Margin = new Thickness(0, 0, 8, 0) };
        var remove = new Button { Content = Loc.Get("HumaPaletteRemove") };
        string? outcome = null; // the last install's or removal's result, until the next one
        var busy = false;
        panel.Children.Add(state);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4), Children = { install, remove } });

        void Show()
        {
            var palette = CommandPalette.Available;
            var installed = CommandPalette.ExtensionInstalled;
            var text = !palette ? Loc.Get("HumaPaletteMissing")
                : installed ? Loc.Get("HumaPaletteInstalled")
                : !CommandPalette.ExtensionShipped ? Loc.Get("HumaPaletteNotShipped")
                : !CommandPalette.CanInstallExtension ? Loc.Get("HumaPaletteNeedsDevMode")
                : CommandPalette.InstallSignsHere ? Loc.Get("HumaPaletteSignsHere")
                : Loc.Get("HumaPaletteNotInstalled");
            state.Text = outcome is null ? text : outcome + "\n" + text;
            install.Visibility = palette && !installed ? Visibility.Visible : Visibility.Collapsed;
            install.IsEnabled = !busy && CommandPalette.CanInstallExtension;
            remove.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            remove.IsEnabled = !busy;
        }

        async Task Change(bool add)
        {
            busy = true;
            outcome = null;
            state.Text = Loc.Get("HumaPaletteWorking");
            install.IsEnabled = remove.IsEnabled = false;
            var error = add ? await CommandPalette.InstallExtensionAsync() : await CommandPalette.RemoveExtensionAsync();
            busy = false;
            if (error is not null) outcome = Loc.Format(add ? "HumaPaletteInstallFailed" : "HumaPaletteRemoveFailed", error);
            Show();
        }

        install.Click += async (_, _) => await Change(true);
        remove.Click += async (_, _) => await Change(false);
        IsVisibleChanged += (_, _) => { if (IsVisible && !busy) Show(); };
        Show();
    }

    /// <summary>The daily backups of every setting: listed, one loaded back, one made now, their folder.</summary>
    private void AddBackups(StackPanel panel, Action restart)
    {
        panel.Children.Add(new TextBlock { Text = Loc.Get("HumaBackupsHeading"), Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = Loc.Format("HumaBackupsHint", SettingsBackups.Kept), Style = (Style)FindResource("Hint") });
        var list = new ComboBox { MinWidth = 260, Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(list, Loc.Get("HumaBackupsHeading"));
        var load = new Button { Content = Loc.Get("HumaBackupsLoad"), Margin = new Thickness(0, 0, 8, 0) };
        var now = new Button { Content = Loc.Get("HumaBackupsNow"), Margin = new Thickness(0, 0, 8, 0) };
        var open = new Button { Content = Loc.Get("HumaBackupsOpen") };
        var none = new TextBlock { Text = Loc.Get("HumaBackupsNone"), Style = (Style)FindResource("Hint") };
        panel.Children.Add(none);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4), Children = { list, load, now, open } });

        void Show()
        {
            var backups = SettingsBackups.List();
            list.Items.Clear();
            foreach (var backup in backups)
                list.Items.Add(new ComboBoxItem { Content = SettingsBackups.When(backup).ToString("f", Loc.Culture), Tag = backup.FullName });
            list.SelectedIndex = backups.Count > 0 ? 0 : -1;
            list.IsEnabled = load.IsEnabled = backups.Count > 0;
            none.Visibility = backups.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            open.IsEnabled = System.IO.Directory.Exists(SettingsBackups.Folder);
        }

        load.Click += (_, _) =>
        {
            if (list.SelectedItem is not ComboBoxItem { Tag: string file }) return;
            if (!SettingsTransfer.IsSettingsFile(file))
            {
                MessageBox.Show(Window.GetWindow(this)!, Loc.Get("HumaSettingsNotAFile"), Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!ConfirmDialog.Ask(Loc.Get("HumaBackupsLoad"), Loc.Format("HumaBackupsLoadConfirm", ((ComboBoxItem)list.SelectedItem).Content))) return;
            try
            {
                SettingsBackups.Now(); // how things are now, so loading the backup can be undone
                SettingsTransfer.Stage(file);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Log.Error("Loading a backup failed", ex);
                MessageBox.Show(Window.GetWindow(this)!, ex.Message, Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            restart();
        };
        now.Click += (_, _) =>
        {
            try { SettingsBackups.Now(); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Log.Error("Backing up the settings failed", ex);
                MessageBox.Show(Window.GetWindow(this)!, ex.Message, Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            Show();
        };
        open.Click += (_, _) => Launch.Explorer($"\"{SettingsBackups.Folder}\"");
        IsVisibleChanged += (_, _) => { if (IsVisible) Show(); };
        Show();
    }

    private string Filter => Loc.Get("HumaSettingsFilter") + " (*" + SettingsTransfer.Extension + ")|*" + SettingsTransfer.Extension;

    private void SaveSettings()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = Filter, FileName = "HDE " + DateTime.Today.ToString("yyyy-MM-dd") + SettingsTransfer.Extension };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { SettingsTransfer.Export(dialog.FileName); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving the settings file failed", ex);
            MessageBox.Show(Window.GetWindow(this)!, ex.Message, Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LoadSettings(Action restart)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Filter };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        // A copy of it from here on: what's shown to the user is what's loaded, even if the file changes meanwhile.
        var copy = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"huma-load-{Guid.NewGuid():N}.humasettings");
        try
        {
            System.IO.File.Copy(dialog.FileName, copy);
            LoadSettings(copy, restart);
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
        {
            Log.Error("Loading the settings file failed", ex);
            MessageBox.Show(Window.GetWindow(this)!, ex.Message, Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            try { System.IO.File.Delete(copy); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Error("Removing the copy of the settings file failed", ex); }
        }
    }

    private void LoadSettings(string file, Action restart)
    {
        if (!SettingsTransfer.IsSettingsFile(file))
        {
            MessageBox.Show(Window.GetWindow(this)!, Loc.Get("HumaSettingsNotAFile"), Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var starts = SettingsTransfer.Starts(file);
        var question = Loc.Get("HumaSettingsLoadConfirm");
        if (starts.Count > 0) question += "\n\n" + Loc.Get("HumaLoadStarts");
        if (!ConfirmDialog.Ask(Loc.Get("HumaSettingsLoad"), question, starts)) return;
        SettingsTransfer.Stage(file);
        restart();
    }
}
