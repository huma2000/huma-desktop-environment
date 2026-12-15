using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jardines.Models;
using Jardines.Services;

namespace Jardines.Views;

/// <summary>
/// "Search and quick look": Jardines' own, or PowerToys' Command Palette and Peek when PowerToys is
/// installed, with buttons to install PowerToys and the Jardines extension for the Command Palette.
/// Shown in the settings (General) and in the setup wizard. Choices apply at once; what PowerToys
/// has is checked again whenever something here changes, and when the panel is shown.
/// </summary>
public sealed class PowerToysPanel : StackPanel
{
    private readonly GardenManager _manager;
    private readonly TextBlock _status = Hint("");
    private readonly Button _installPowerToys = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 8) };
    private readonly RadioButton _searchJardines = new() { GroupName = "SearchWith", Margin = new Thickness(0, 3, 0, 3) };
    private readonly RadioButton _searchPalette = new() { GroupName = "SearchWith", Margin = new Thickness(0, 3, 0, 3) };
    private readonly TextBlock _paletteNote = Hint("");
    private readonly Button _installExtension = new() { Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _removeExtension = new();
    private readonly RadioButton _lookJardines = new() { GroupName = "QuickLookWith", Margin = new Thickness(0, 3, 0, 3) };
    private readonly RadioButton _lookPeek = new() { GroupName = "QuickLookWith", Margin = new Thickness(0, 3, 0, 3) };
    private readonly TextBlock _peekNote = Hint("");
    private readonly TextBlock _clashes = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly Button _changeShortcuts = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
    private bool _busy, _updating;

    /// <param name="heading">Show the panel's own heading (the wizard has a page heading instead).</param>
    public PowerToysPanel(GardenManager manager, bool heading = true)
    {
        _manager = manager;
        if (heading)
        {
            var h = new TextBlock { Text = Loc.Get("PtHeading") };
            h.SetResourceReference(StyleProperty, "Heading");
            Children.Add(h);
        }
        Children.Add(_status);
        _installPowerToys.Content = Loc.Get("PtInstall");
        _installPowerToys.Click += async (_, _) => await InstallPowerToysAsync();
        Children.Add(_installPowerToys);

        Children.Add(Label("PtSearchLabel"));
        _searchJardines.Content = Loc.Get("PtSearchJardines");
        _searchPalette.Content = Loc.Get("PtSearchPalette");
        _searchJardines.Checked += (_, _) => Choose(SearchWith.Jardines);
        _searchPalette.Checked += (_, _) => Choose(SearchWith.CommandPalette);
        Children.Add(_searchJardines);
        Children.Add(_searchPalette);
        _paletteNote.Margin = new Thickness(20, 0, 0, 4);
        Children.Add(_paletteNote);
        var extensionButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 0, 8) };
        _installExtension.Content = Loc.Get("PtInstallExtension");
        _removeExtension.Content = Loc.Get("PtRemoveExtension");
        _installExtension.Click += async (_, _) => await ExtensionAsync(install: true);
        _removeExtension.Click += async (_, _) => await ExtensionAsync(install: false);
        extensionButtons.Children.Add(_installExtension);
        extensionButtons.Children.Add(_removeExtension);
        Children.Add(extensionButtons);

        Children.Add(Label("PtQuickLookLabel"));
        _lookJardines.Content = Loc.Get("PtQuickLookJardines");
        _lookPeek.Content = Loc.Get("PtQuickLookPeek");
        _lookJardines.Checked += (_, _) => Choose(QuickLookWith.Jardines);
        _lookPeek.Checked += (_, _) => Choose(QuickLookWith.PowerToysPeek);
        Children.Add(_lookJardines);
        Children.Add(_lookPeek);
        _peekNote.Margin = new Thickness(20, 0, 0, 4);
        Children.Add(_peekNote);

        _clashes.SetResourceReference(TextBlock.FontSizeProperty, "Huma.FontSizeHint");
        _clashes.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Error");
        Children.Add(_clashes);
        _changeShortcuts.Content = Loc.Get("PtChangeShortcuts");
        _changeShortcuts.Click += (_, _) => SettingsPanel.OpenShortcuts(_manager);
        Children.Add(_changeShortcuts);

        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        Refresh();
    }

    private static TextBlock Hint(string text)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(StyleProperty, "Hint");
        return t;
    }

    private static TextBlock Label(string key) =>
        new() { Text = Loc.Get(key), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) };

    private AppConfig Config => _manager.Config;

    /// <summary>Reads what PowerToys has now and shows it.</summary>
    public void Refresh()
    {
        _updating = true;
        try
        {
            var version = PowerToys.InstalledVersion();
            _status.Text = version is null ? Loc.Get("PtStatusMissing") : Loc.Format("PtStatusInstalled", version.ToString(3));
            _installPowerToys.Visibility = version is null ? Visibility.Visible : Visibility.Collapsed;
            _installPowerToys.IsEnabled = !_busy;

            // ---- search
            var palette = PowerToys.CommandPaletteAvailable;
            var extension = PowerToys.ExtensionInstalled;
            _searchPalette.IsEnabled = palette;
            _searchJardines.IsChecked = Config.SearchWith == SearchWith.Jardines || !palette;
            _searchPalette.IsChecked = Config.SearchWith == SearchWith.CommandPalette && palette;
            string note;
            if (!palette) note = Loc.Get("PtPaletteMissing");
            else if (extension) note = Loc.Get("PtExtensionInstalled");
            else if (!PowerToys.ExtensionShipped) note = Loc.Get("PtExtensionNotShipped");
            else if (!PowerToys.CanInstallExtension) note = Loc.Get("PtExtensionNeedsDevMode");
            else note = PowerToys.InstallSignsHere ? Loc.Get("PtExtensionMissing") + "\n" + Loc.Get("PtExtensionSignsHere") : Loc.Get("PtExtensionMissing");
            if (_paletteNote.Tag is string result) note = result + "\n" + note; // the last install's outcome stays until the next one
            _paletteNote.Text = note;
            _installExtension.Visibility = palette && !extension ? Visibility.Visible : Visibility.Collapsed;
            _installExtension.IsEnabled = !_busy && PowerToys.CanInstallExtension;
            _removeExtension.Visibility = extension ? Visibility.Visible : Visibility.Collapsed;
            _removeExtension.IsEnabled = !_busy;

            // ---- quick look
            var peek = PowerToys.PeekAvailable;
            _lookPeek.IsEnabled = peek;
            _lookJardines.IsChecked = Config.QuickLookWith == QuickLookWith.Jardines || !peek;
            _lookPeek.IsChecked = Config.QuickLookWith == QuickLookWith.PowerToysPeek && peek;
            var peekKeys = peek ? PowerToys.PeekShortcuts() : null;
            _peekNote.Text = !peek ? Loc.Get("PtPeekMissing")
                : Loc.Format("PtPeekHint", peekKeys!.SpaceToActivate ? Loc.Format("PtPeekKeysWithSpace", peekKeys.Shortcut) : peekKeys.Shortcut);

            // ---- shortcuts both want
            var clashes = new List<string>();
            if (palette && PowerToys.CommandPaletteShortcut() is { } paletteKey && Gestures.SameShortcut(paletteKey, Config.Shortcuts.Peek))
                clashes.Add(Loc.Format("PtClashPalette", paletteKey));
            // (Peek's own shortcut is no clash: Peek only reacts to it while File Explorer or the desktop is in front.)
            _clashes.Text = string.Join("\n", clashes);
            _clashes.Visibility = _changeShortcuts.Visibility = clashes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updating = false;
        }
    }

    private void Choose(SearchWith with)
    {
        if (_updating || Config.SearchWith == with) return;
        Config.SearchWith = with;
        _manager.RequestSave();
    }

    private void Choose(QuickLookWith with)
    {
        if (_updating || Config.QuickLookWith == with) return;
        Config.QuickLookWith = with;
        _manager.RequestSave();
    }

    private async Task InstallPowerToysAsync()
    {
        _busy = true;
        _status.Text = Loc.Get(PowerToys.WingetExe() is null ? "PtInstallStore" : "PtInstalling");
        _installPowerToys.IsEnabled = false;
        var installed = await PowerToys.InstallAsync();
        _busy = false;
        Refresh();
        if (PowerToys.WingetExe() is not null && !installed && !PowerToys.IsInstalled) _status.Text = Loc.Get("PtInstallFailed");
    }

    private async Task ExtensionAsync(bool install)
    {
        _busy = true;
        _paletteNote.Tag = null;
        _paletteNote.Text = Loc.Get("PtWorking");
        _installExtension.IsEnabled = _removeExtension.IsEnabled = false;
        var error = install ? await PowerToys.InstallExtensionAsync() : await PowerToys.RemoveExtensionAsync();
        _busy = false;
        if (error is not null) _paletteNote.Tag = Loc.Format(install ? "PtExtensionFailed" : "PtRemoveFailed", error);
        else if (!install || PowerToys.CommandPaletteAvailable)
        {
            // Installed to be used: make it the search. Removed: back to Jardines' own.
            Config.SearchWith = install ? SearchWith.CommandPalette : SearchWith.Jardines;
            _manager.RequestSave();
        }
        Refresh();
    }
}
