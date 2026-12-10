using System.Windows;
using System.Windows.Controls;

namespace Huma;

/// <summary>
/// HUMA's one settings window: a list of pages on the left (HUMA's own first, then each module's),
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

        // Modules' pages first (what people come for), HUMA's own last.
        foreach (var module in modules)
        {
            try { _pages.AddRange(module.SettingsPages()); }
            catch (Exception ex) { Log.Error($"The {module.Id} module's settings pages failed", ex); }
        }
        _pages.Add(new SettingsPage(ShortcutsPage.PageId, Loc.Get("HumaShortcutsTitle"), () => new ShortcutsPage()));
        _pages.Add(new SettingsPage(AppearancePage.PageId, Loc.Get("HumaAppearanceTitle"), () => new AppearancePage(modules)));
        _pages.Add(new SettingsPage("huma", Loc.Get("HumaPageTitle"), () => new HumaPage(settings, restart)));

        _nav.SetResourceReference(BackgroundProperty, "Huma.InputBackground");
        foreach (var page in _pages) _nav.Items.Add(new ListBoxItem { Content = page.Title, Tag = page, Padding = new Thickness(10, 7, 10, 7) });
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

    /// <summary>Opens the window (or brings it forward) on a page; null: the one shown, or the first.</summary>
    public static void Open(IReadOnlyList<IHumaModule> modules, HostSettings settings, string? pageId, Action restart)
    {
        _open ??= new SettingsWindow(modules, settings, restart);
        var w = _open;
        var item = w._nav.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((SettingsPage)i.Tag).Id == pageId)
                   ?? (w._nav.SelectedItem as ListBoxItem) ?? w._nav.Items.OfType<ListBoxItem>().FirstOrDefault();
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

/// <summary>HUMA's own page: which modules are on.</summary>
internal sealed class HumaPage : ScrollViewer
{
    public HumaPage(HostSettings settings, Action restart)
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
        var startedWith = ModuleCatalog.Known.ToDictionary(e => e.Id, e => settings.IsOn(e.Id));
        foreach (var entry in ModuleCatalog.Known)
        {
            var box = new CheckBox { Content = Loc.Get(entry.DescriptionKey), IsChecked = settings.IsOn(entry.Id), Margin = new Thickness(0, 4, 0, 4) };
            box.Click += (_, _) =>
            {
                settings.Modules[entry.Id] = box.IsChecked == true;
                settings.Save();
                var changed = ModuleCatalog.Known.Any(k => settings.IsOn(k.Id) != startedWith[k.Id]);
                note.Visibility = restartButton.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            };
            panel.Children.Add(box);
        }
        if (!ModuleCatalog.Known.Any(e => settings.IsOn(e.Id)))
            panel.Children.Add(new TextBlock { Text = Loc.Get("HumaNoModules"), Style = (Style)FindResource("Hint") });
        panel.Children.Add(note);
        panel.Children.Add(restartButton);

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
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = Filter, FileName = "HUMA " + DateTime.Today.ToString("yyyy-MM-dd") + SettingsTransfer.Extension };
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
        if (!SettingsTransfer.IsSettingsFile(dialog.FileName))
        {
            MessageBox.Show(Window.GetWindow(this)!, Loc.Get("HumaSettingsNotAFile"), Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!ConfirmDialog.Ask(Loc.Get("HumaSettingsLoad"), Loc.Get("HumaSettingsLoadConfirm"))) return;
        try { SettingsTransfer.Stage(dialog.FileName); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error("Putting the settings file aside failed", ex);
            MessageBox.Show(Window.GetWindow(this)!, ex.Message, Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        restart();
    }
}
