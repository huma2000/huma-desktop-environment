using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Gardens.Native;
using Gardens.Models;
using Gardens.Services;

namespace Gardens.Views;

/// <summary>
/// The Gardens module's page in HUMA's settings window, as an alternative to the right-click
/// menus: its app-wide options on the General tab, and each garden's options on the Gardens tab.
/// Changes apply as you make them.
/// </summary>
public partial class SettingsPanel : UserControl
{
    /// <summary>The page while HUMA's settings window shows it (made when the window opens).</summary>
    private static SettingsPanel? _open;

    private readonly GardenManager _manager;
    private GardenModel? _garden;
    private SortRule? _rule;
    /// <summary>Filling the controls: their change events must not write back. True until set up (XAML loading fires them too).</summary>
    private bool _loading = true;

    /// <summary>The settings window this page is in (owner of its dialogs and message boxes).</summary>
    private Window? OwnerWindow => Window.GetWindow(this);

    /// <summary>Made by HUMA's settings window (see GardensModule.SettingsPages).</summary>
    internal SettingsPanel(GardenManager manager)
    {
        InitializeComponent();
        _manager = manager;
        Localize();
        LoadGeneral();
        BuildShortcutsPage();
        RefreshGardenList(null);
        LoadRules(null);
        _open = this;
        HumaSettings.Activated += OnWindowActivated;
        HumaSettings.Closed += OnWindowClosed;
        _manager.ConfigChanged += OnConfigChanged;
        _shown = Shown();
    }

    /// <summary>The settings as this page's controls show them (written when they were filled or written back).</summary>
    private string _shown;
    private bool _refreshing;

    private static void Later(Action act)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            act();
        };
        timer.Start();
    }

    private string Shown() => System.Text.Json.JsonSerializer.Serialize(_manager.Config);

    /// <summary>
    /// The settings changed: if not by this page (a garden's menu, a double-click on its title…), the
    /// General tab and the garden shown are filled again, so the next edit here never writes back values
    /// from before. Gardens don't activate the settings window, so <see cref="OnWindowActivated"/> misses them.
    /// </summary>
    private void OnConfigChanged()
    {
        if (_refreshing) return;
        _refreshing = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _refreshing = false;
            if (_open != this) return;
            // Dragging a slider or a list open here, or typing in a box that's written when left: after.
            if (Mouse.Captured is not null || Keyboard.FocusedElement is TextBox box && box != TitleBox && IsAncestorOf(box))
            {
                Later(OnConfigChanged);
                return;
            }
            var now = Shown();
            if (now == _shown) return;
            var was = _loading;
            LoadGeneral();
            LoadGarden(_garden);
            _loading = was;
            _shown = Shown();
        });
    }

    /// <summary>Gardens, pages or rules may have changed meanwhile (menus, drawing a garden…).</summary>
    private void OnWindowActivated()
    {
        RefreshGardenList(_garden);
        LoadRules(_rule);
        LoadPages();
        LoadActions();
        (PowerToysHost.Content as PowerToysPanel)?.Refresh(); // PowerToys may have been installed meanwhile
    }

    private void OnWindowClosed()
    {
        _manager.ConfigChanged -= OnConfigChanged;
        HumaSettings.Activated -= OnWindowActivated;
        HumaSettings.Closed -= OnWindowClosed;
        if (_open == this) _open = null;
        Hotkeys.Suspend(false); // in case it closed while a shortcut box was recording
    }

    /// <summary>The page's id in HUMA's settings window.</summary>
    public const string PageId = "gardens";

    /// <summary>Opens HUMA's settings on this page (or brings them to the front), optionally on one garden.</summary>
    public static void Open(GardenManager manager, GardenModel? garden = null)
    {
        HumaSettings.Open(PageId); // makes the page if the window wasn't open
        if (_open is null || garden is null) return;
        _open.Tabs.SelectedItem = _open.GardensTab;
        _open.RefreshGardenList(garden);
    }

    /// <summary>Opens the Rules tab, on a rule for this garden (a new one if it has none).</summary>
    public static void OpenRules(GardenManager manager, GardenModel garden)
    {
        Open(manager);
        if (_open is not { } w) return;
        w.Tabs.SelectedItem = w.RulesTab;
        var rule = manager.Config.Rules.FirstOrDefault(r => r.Garden == garden.Id);
        if (rule is null)
        {
            rule = new SortRule { Garden = garden.Id, Kind = RuleKind.Files };
            manager.Config.Rules.Add(rule);
            manager.RequestSave();
        }
        w.LoadRules(rule);
    }

    // ------------------------------------------------------------ helpers

    private static ComboBoxItem Item(string text, object tag) => new() { Content = text, Tag = tag };

    private static void Fill(ComboBox box, IEnumerable<(string Text, object Tag)> items)
    {
        box.Items.Clear();
        foreach (var (text, tag) in items) box.Items.Add(Item(text, tag));
    }

    private static void Select(ComboBox box, object? tag)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, tag));
    }

    /// <summary>The "More colors…" entry at the end of a color list.</summary>
    private static readonly object MoreTag = new();

    private static void AddMore(ComboBox box) => box.Items.Add(Item(Loc.Get("ColorPickerMore"), MoreTag));

    /// <summary>
    /// When "More colors…" is the choice, asks for any color and selects it in the list (adding it);
    /// false when that was cancelled (the list goes back to <paramref name="current"/>).
    /// </summary>
    private bool TakeMore(ComboBox box, string? current)
    {
        if (box.SelectedItem is not ComboBoxItem { Tag: var tag } || tag != MoreTag) return true;
        var chosen = ColorPicker.Ask(ThemeSpec.Parse(current ?? "") is { } now ? ThemeSpec.Format(now) : null);
        var was = _loading;
        _loading = true;
        var keep = chosen ?? current ?? "";
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is string t && string.Equals(t, keep, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            item = Item(keep, keep);
            box.Items.Insert(box.Items.Count - 1, item);
        }
        box.SelectedItem = item;
        _loading = was;
        return chosen is not null;
    }

    private static T? Selected<T>(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: T value } ? value : default;

    private void Localize()
    {
        GeneralTab.Header = Loc.Get("SettingsGeneral");
        GardensTab.Header = Loc.Get("SettingsGardens");

        H_App.Text = Loc.Get("GardensName");
        H_Interface.Text = Loc.Get("SettingsInterface");
        L_Language.Text = Loc.Get("Language");
        L_Theme.Text = Loc.Get("ThemeMenu");
        StartWithWindowsBox.Content = Loc.Get("StartWithWindows");
        ShellMenuBox.Content = Loc.Get("ShellMenuEntries");
        T_ShellMenuHint.Text = Loc.Get("ShellMenuEntriesHint");
        H_Desktop.Text = Loc.Get("SettingsDesktop");
        L_DesktopLook.Text = Loc.Get("DesktopLook");
        T_DesktopLookHint.Text = Loc.Get("DesktopLookHint");
        L_DesktopIconSize.Text = Loc.Get("DesktopIconSize");
        T_DesktopIconSizeHint.Text = Loc.Get("DesktopIconSizeHint");
        PushAsideBox.Content = Loc.Get("PushIconsAside");
        L_SpacingH.Text = Loc.Get("IconSpacingHorizontal");
        L_SpacingV.Text = Loc.Get("IconSpacingVertical");
        SpacingResetButton.Content = Loc.Get("ResetButton");
        T_SpacingHint.Text = Loc.Get("IconSpacingHint");
        H_QuickHide.Text = Loc.Get("QuickHideHeading");
        QuickHideLooseBox.Content = Loc.Get("QuickHideKeepsLoose");
        AutoHideBox.Content = Loc.Get("HideWhenNotInUse");
        PeekTaskbarBox.Content = Loc.Get("PeekTaskbarButton");
        L_QuickHideExceptions.Text = Loc.Get("QuickHideExceptions");
        T_QuickHideExceptionsHint.Text = Loc.Get("QuickHideExceptionsHint");
        L_PeekBackground.Text = Loc.Get("PeekBackground");
        AutoHideScrollbarsBox.Content = Loc.Get("AutoHideScrollbars");
        H_Snapping.Text = Loc.Get("SnappingMenu");
        SnapEdgesBox.Content = Loc.Get("SnapToEdges");
        SnapGardensBox.Content = Loc.Get("SnapToGardens");
        SnapGridBox.Content = Loc.Get("SnapToGrid");
        L_GridSize.Text = Loc.Get("GridSize");
        T_SnapHint.Text = Loc.Get("SnapHint");

        NewGardenButton.Content = Loc.Get("NewGarden");
        NewPortalButton.Content = Loc.Get("NewPortal");
        NewWidgetGardenButton.Content = Loc.Get("NewWidgetGarden");
        L_Title.Text = Loc.Get("GardenTitleLabel");
        L_Folder.Text = Loc.Get("PortalFolder");
        OpenFolderButton.Content = Loc.Get("OpenFolder");
        RolledUpBox.Content = Loc.Get("RolledUpSetting");
        DockRollBox.Content = Loc.Get("RollUpWhenDocked");
        LockedBox.Content = Loc.Get("LockGarden");
        L_IconStyle.Text = Loc.Get("IconStyleMenu");
        T_IconStyleHint.Text = Loc.Get("IconStyleHint");
        L_Overflow.Text = Loc.Get("OverflowMenu");
        L_Rules.Text = Loc.Get("AutoSortRulesTitle");
        H_Look.Text = Loc.Get("AppearanceMenu");
        L_Color.Text = Loc.Get("Color");
        L_Opacity.Text = Loc.Get("Opacity");
        BlurBox.Content = Loc.Get("BlurBackground");
        MicaBox.Content = Loc.Get("MicaSetting");
        L_Corners.Text = Loc.Get("CornersMenu");
        H_Privacy.Text = Loc.Get("FadePrivacyHeading");
        L_Fade.Text = Loc.Get("FadeMenu");
        PrivateNamesBox.Content = Loc.Get("PrivateNamesMenu");
        PrivateTitleBox.Content = Loc.Get("PrivateTitleMenu");
        H_Looks.Text = Loc.Get("LooksHeading");
        L_IconTint.Text = Loc.Get("IconTint");
        EyedropperButton.Content = Loc.Get("ColorPickerMore");
        L_TintScope.Text = Loc.Get("TintScope");
        L_TintStrength.Text = Loc.Get("TintStrength");
        FadeLooseBox.Content = Loc.Get("FadeLooseIcons");
        PrivateLooseBox.Content = Loc.Get("PrivateLooseNames");
        RevealDesktopBox.Content = Loc.Get("RevealWhenDesktopActive");
        HideOverlaysBox.Content = Loc.Get("HideIconOverlays");
        T_LooksHint.Text = Loc.Get("LooksHint");
        H_TitleLook.Text = Loc.Get("TitleMenu");
        L_Font.Text = Loc.Get("TitleFont");
        L_TitleSize.Text = Loc.Get("TitleSize");
        BoldBox.Content = Loc.Get("TitleBold");
        L_Align.Text = Loc.Get("TitleAlign");
        L_TitleIcon.Text = Loc.Get("TitleIcon");
        ChooseIconButton.Content = Loc.Get("ChooseTitleIconMenu");
        ClearIconButton.Content = Loc.Get("NoTitleIcon");
        HideTitleBox.Content = Loc.Get("HideTitle");
        H_Items.Text = Loc.Get("ItemsHeading");
        L_View.Text = Loc.Get("ViewMenu");
        L_IconSize.Text = Loc.Get("IconSizeMenu");
        ShowLabelsBox.Content = Loc.Get("ShowLabels");
        ThumbnailsBox.Content = Loc.Get("ShowThumbnails");
        L_LabelLines.Text = Loc.Get("LabelLinesSetting");
        DeleteButton.Content = Loc.Get("DeleteGarden");

        H_Pages.Text = Loc.Get("PagesHeading");
        WheelPagesBox.Content = Loc.Get("WheelSwitchesPages");
        AddPageButton.Content = Loc.Get("NewPageMenu");
        RenamePageButton.Content = Loc.Get("RenameButton");
        DeletePageButton.Content = Loc.Get("DeleteButton");
        T_PagesHint.Text = Loc.Get("PagesHint");
        L_PageWallpaper.Text = Loc.Get("PageWallpaper");
        PageWallpaperButton.Content = Loc.Get("PictureChoose");
        PageWallpaperClearButton.Content = Loc.Get("PageWallpaperWindows");
        T_PageWallpaperHint.Text = Loc.Get("PageWallpaperHint");

        H_Actions.Text = Loc.Get("SettingsActions");
        SearchButton.Content = Loc.Get("SearchMenu");
        SetupButton.Content = Loc.Get("SetupMenu");
        ApplyRulesGeneralButton.Content = Loc.Get("ApplyRules");
        FixArrangeButton.Content = Loc.Get("FixAutoArrange");
        H_Snapshots.Text = Loc.Get("Snapshots");
        SaveSnapshotButton.Content = Loc.Get("SaveSnapshot");
        RestoreSnapshotButton.Content = Loc.Get("RestoreButton");
        H_Backups.Text = Loc.Get("Backups");
        T_BackupsHint.Text = Loc.Format("BackupsHint", ConfigStore.BackupsKept);
        RestoreBackupButton.Content = Loc.Get("RestoreButton");
        OpenBackupsButton.Content = Loc.Get("OpenBackupsFolder");
        H_Displays.Text = Loc.Get("DisplayLayouts");
        ScreenMovesButton.Content = Loc.Get("ScreenMovesButton");
        ReapplyLayoutButton.Content = Loc.Get("ReapplyLayout");
        ForgetLayoutsButton.Content = Loc.Get("ForgetLayouts");
        OpenSettingsFolderButton.Content = Loc.Get("OpenSettingsFolder");
        DebugPackageButton.Content = Loc.Get("DebugPackageMenu");
        ExitButton.Content = Loc.Get("ExitGardens");

        NewPageForGardenButton.Content = Loc.Get("NewPageMenu");
        L_Sort.Text = Loc.Get("SortIcons");
        SortButtons.Children.Clear();
        foreach (var (key, by) in GardenOptions.Sorts) AddSortButton(Loc.Get(key), by);
        AddSortButton(Loc.Get("SortReverse"), null);
        L_TitleOpacity.Text = Loc.Get("TitleOpacity");
        TitleOpacityAutoBox.Content = Loc.Get("Automatic");

        L_Page.Text = Loc.Get("PageLabel");
        EditRulesButton.Content = Loc.Get("EditRulesButton");
        H_Tabs.Text = Loc.Get("TabsMenu");
        AddTabButton.Content = Loc.Get("NewTabMenu");
        RenameTabButton.Content = Loc.Get("RenameButton");
        DeleteTabButton.Content = Loc.Get("DeleteButton");
        T_TabsHint.Text = Loc.Get("TabsHint");
        TabToGardenButton.Content = Loc.Get("TabToGardenButton");
        BrowseInPlaceBox.Content = Loc.Get("BrowseInPlace");
        ReturnHomeBox.Content = Loc.Get("ReturnHomeOnLeave");
        L_TabColor.Text = Loc.Get("TabColorMenu");
        L_TabStyle.Text = Loc.Get("TabStyleMenu");
        CopyStyleButton.Content = Loc.Get("CopyStyleButton");
        PasteStyleButton.Content = Loc.Get("PasteStyleButton");

        RulesTab.Header = Loc.Get("SettingsRules");
        T_RulesOrder.Text = Loc.Get("RulesOrderHint");
        AddRuleButton.Content = Loc.Get("AddRuleButton");
        DeleteRuleButton.Content = Loc.Get("DeleteButton");
        RuleUpButton.Content = Loc.Get("MoveUpButton");
        RuleDownButton.Content = Loc.Get("MoveDownButton");
        ApplyRulesButton.Content = Loc.Get("ApplyRules");
        RuleEnabledBox.Content = Loc.Get("RuleEnabled");
        L_RuleGarden.Text = Loc.Get("RuleGarden");
        L_RuleTab.Text = Loc.Get("RuleTab");
        H_RuleWhen.Text = Loc.Get("RuleWhen");
        L_RuleKind.Text = Loc.Get("RuleKind");
        L_RuleExtensions.Text = Loc.Get("RuleExtensions");
        L_RulePattern.Text = Loc.Get("RuleNamePattern");
        T_RulePatternHint.Text = Loc.Get("RuleNamePatternHint");
        L_RuleExact.Text = Loc.Get("RuleExactNames");
        L_RuleTarget.Text = Loc.Get("RuleTarget");
        T_RuleTargetHint.Text = Loc.Get("RuleTargetHint");
        L_RuleRegex.Text = Loc.Get("RuleRegex");
        L_RuleSize.Text = Loc.Get("RuleSize");
        L_RuleDate.Text = Loc.Get("RuleModified");
        L_RuleDays.Text = Loc.Get("RuleDaysUnit");
        L_RuleLabel.Text = Loc.Get("RuleLabel");
        T_RuleHint.Text = Loc.Get("RuleHint");
    }

    // ------------------------------------------------------------ General tab

    private void LoadGeneral()
    {
        _loading = true;
        var c = _manager.Config;

        Fill(LanguageBox, new[] { (Loc.Get("LanguageAuto"), (object)Loc.Automatic) }.Concat(Loc.Languages.Select(l => (l.Name, (object)l.Code))));
        Select(LanguageBox, Loc.Languages.Any(l => l.Code == c.Language) ? c.Language : Loc.Automatic);

        Fill(ThemeBox, new[] { ("ThemeAuto", AppTheme.Auto), ("ThemeLight", AppTheme.Light), ("ThemeDark", AppTheme.Dark) }
            .Select(t => (Loc.Get(t.Item1), (object)t.Item2)));
        Select(ThemeBox, Theme.Spec.Mode);
        StartWithWindowsBox.IsChecked = StartupRegistration.IsEnabled;
        ShellMenuBox.IsChecked = c.ShellMenuEntries;

        Fill(DesktopLookBox, new[] { ("DesktopLookHde", DesktopLook.DrawnByHde), ("DesktopLookExplorer", DesktopLook.ExplorerIcons) }
            .Select(t => (Loc.Get(t.Item1), (object)t.Item2)));
        Select(DesktopLookBox, c.Desktop ?? DesktopLook.ExplorerIcons);

        Fill(DesktopIconSizeBox, new[] { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 96) }.Select(t => (Loc.Get(t.Item1), (object)t.Item2)));
        Select(DesktopIconSizeBox, _manager.DesktopIconSize);

        PushAsideBox.IsChecked = c.PushIconsAside;
        LoadSpacing();
        QuickHideLooseBox.IsChecked = c.QuickHideKeepsLooseIcons;
        AutoHideBox.IsChecked = c.HideWhenDesktopNotInUse;
        PeekTaskbarBox.IsChecked = c.PeekTaskbarButton;
        QuickHideExceptionsBox.Text = c.QuickHideExceptions;
        Fill(PeekBackgroundBox, new[] { ("PeekBackgroundNone", PeekBackground.None), ("PeekBackgroundDim", PeekBackground.Dim), ("PeekBackgroundBlur", PeekBackground.Blur) }
            .Select(t => (Loc.Get(t.Item1), (object)t.Item2)));
        Select(PeekBackgroundBox, c.PeekBackground);
        AutoHideScrollbarsBox.IsChecked = c.AutoHideScrollbars;
        SnapEdgesBox.IsChecked = c.SnapToEdges;
        SnapGardensBox.IsChecked = c.SnapToGardens;
        SnapGridBox.IsChecked = c.SnapToGrid;
        GridSizeSlider.Value = Math.Clamp(c.GridSize, 4, 64);
        GridSizeText.Text = $"{GridSizeSlider.Value:0}";
        WheelPagesBox.IsChecked = c.WheelSwitchesPages;
        LoadLooks();
        _loading = false;
        LoadPages();
        LoadActions();
    }

    /// <summary>The state-dependent parts of the General tab: show/hide, peek, snapshots, display layouts.</summary>
    private void LoadActions()
    {
        ToggleGardensButton.Content = Loc.Get(_manager.GardensHidden ? "ShowGardens" : "HideGardens");
        PeekButton.Content = Loc.Get(_manager.IsPeeking ? "EndPeekMenu" : "PeekMenu");
        FixArrangeButton.Visibility = _manager.ArrangeBlocked ? Visibility.Visible : Visibility.Collapsed;
        ActionResult.Visibility = string.IsNullOrEmpty(ActionResult.Text) ? Visibility.Collapsed : Visibility.Visible;

        var selected = (SnapshotList.SelectedItem as ListBoxItem)?.Tag as string;
        SnapshotList.Items.Clear();
        foreach (var file in _manager.Store.ListSnapshots())
            SnapshotList.Items.Add(new ListBoxItem { Content = Path.GetFileNameWithoutExtension(file), Tag = file });
        if (SnapshotList.Items.Count == 0)
            SnapshotList.Items.Add(new ListBoxItem { Content = Loc.Get("SnapshotsNone"), IsEnabled = false });
        SnapshotList.SelectedItem = SnapshotList.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string?)i.Tag == selected);
        RestoreSnapshotButton.IsEnabled = SelectedSnapshot is not null;
        LoadBackups();

        DisplaysText.Text = _manager.Display.Describe();
        LayoutsText.Text = Loc.Format("LayoutsRemembered", _manager.SavedLayoutCount);
    }

    private void LoadBackups()
    {
        var selected = SelectedBackup;
        BackupList.Items.Clear();
        foreach (var file in _manager.Store.ListBackups())
        {
            var day = ConfigStore.BackupDate(file)!.Value;
            var gardens = _manager.Store.LoadFrom(file)?.Gardens.Count;
            var text = gardens is { } n
                ? Loc.Format("BackupItem", day.ToString("D", Loc.Culture), n)
                : Loc.Format("BackupUnreadable", day.ToString("D", Loc.Culture));
            BackupList.Items.Add(new ListBoxItem { Content = text, Tag = gardens is null ? null : file, IsEnabled = gardens is not null });
        }
        if (BackupList.Items.Count == 0)
            BackupList.Items.Add(new ListBoxItem { Content = Loc.Get("BackupsNone"), IsEnabled = false });
        BackupList.SelectedItem = BackupList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is string t && t == selected);
        RestoreBackupButton.IsEnabled = SelectedBackup is not null;
    }

    private string? SelectedBackup => (BackupList.SelectedItem as ListBoxItem)?.Tag as string;

    private void OnBackupSelected(object sender, SelectionChangedEventArgs e) =>
        RestoreBackupButton.IsEnabled = SelectedBackup is not null;

    private void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        if (SelectedBackup is not { } file) return;
        var day = ConfigStore.BackupDate(file)!.Value.ToString("D", Loc.Culture);
        if (MessageBox.Show(OwnerWindow!, Loc.Format("ConfirmRestoreBackup", day), Loc.Get("GardensName"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!_manager.RestoreBackup(file)) return;
        // Every setting may have changed, the language too.
        Localize();
        LoadGeneral();
        RefreshGardenList(null);
        LoadRules(null);
        BuildShortcutsPage();
        ActionResult.Text = Loc.Format("BackupRestored", ConfigStore.BackupDate(file)!.Value.ToString("D", Loc.Culture)); // in the restored language
        ActionResult.Visibility = Visibility.Visible;
    }

    private void OnOpenBackups(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_manager.Store.BackupFolder);
        Launch.Explorer($"\"{_manager.Store.BackupFolder}\"");
    }

    private string? SelectedSnapshot => (SnapshotList.SelectedItem as ListBoxItem)?.Tag as string;

    private void OnSnapshotSelected(object sender, SelectionChangedEventArgs e) =>
        RestoreSnapshotButton.IsEnabled = SelectedSnapshot is not null;

    private void OnToggleGardens(object sender, RoutedEventArgs e)
    {
        _manager.ToggleQuickHide();
        LoadActions();
    }

    private void OnSearch(object sender, RoutedEventArgs e) => SearchWindow.Open(_manager);

    private void OnPeek(object sender, RoutedEventArgs e)
    {
        _manager.TogglePeek();
        LoadActions();
    }

    private void OnRunSetup(object sender, RoutedEventArgs e) => SetupWizard.Run(_manager);

    private void OnApplyRulesGeneral(object sender, RoutedEventArgs e)
    {
        ActionResult.Text = Loc.Format("RulesApplied", _manager.ApplyRulesNow());
        ActionResult.Visibility = Visibility.Visible;
    }

    private void OnFixArrange(object sender, RoutedEventArgs e)
    {
        _manager.FixArrangeFlags();
        LoadActions();
    }

    private void OnSaveSnapshot(object sender, RoutedEventArgs e)
    {
        _manager.SaveSnapshot();
        ActionResult.Text = "";
        LoadActions();
        SnapshotList.SelectedIndex = 0; // newest first
    }

    private void OnRestoreSnapshot(object sender, RoutedEventArgs e)
    {
        if (SelectedSnapshot is not { } file) return;
        if (MessageBox.Show(OwnerWindow!, Loc.Get("ConfirmRestore"), Loc.Get("GardensName"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _manager.RestoreSnapshot(file);
        // Everything may have changed: gardens, rules, pages.
        LoadGeneral();
        RefreshGardenList(null);
        LoadRules(null);
    }

    /// <summary>Swap screens / move everything to another screen, as a menu under the button.</summary>
    private void OnScreenMoves(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ScreenMovesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        TrayIcon.AddScreenMoves(menu, _manager);
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.Get("OneScreenOnly"), IsEnabled = false });
        menu.IsOpen = true;
    }

    private void OnReapplyLayout(object sender, RoutedEventArgs e)
    {
        _manager.ApplyDisplayLayout();
        LoadActions();
    }

    private void OnForgetLayouts(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(OwnerWindow!, Loc.Get("ConfirmForgetLayouts"), Loc.Get("GardensName"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _manager.ForgetOtherDisplayLayouts();
        LoadActions();
    }

    private void OnOpenSettingsFolder(object sender, RoutedEventArgs e) => Launch.Explorer($"\"{_manager.Store.Folder}\"");

    private void OnDebugPackage(object sender, RoutedEventArgs e) => TrayIcon.CreateDebugPackage(_manager, OwnerWindow);

    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    private void LoadPages()
    {
        var selected = PageList.SelectedIndex;
        PageList.Items.Clear();
        for (var i = 0; i < _manager.Config.Pages.Count; i++)
        {
            var current = i == _manager.Config.CurrentPage ? "  " + Loc.Get("CurrentPageMark") : "";
            PageList.Items.Add(new ListBoxItem { Content = _manager.PageName(i) + current, Tag = i });
        }
        PageList.SelectedIndex = Math.Clamp(selected < 0 ? _manager.Config.CurrentPage : selected, 0, PageList.Items.Count - 1);
        DeletePageButton.IsEnabled = _manager.Config.Pages.Count > 1;
        var was = _loading;
        _loading = true;
        Fill(WallpaperFitBox, new[] { ("PictureFill", PictureFit.Fill), ("PictureFitWhole", PictureFit.Fit), ("PictureTile", PictureFit.Tile), ("PictureCenter", PictureFit.Center) }
            .Select(f => (Loc.Get(f.Item1), (object)f.Item2)));
        Select(WallpaperFitBox, _manager.Config.WallpaperFit);
        _loading = was;
        PageList.SelectionChanged -= OnPageSelected;
        PageList.SelectionChanged += OnPageSelected;
        UpdatePageWallpaperButtons();
    }

    private void OnPageSelected(object sender, SelectionChangedEventArgs e) => UpdatePageWallpaperButtons();

    private void UpdatePageWallpaperButtons()
    {
        var page = SelectedPage;
        var walls = _manager.Config.PageWallpapers;
        PageWallpaperClearButton.IsEnabled = page >= 0 && page < walls.Count && walls[page] is not null;
    }

    private void OnPageWallpaper(object sender, RoutedEventArgs e)
    {
        var page = SelectedPage;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("PictureChooseTitle"),
            Filter = $"{Loc.Get("ImageFiles")}|{string.Join(";", GardenPictures.Extensions.Select(x => "*" + x))}",
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return;
        try
        {
            _manager.SetPageWallpaper(page, dlg.FileName);
        }
        catch (Exception ex)
        {
            Log.Error($"Using {dlg.FileName} as a page's wallpaper failed", ex);
            MessageBox.Show(OwnerWindow!, Loc.Format("PictureFailed", System.IO.Path.GetFileName(dlg.FileName)), Loc.Get("GardensName"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdatePageWallpaperButtons();
    }

    private void OnPageWallpaperClear(object sender, RoutedEventArgs e)
    {
        _manager.SetPageWallpaper(SelectedPage, null);
        UpdatePageWallpaperButtons();
    }

    private int SelectedPage => PageList.SelectedItem is ListBoxItem { Tag: int i } ? i : _manager.Config.CurrentPage;

    private void OnAddPage(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Prompt(Loc.Get("NewPageTitle"), Loc.Get("PageNameLabel"), Loc.Format("PageNumber", _manager.Config.Pages.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.AddPage(name.Trim());
        LoadPages();
        LoadGarden(_garden);
    }

    private void OnRenamePage(object sender, RoutedEventArgs e)
    {
        var page = SelectedPage;
        var name = InputDialog.Prompt(Loc.Get("RenamePageTitle"), Loc.Get("PageNameLabel"), _manager.PageName(page));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.RenamePage(page, name.Trim());
        LoadPages();
        LoadGarden(_garden);
    }

    private void OnDeletePage(object sender, RoutedEventArgs e)
    {
        var page = SelectedPage;
        var into = _manager.PageName(page == 0 ? 1 : page - 1);
        if (MessageBox.Show(OwnerWindow!, Loc.Format("ConfirmDeletePage", _manager.PageName(page), into), Loc.Get("GardensName"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _manager.DeletePage(page);
        LoadPages();
        LoadGarden(_garden);
    }

    /// <summary>Double-click a page to go to it.</summary>
    private void OnPageDoubleClick(object sender, MouseButtonEventArgs e)
    {
        _manager.SetPage(SelectedPage);
        LoadPages();
    }

    private void OnGeneralChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        WriteGeneral();
        _shown = Shown(); // this page's own change: nothing to fill again
    }

    private void WriteGeneral()
    {
        var c = _manager.Config;

        if (Selected<string>(LanguageBox) is { } language && language != c.Language)
        {
            _manager.SetLanguage(language);
            Localize();
            LoadGeneral();
            RefreshGardenList(_garden);
            BuildShortcutsPage();
            LoadRules(_rule);
        }
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: AppTheme theme } && theme != Theme.Spec.Mode)
        {
            c.Theme = theme;
            Theme.Apply(theme);
        }
        if (StartWithWindowsBox.IsChecked != StartupRegistration.IsEnabled) StartupRegistration.Set(StartWithWindowsBox.IsChecked == true);
        if ((ShellMenuBox.IsChecked == true) != c.ShellMenuEntries)
        {
            c.ShellMenuEntries = ShellMenuBox.IsChecked == true;
            ShellMenuEntries.Apply(c.ShellMenuEntries);
        }
        if (DesktopLookBox.SelectedItem is ComboBoxItem { Tag: DesktopLook look } && look != c.Desktop) _manager.SetDesktopLook(look);
        if (WallpaperFitBox.SelectedItem is ComboBoxItem { Tag: PictureFit wallFit }) _manager.SetWallpaperFit(wallFit);
        if (DesktopIconSizeBox.SelectedItem is ComboBoxItem { Tag: int size } && size != _manager.DesktopIconSize) _manager.SetDesktopIconSize(size);

        c.PushIconsAside = PushAsideBox.IsChecked == true;
        if ((QuickHideLooseBox.IsChecked == true) != c.QuickHideKeepsLooseIcons)
        {
            c.QuickHideKeepsLooseIcons = QuickHideLooseBox.IsChecked == true;
            if (_manager.GardensHidden) _manager.SetGardensHidden(true); // hidden now: switch to the new way
        }
        c.HideWhenDesktopNotInUse = AutoHideBox.IsChecked == true;
        _manager.ApplyAutoHide();
        c.PeekTaskbarButton = PeekTaskbarBox.IsChecked == true;
        PeekTaskbarButton.Apply(_manager);
        if (PeekBackgroundBox.SelectedItem is ComboBoxItem { Tag: PeekBackground peek }) c.PeekBackground = peek;
        if ((AutoHideScrollbarsBox.IsChecked == true) != c.AutoHideScrollbars)
        {
            c.AutoHideScrollbars = AutoHideScrollbarsBox.IsChecked == true;
            foreach (var w in _manager.Windows) w.ApplyScrollbarHiding();
        }
        c.SnapToEdges = SnapEdgesBox.IsChecked == true;
        c.SnapToGardens = SnapGardensBox.IsChecked == true;
        c.SnapToGrid = SnapGridBox.IsChecked == true;
        c.GridSize = (int)GridSizeSlider.Value;
        c.WheelSwitchesPages = WheelPagesBox.IsChecked == true;
        GridSizeText.Text = $"{c.GridSize}";
        _manager.RequestSave();
    }

    private void OnQuickHideExceptionsCommitted(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var text = QuickHideExceptionsBox.Text.Trim();
        if (text == _manager.Config.QuickHideExceptions) return;
        _manager.Config.QuickHideExceptions = text;
        if (_manager.GardensHidden) _manager.SetGardensHidden(true); // hidden now: show the exceptions again
        _manager.RequestSave();
    }

    private void OnQuickHideExceptionsKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnQuickHideExceptionsCommitted(sender, e);
    }

    // ------------------------------------------------------------ desktop icon spacing

    private DispatcherTimer? _spacingTimer;

    private void LoadSpacing()
    {
        var was = _loading;
        _loading = true;
        SpacingHSlider.Minimum = SpacingVSlider.Minimum = IconSpacing.Min;
        SpacingHSlider.Maximum = SpacingVSlider.Maximum = IconSpacing.Max;
        var (h, v) = _manager.IconSpacingNow ?? (IconSpacing.Default, IconSpacing.Default);
        SpacingHSlider.Value = Math.Clamp(h, IconSpacing.Min, IconSpacing.Max);
        SpacingVSlider.Value = Math.Clamp(v, IconSpacing.Min, IconSpacing.Max);
        SpacingHText.Text = $"{SpacingHSlider.Value:0}";
        SpacingVText.Text = $"{SpacingVSlider.Value:0}";
        _loading = was;
    }

    /// <summary>Applied once the slider rests: every change makes the desktop lay its icons out again.</summary>
    private void OnSpacingChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        SpacingHText.Text = $"{SpacingHSlider.Value:0}";
        SpacingVText.Text = $"{SpacingVSlider.Value:0}";
        if (_spacingTimer is null)
        {
            _spacingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _spacingTimer.Tick += (_, _) =>
            {
                _spacingTimer.Stop();
                _manager.SetIconSpacing((int)SpacingHSlider.Value, (int)SpacingVSlider.Value);
            };
        }
        _spacingTimer.Stop();
        _spacingTimer.Start();
    }

    private void OnSpacingReset(object sender, RoutedEventArgs e)
    {
        _manager.SetIconSpacing(IconSpacing.Default, IconSpacing.Default);
        LoadSpacing();
    }

    // ------------------------------------------------------------ looks (icon tint, loose icons)

    private void LoadLooks()
    {
        var was = _loading;
        _loading = true;
        var t = _manager.Config.IconTint;
        Fill(TintColorBox, new[] { (Loc.Get("TintOff"), (object)""), (Loc.Get("TintFromWallpaper"), IconTintSettings.FromWallpaper) }
            .Concat(GardenOptions.TintColors.Select(c => (Loc.Get(c.Key), (object)c.Value))));
        var current = t.Color ?? "";
        if (!TintColorBox.Items.OfType<ComboBoxItem>().Any(i => string.Equals((string)i.Tag, current, StringComparison.OrdinalIgnoreCase)))
            TintColorBox.Items.Add(Item(current, current)); // picked from the screen
        Select(TintColorBox, TintColorBox.Items.OfType<ComboBoxItem>()
            .First(i => string.Equals((string)i.Tag, current, StringComparison.OrdinalIgnoreCase)).Tag);
        Fill(TintScopeBox, GardenOptions.TintScopes.Select(s => (Loc.Get(s.Key), (object)s.Value)));
        Select(TintScopeBox, t.Scope);
        TintStrengthSlider.Value = Math.Round(Math.Clamp(t.Strength, 0.1, 1) * 100);
        TintStrengthText.Text = $"{TintStrengthSlider.Value:0}%";
        TintScopeBox.IsEnabled = TintStrengthSlider.IsEnabled = t.Enabled;
        FadeLooseBox.IsChecked = _manager.Config.FadeLooseIcons;
        PrivateLooseBox.IsChecked = _manager.Config.PrivateLooseNames;
        RevealDesktopBox.IsChecked = _manager.Config.RevealWhenDesktopActive;
        HideOverlaysBox.IsChecked = _manager.Config.HideIconOverlays;
        _loading = was;
    }

    private void OnLooksChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var c = _manager.Config;
        var color = Selected<string>(TintColorBox);
        c.IconTint.Color = string.IsNullOrEmpty(color) ? null : color;
        if (TintScopeBox.SelectedItem is ComboBoxItem { Tag: IconTintScope scope }) c.IconTint.Scope = scope;
        c.IconTint.Strength = TintStrengthSlider.Value / 100.0;
        TintStrengthText.Text = $"{TintStrengthSlider.Value:0}%";
        TintScopeBox.IsEnabled = TintStrengthSlider.IsEnabled = c.IconTint.Enabled;
        c.FadeLooseIcons = FadeLooseBox.IsChecked == true;
        c.PrivateLooseNames = PrivateLooseBox.IsChecked == true;
        c.RevealWhenDesktopActive = RevealDesktopBox.IsChecked == true;
        c.HideIconOverlays = HideOverlaysBox.IsChecked == true;
        _manager.OnLooksChanged();
    }

    /// <summary>Any tint color, from the color picker (which also takes one from the screen).</summary>
    private void OnEyedropper(object sender, RoutedEventArgs e)
    {
        var now = _manager.Config.IconTint.Color;
        if (ColorPicker.Ask(ThemeSpec.Parse(now ?? "") is { } c ? ThemeSpec.Format(c) : null) is not { } color) return;
        _manager.Config.IconTint.Color = color;
        LoadLooks();
        _manager.OnLooksChanged();
    }

    // ------------------------------------------------------------ Gardens tab

    private static string ListName(GardenModel g) =>
        g.Kind == GardenKind.Portal ? Loc.Format("PortalListName", g.Title) : g.Title;

    private void RefreshGardenList(GardenModel? select)
    {
        _loading = true;
        GardenList.Items.Clear();
        foreach (var g in _manager.Config.Gardens)
            GardenList.Items.Add(new ListBoxItem { Content = ListName(g), Tag = g });
        var target = select is not null && _manager.Config.Gardens.Contains(select) ? select : _manager.Config.Gardens.FirstOrDefault();
        GardenList.SelectedItem = GardenList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == target);
        _loading = false;
        LoadGarden(target);
    }

    private void OnGardenSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        LoadGarden((GardenList.SelectedItem as ListBoxItem)?.Tag as GardenModel);
    }

    private void LoadGarden(GardenModel? g)
    {
        _garden = g;
        Editor.Visibility = g is null ? Visibility.Collapsed : Visibility.Visible;
        if (g is null) return;

        _loading = true;
        var portal = g.Kind == GardenKind.Portal;
        H_Garden.Text = portal ? Loc.Get("PortalHeading") : Loc.Get("GardenHeading");
        TitleBox.Text = g.Title;
        FolderRow.Visibility = portal ? Visibility.Visible : Visibility.Collapsed;
        FolderText.Text = g.PortalPath ?? "";
        PortalBrowsingRows.Visibility = portal ? Visibility.Visible : Visibility.Collapsed;
        BrowseInPlaceBox.IsChecked = g.BrowseInPlace;
        ReturnHomeBox.IsChecked = g.ReturnHomeOnLeave;
        ReturnHomeBox.IsEnabled = g.BrowseInPlace;
        RolledUpBox.IsChecked = g.IsRolledUp;
        DockRollBox.IsChecked = g.RollUpWhenDocked;
        LockedBox.IsChecked = g.Locked;

        // Desktop icons' rows: standard gardens only (portals show a folder, widget gardens widgets).
        foreach (var row in new FrameworkElement[] { IconStyleRow, T_IconStyleHint, OverflowRow, RulesRow, SortRow, TabsSection })
            row.Visibility = g.Kind == GardenKind.Standard ? Visibility.Visible : Visibility.Collapsed;
        Fill(PageBox, Enumerable.Range(0, _manager.Config.Pages.Count).Select(i => (_manager.PageName(i), (object)i)));
        Select(PageBox, g.Page);
        var ruleCount = _manager.Config.Rules.Count(r => r.Garden == g.Id);
        RulesSummary.Text = Loc.Format("RulesCount", ruleCount);
        TabList.Items.Clear();
        for (var i = 0; i < g.Tabs.Count; i++)
            TabList.Items.Add(new ListBoxItem { Content = GardenManager.TabName(g, i) + $"  ({g.Tabs[i].Items.Count})", Tag = i });
        TabList.SelectedIndex = g.ActiveTab;
        DeleteTabButton.IsEnabled = g.Tabs.Count > 1;
        TabToGardenButton.IsEnabled = g.Tabs.Count > 1;
        LoadTabColor(g);
        PasteStyleButton.IsEnabled = GardenStyle.Copied is not null;
        Fill(IconStyleBox, GardenOptions.IconStyles.Select(s => (Loc.Get(s.Key), (object)s.Value)));
        Select(IconStyleBox, g.IconStyle);
        Fill(OverflowBox, GardenOptions.Overflows.Select(o => (Loc.Get(o.Key), (object)o.Value)));
        Select(OverflowBox, g.EffectiveOverflow);
        OverflowBox.IsEnabled = !g.Locked && g.IconStyle == GardenIconStyle.Desktop;

        Fill(ColorBox, GardenOptions.Palette.Select(p => (Loc.Get(p.Key), (object)p.Value)));
        if (!GardenOptions.Palette.Any(p => string.Equals(p.Value, g.Color, StringComparison.OrdinalIgnoreCase)))
            ColorBox.Items.Add(Item(g.Color, g.Color)); // a color of its own
        AddMore(ColorBox);
        Select(ColorBox, ColorBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => i.Tag is string t && string.Equals(t, g.Color, StringComparison.OrdinalIgnoreCase))?.Tag);
        OpacitySlider.Value = Math.Round(Math.Clamp(g.Opacity, 0.05, 1) * 100);
        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        BlurBox.IsChecked = g.Blur;
        MicaBox.IsChecked = g.Mica;
        MicaBox.IsEnabled = g.Blur;
        Fill(CornersBox, GardenOptions.Corners.Select(c => (Loc.Get(c.Key), (object)c.Value)));
        if (!GardenOptions.Corners.Any(c => c.Value == g.CornerRadius)) CornersBox.Items.Add(Item($"{g.CornerRadius}", g.CornerRadius));
        Select(CornersBox, g.CornerRadius);
        Fill(FadeBox, GardenOptions.Fades.Select(f => (Loc.Get(f.Key), (object)f.Value)));
        Select(FadeBox, g.Fade);
        PrivateNamesBox.IsChecked = g.PrivateNames;
        PrivateTitleBox.IsChecked = g.PrivateTitle;

        if (FontBox.Items.Count == 0)
        {
            FontBox.Items.Add(new ComboBoxItem { Content = Loc.Get("TitleFontAuto"), Tag = "auto" });
            foreach (var name in Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
                FontBox.Items.Add(new ComboBoxItem { Content = name, Tag = name, FontFamily = new FontFamily(name) });
        }
        Select(FontBox, FontBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals((string)i.Tag, string.IsNullOrWhiteSpace(g.TitleFont) ? "auto" : g.TitleFont, StringComparison.OrdinalIgnoreCase))?.Tag);
        Fill(TitleSizeBox, GardenOptions.TitleSizes.Select(s => ($"{s:0}", (object)s)));
        Select(TitleSizeBox, GardenOptions.TitleSizes.FirstOrDefault(s => Math.Abs(s - g.TitleSize) < 0.1));
        BoldBox.IsChecked = g.TitleBold;
        TitleOpacityAutoBox.IsChecked = g.TitleOpacity is null;
        TitleOpacitySlider.IsEnabled = g.TitleOpacity is not null;
        TitleOpacitySlider.Value = Math.Round(Math.Clamp(g.TitleOpacity ?? AutoTitleOpacity(g), 0, 1) * 100);
        TitleOpacityText.Text = $"{TitleOpacitySlider.Value:0}%";
        Fill(AlignBox, GardenOptions.Alignments.Select(a => (Loc.Get(a.Key), (object)a.Value)));
        Select(AlignBox, g.TitleAlign);
        IconText.Text = string.IsNullOrEmpty(g.TitleIcon) ? "" : Path.GetFileName(g.TitleIcon);
        ClearIconButton.IsEnabled = g.TitleIcon is not null;
        HideTitleBox.IsChecked = g.HideTitle;

        ItemsSection.Visibility = g.DrawsItems ? Visibility.Visible : Visibility.Collapsed;
        Fill(ViewBox, GardenOptions.Views.Select(v => (Loc.Get(v.Key), (object)v.Value)));
        Select(ViewBox, g.View);
        Fill(IconSizeBox, GardenOptions.IconSizes.Select(s => (Loc.Get(s.Key), (object)s.Value)));
        Select(IconSizeBox, g.IconSize);
        ShowLabelsBox.IsChecked = g.ShowLabels;
        ThumbnailsBox.IsChecked = g.Thumbnails;
        Fill(LabelLinesBox, new[] { 1, 2, 3 }.Select(n => ($"{n}", (object)n)));
        Select(LabelLinesBox, Math.Clamp(g.LabelLines, 1, 3));
        var iconView = g.View == PortalView.Icons;
        IconSizeBox.IsEnabled = ShowLabelsBox.IsEnabled = LabelLinesBox.IsEnabled = iconView;
        ThumbnailsBox.IsEnabled = iconView && g.IconSize >= 48;
        PictureHost.Content = PictureSection(g);
        PlacingHost.Content = PlacingSection(g);
        _loading = false;
    }

    private void OnGardenChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _garden is not { } g) return;
        WriteGarden(sender, g);
        _shown = Shown(); // this page's own change: nothing to fill again
    }

    private void WriteGarden(object sender, GardenModel g)
    {

        if (!string.IsNullOrWhiteSpace(TitleBox.Text) && TitleBox.Text.Trim() != g.Title)
        {
            g.Title = TitleBox.Text.Trim();
            if (GardenList.SelectedItem is ListBoxItem item) item.Content = ListName(g);
        }

        if (PageBox.SelectedItem is ComboBoxItem { Tag: int page } && page != g.Page) _manager.MoveGardenToPage(g, page);

        var wasRolledUp = g.IsRolledUp;
        g.IsRolledUp = RolledUpBox.IsChecked == true;
        if (wasRolledUp && !g.IsRolledUp && g.Kind == GardenKind.Standard) _manager.PushAsideSoon(g);
        g.RollUpWhenDocked = DockRollBox.IsChecked == true;
        g.Locked = LockedBox.IsChecked == true;
        if (g.Kind == GardenKind.Portal)
        {
            g.BrowseInPlace = BrowseInPlaceBox.IsChecked == true;
            g.ReturnHomeOnLeave = ReturnHomeBox.IsChecked == true;
            ReturnHomeBox.IsEnabled = g.BrowseInPlace;
        }
        if (OverflowBox.IsEnabled && OverflowBox.SelectedItem is ComboBoxItem { Tag: GardenOverflow overflow } && overflow != g.Overflow)
        {
            g.Overflow = overflow;
            g.ScrollRow = 0;
        }

        if (sender == ColorBox && !TakeMore(ColorBox, g.Color)) return;
        if (ColorBox.SelectedItem is ComboBoxItem { Tag: string color }) g.Color = color;
        g.Opacity = OpacitySlider.Value / 100.0;
        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        g.Blur = BlurBox.IsChecked == true;
        g.Mica = MicaBox.IsChecked == true;
        if (CornersBox.SelectedItem is ComboBoxItem { Tag: int radius }) g.CornerRadius = radius;
        var looksBefore = (g.Fade, g.PrivateNames, g.PrivateTitle);
        if (FadeBox.SelectedItem is ComboBoxItem { Tag: GardenFade fade }) g.Fade = fade;
        g.PrivateNames = PrivateNamesBox.IsChecked == true;
        g.PrivateTitle = PrivateTitleBox.IsChecked == true;
        if (looksBefore != (g.Fade, g.PrivateNames, g.PrivateTitle)) _manager.OnLooksChanged();

        if (FontBox.SelectedItem is ComboBoxItem { Tag: string font }) g.TitleFont = font;
        if (TitleSizeBox.SelectedItem is ComboBoxItem { Tag: double size }) g.TitleSize = size;
        g.TitleBold = BoldBox.IsChecked == true;
        // Unticking "Automatic" starts from what automatic looked like, so nothing jumps.
        g.TitleOpacity = TitleOpacityAutoBox.IsChecked == true ? null
            : sender == TitleOpacityAutoBox ? Math.Round(AutoTitleOpacity(g), 2)
            : TitleOpacitySlider.Value / 100.0;
        TitleOpacityText.Text = $"{(g.TitleOpacity ?? AutoTitleOpacity(g)) * 100:0}%";
        TitleOpacitySlider.IsEnabled = g.TitleOpacity is not null;
        if (g.TitleOpacity is null && sender == OpacitySlider)
        {
            _loading = true; // automatic follows the garden's opacity: show where it is now
            TitleOpacitySlider.Value = Math.Round(AutoTitleOpacity(g) * 100);
            _loading = false;
        }
        if (AlignBox.SelectedItem is ComboBoxItem { Tag: TitleAlignment align }) g.TitleAlign = align;
        g.HideTitle = HideTitleBox.IsChecked == true;

        if (ViewBox.SelectedItem is ComboBoxItem { Tag: PortalView view }) g.View = view;
        if (IconSizeBox.SelectedItem is ComboBoxItem { Tag: int iconSize }) g.IconSize = iconSize;
        g.ShowLabels = ShowLabelsBox.IsChecked == true;
        g.Thumbnails = ThumbnailsBox.IsChecked == true;
        if (LabelLinesBox.SelectedItem is ComboBoxItem { Tag: int lines }) g.LabelLines = lines;

        // Switching how icons are shown also parks or brings back the real icons.
        // Changes that only affect the look don't need the desktop icons re-checked: important while
        // typing the title or dragging the opacity slider.
        var lookOnly = sender == TitleBox || sender == ColorBox || sender == OpacitySlider || sender == BlurBox
                       || sender == MicaBox || sender == CornersBox || sender == FadeBox || sender == PrivateNamesBox || sender == PrivateTitleBox
                       || sender == BoldBox || sender == AlignBox || sender == TitleOpacitySlider || sender == TitleOpacityAutoBox;
        if (IconStyleBox.SelectedItem is ComboBoxItem { Tag: GardenIconStyle style } && style != g.IconStyle)
            _manager.SetIconStyle(g, style);
        else
            _manager.ApplyGardenSettings(g, relayout: !lookOnly);

        // Enable/disable the options that depend on others (not while typing the title: that
        // would reset the text box under the cursor; nor while dragging a slider).
        if (sender != TitleBox && sender != OpacitySlider && sender != TitleOpacitySlider) LoadGarden(g);
    }

    /// <summary>What the automatic title bar opacity comes to for this garden (see GardenWindow.ApplyAppearance).</summary>
    private static double AutoTitleOpacity(GardenModel g) => Math.Min(1, Math.Clamp(g.Opacity, 0.05, 1) + 60 / 255.0);

    /// <param name="by">null: reverse the current order.</param>
    private void AddSortButton(string text, GardenSort? by)
    {
        var button = new Button { Content = text, Tag = by, Margin = new Thickness(0, 0, 8, 6) };
        button.Click += OnSort;
        SortButtons.Children.Add(button);
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g || sender is not Button button) return;
        if (button.Tag is GardenSort by) _manager.SortItems(g, by);
        else _manager.ReverseItems(g);
    }

    /// <summary>Makes a new page and moves the garden there.</summary>
    private void OnNewPageForGarden(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        var name = InputDialog.Prompt(Loc.Get("NewPageTitle"), Loc.Get("PageNameLabel"), Loc.Format("PageNumber", _manager.Config.Pages.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.MoveGardenToPage(g, _manager.AddPage(name.Trim()));
        LoadPages();
        LoadGarden(g);
    }

    private void OnEditRules(object sender, RoutedEventArgs e)
    {
        if (_garden is { } g) OpenRules(_manager, g);
    }

    private void OnTabSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _garden is not { } g || TabList.SelectedItem is not ListBoxItem { Tag: int index }) return;
        _manager.SwitchTab(g, index); // shows that tab in the garden
        LoadTabColor(g);
    }

    /// <summary>The selected tab's color ("": the garden's).</summary>
    private void LoadTabColor(GardenModel g)
    {
        var was = _loading;
        _loading = true;
        Fill(TabColorBox, new[] { (Loc.Get("TabColorGarden"), (object)"") }
            .Concat(GardenOptions.Palette.Select(p => (Loc.Get(p.Key), (object)p.Value))));
        var index = TabList.SelectedItem is ListBoxItem { Tag: int i } ? i : g.ActiveTab;
        var own = index < g.Tabs.Count ? g.Tabs[index].Color ?? "" : "";
        if (!TabColorBox.Items.OfType<ComboBoxItem>().Any(i => i.Tag is string t && string.Equals(t, own, StringComparison.OrdinalIgnoreCase)))
            TabColorBox.Items.Add(Item(own, own)); // a color of its own
        AddMore(TabColorBox);
        Select(TabColorBox, TabColorBox.Items.OfType<ComboBoxItem>()
            .First(i => i.Tag is string t && string.Equals(t, own, StringComparison.OrdinalIgnoreCase)).Tag);
        // One tab shows no tab strip, so its color wouldn't show anywhere.
        TabColorBox.IsEnabled = g.Tabs.Count > 1;
        Fill(TabStyleBox, GardenOptions.TabStyles.Select(t => (Loc.Get(t.Key), (object)t.Value)));
        Select(TabStyleBox, g.TabStyle);
        TabStyleBox.IsEnabled = g.Tabs.Count > 1;
        _loading = was;
    }

    private void OnTabStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _garden is not { } g || TabStyleBox.SelectedItem is not ComboBoxItem { Tag: TabStyle style }) return;
        if (_manager.Windows.FirstOrDefault(w => w.Model == g) is { } window) window.SetTabStyle(style);
        else
        {
            g.TabStyle = style;
            _manager.RequestSave();
        }
    }

    private void OnTabColorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _garden is not { } g || TabList.SelectedItem is not ListBoxItem { Tag: int index }) return;
        if (!TakeMore(TabColorBox, index < g.Tabs.Count ? g.Tabs[index].Color : null)) return;
        var color = Selected<string>(TabColorBox);
        _manager.SetTabColor(g, index, string.IsNullOrEmpty(color) ? null : color);
    }

    private void OnTabToGarden(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g || TabList.SelectedItem is not ListBoxItem { Tag: int index } || g.Tabs.Count < 2) return;
        if (_manager.TabToGarden(g, index) is { } created) RefreshGardenList(created);
    }

    private void OnCopyStyle(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        GardenStyle.Copied = GardenStyle.Of(g);
        PasteStyleButton.IsEnabled = true;
    }

    private void OnPasteStyle(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g || GardenStyle.Copied is not { } copied) return;
        _manager.PasteStyle(g, copied);
        LoadGarden(g);
    }

    private void OnAddTab(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        var name = InputDialog.Prompt(Loc.Get("NewTabTitle"), Loc.Get("TabNameLabel"), Loc.Format("TabNumber", g.Tabs.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.AddTab(g, name.Trim());
        LoadGarden(g);
    }

    private void OnRenameTab(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g || TabList.SelectedItem is not ListBoxItem { Tag: int index }) return;
        var name = InputDialog.Prompt(Loc.Get("RenameTabTitle"), Loc.Get("TabNameLabel"), GardenManager.TabName(g, index));
        if (string.IsNullOrWhiteSpace(name)) return;
        _manager.RenameTab(g, index, name.Trim());
        LoadGarden(g);
    }

    private void OnDeleteTab(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g || TabList.SelectedItem is not ListBoxItem { Tag: int index } || g.Tabs.Count < 2) return;
        var into = GardenManager.TabName(g, index == 0 ? 1 : index - 1);
        if (MessageBox.Show(OwnerWindow!, Loc.Format("ConfirmDeleteTab", GardenManager.TabName(g, index), into), Loc.Get("GardensName"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _manager.DeleteTab(g, index);
        LoadGarden(g);
    }

    // ------------------------------------------------------------ Rules tab

    private IEnumerable<GardenModel> StandardGardens => _manager.Config.Gardens.Where(g => g.Kind == GardenKind.Standard);

    private string GardenTitle(Guid id) =>
        _manager.Config.Gardens.FirstOrDefault(g => g.Id == id)?.Title ?? Loc.Get("RuleMissingGarden");

    private void LoadRules(SortRule? select)
    {
        _loading = true;
        RuleList.Items.Clear();
        foreach (var r in _manager.Config.Rules)
        {
            RuleList.Items.Add(new ListBoxItem
            {
                Content = new TextBlock { Text = RuleEngine.Describe(r, GardenTitle(r.Garden)), TextWrapping = TextWrapping.Wrap },
                Tag = r,
                Opacity = r.Enabled && RuleEngine.HasConditions(r) ? 1 : 0.5,
            });
        }
        var target = select is not null && _manager.Config.Rules.Contains(select) ? select : _manager.Config.Rules.FirstOrDefault();
        RuleList.SelectedItem = RuleList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == target);
        _loading = false;
        LoadRule(target);
    }

    private void OnRuleSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        LoadRule((RuleList.SelectedItem as ListBoxItem)?.Tag as SortRule);
    }

    private void LoadRule(SortRule? r)
    {
        _rule = r;
        RuleEditor.Visibility = r is null ? Visibility.Collapsed : Visibility.Visible;
        DeleteRuleButton.IsEnabled = RuleUpButton.IsEnabled = RuleDownButton.IsEnabled = r is not null;
        if (r is null) return;

        _loading = true;
        RuleEnabledBox.IsChecked = r.Enabled;
        Fill(RuleGardenBox, StandardGardens.Select(g => (g.Title, (object)g.Id)));
        Select(RuleGardenBox, r.Garden);
        var garden = StandardGardens.FirstOrDefault(g => g.Id == r.Garden);
        Fill(RuleTabBox, new[] { (Loc.Get("RuleTabShown"), (object)Guid.Empty) }
            .Concat((garden?.Tabs ?? new()).Select((t, i) => (GardenManager.TabName(garden!, i), (object)t.Id))));
        Select(RuleTabBox, r.Tab ?? Guid.Empty);
        RuleTabBox.IsEnabled = garden is { Tabs.Count: > 1 };

        Fill(RuleKindBox, new[] { ("RuleKindAny", RuleKind.Any), ("RuleKindFiles", RuleKind.Files), ("RuleKindFolders", RuleKind.Folders) }
            .Select(k => (Loc.Get(k.Item1), (object)k.Item2)));
        Select(RuleKindBox, r.Kind);
        RuleExtensionsBox.Text = string.Join(", ", r.Extensions);
        RulePatternBox.Text = r.NamePattern ?? "";
        RuleExactBox.Text = r.ExactNames ?? "";
        RuleTargetBox.Text = r.TargetPattern ?? "";
        RuleRegexBox.Text = r.Regex ?? "";
        RuleMinSizeBox.Text = r.MinSizeKB?.ToString() ?? "";
        RuleMaxSizeBox.Text = r.MaxSizeKB?.ToString() ?? "";

        Fill(RuleDateBox, new[] { ("RuleDateAny", 0), ("RuleDateWithin", 1), ("RuleDateOlder", 2) }.Select(d => (Loc.Get(d.Item1), (object)d.Item2)));
        var mode = r.ModifiedWithinDays is not null ? 1 : r.OlderThanDays is not null ? 2 : 0;
        Select(RuleDateBox, mode);
        RuleDaysBox.Text = (r.ModifiedWithinDays ?? r.OlderThanDays)?.ToString() ?? "";
        RuleDaysBox.IsEnabled = mode != 0;
        FillLabels(RuleLabelBox, "RuleLabelNone");
        Select(RuleLabelBox, r.Label ?? ItemLabel.None);
        UpdateRegexStatus();
        _loading = false;
    }

    private void OnRuleChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _rule is not { } r) return;
        r.Enabled = RuleEnabledBox.IsChecked == true;
        if (RuleGardenBox.SelectedItem is ComboBoxItem { Tag: Guid garden } && garden != r.Garden)
        {
            r.Garden = garden;
            r.Tab = null; // tabs belong to the old garden
        }
        else if (RuleTabBox.SelectedItem is ComboBoxItem { Tag: Guid tab })
        {
            r.Tab = tab == Guid.Empty ? null : tab;
        }
        if (RuleKindBox.SelectedItem is ComboBoxItem { Tag: RuleKind kind }) r.Kind = kind;
        if (RuleLabelBox.SelectedItem is ComboBoxItem { Tag: ItemLabel label }) r.Label = label == ItemLabel.None ? null : label;
        CommitRuleTexts(r);
        RuleSaved(r);
    }

    private void OnRuleTextCommitted(object sender, RoutedEventArgs e)
    {
        if (_loading || _rule is not { } r) return;
        CommitRuleTexts(r);
        RuleSaved(r);
    }

    private void CommitRuleTexts(SortRule r)
    {
        r.Extensions = GardenOptions.ParseRules(RuleExtensionsBox.Text).Where(x => x != "folder").ToList();
        r.NamePattern = string.IsNullOrWhiteSpace(RulePatternBox.Text) ? null : RulePatternBox.Text.Trim();
        r.Regex = string.IsNullOrWhiteSpace(RuleRegexBox.Text) ? null : RuleRegexBox.Text.Trim();
        r.ExactNames = string.IsNullOrWhiteSpace(RuleExactBox.Text) ? null : RuleExactBox.Text.Trim();
        r.TargetPattern = string.IsNullOrWhiteSpace(RuleTargetBox.Text) ? null : RuleTargetBox.Text.Trim();
        r.MinSizeKB = long.TryParse(RuleMinSizeBox.Text.Trim(), out var min) && min >= 0 ? min : null;
        r.MaxSizeKB = long.TryParse(RuleMaxSizeBox.Text.Trim(), out var max) && max >= 0 ? max : null;
        var days = int.TryParse(RuleDaysBox.Text.Trim(), out var d) && d >= 0 ? d : (int?)null;
        var mode = RuleDateBox.SelectedItem is ComboBoxItem { Tag: int m } ? m : 0;
        r.ModifiedWithinDays = mode == 1 ? days ?? 7 : null;
        r.OlderThanDays = mode == 2 ? days ?? 30 : null;
    }

    /// <summary>Saves and refreshes the list (and the editor, for fields that depend on others).</summary>
    /// <summary>
    /// Saves and updates the rule's line in the list. The list isn't rebuilt: this runs when a text
    /// box loses focus, often because the user is clicking another rule, and rebuilding would swallow
    /// that click.
    /// </summary>
    private void RuleSaved(SortRule r)
    {
        _manager.RequestSave();
        if (RuleList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == r) is { Content: TextBlock text } item)
        {
            text.Text = RuleEngine.Describe(r, GardenTitle(r.Garden));
            item.Opacity = r.Enabled && RuleEngine.HasConditions(r) ? 1 : 0.5;
        }
        // Fields that depend on others (the tab list follows the garden) are refreshed in place too.
        if (_rule == r) LoadRule(r);
    }

    private void OnRegexTyped(object sender, TextChangedEventArgs e) => UpdateRegexStatus();

    private void UpdateRegexStatus()
    {
        var text = RuleRegexBox.Text.Trim();
        var valid = text.Length == 0 || RuleEngine.IsValidRegex(text);
        RuleRegexStatus.Text = valid ? "" : Loc.Get("RegexInvalid");
        RuleRegexStatus.Foreground = Brushes.IndianRed;
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        var garden = _garden is { Kind: GardenKind.Standard } g ? g : StandardGardens.FirstOrDefault();
        if (garden is null) return;
        var rule = new SortRule { Garden = garden.Id, Kind = RuleKind.Files };
        _manager.Config.Rules.Add(rule);
        _manager.RequestSave();
        LoadRules(rule);
    }

    private void OnDeleteRule(object sender, RoutedEventArgs e)
    {
        if (_rule is not { } r) return;
        var index = _manager.Config.Rules.IndexOf(r);
        _manager.Config.Rules.Remove(r);
        _manager.RequestSave();
        LoadRules(_manager.Config.Rules.ElementAtOrDefault(Math.Max(0, index - 1)));
    }

    private void OnRuleUp(object sender, RoutedEventArgs e) => MoveRule(-1);

    private void OnRuleDown(object sender, RoutedEventArgs e) => MoveRule(+1);

    /// <summary>Rules are tried from the top: moving one changes its priority.</summary>
    private void MoveRule(int by)
    {
        if (_rule is not { } r) return;
        var rules = _manager.Config.Rules;
        var i = rules.IndexOf(r);
        var j = Math.Clamp(i + by, 0, rules.Count - 1);
        if (i == j) return;
        rules.RemoveAt(i);
        rules.Insert(j, r);
        _manager.RequestSave();
        LoadRules(r);
    }

    private void OnApplyRules(object sender, RoutedEventArgs e)
    {
        if (_rule is { } r) CommitRuleTexts(r);
        var moved = _manager.ApplyRulesNow();
        ApplyRulesResult.Text = "  " + Loc.Format("RulesApplied", moved);
    }

    private void OnChooseIcon(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("ChooseTitleIcon"),
            Filter = $"{Loc.Get("ImageFiles")}|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif|{Loc.Get("AnyFile")}|*.*",
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return;
        g.TitleIcon = dlg.FileName;
        _manager.ApplyGardenSettings(g);
        LoadGarden(g);
    }

    private void OnClearIcon(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        g.TitleIcon = null;
        _manager.ApplyGardenSettings(g);
        LoadGarden(g);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (_garden?.PortalPath is { } path && Directory.Exists(path)) Launch.Explorer($"\"{path}\"");
    }

    private void OnNewGarden(object sender, RoutedEventArgs e) =>
        RefreshGardenList(_manager.CreateGarden(Loc.Get("NewGarden")));

    private void OnNewWidgetGarden(object sender, RoutedEventArgs e) =>
        RefreshGardenList(_manager.CreateGarden(Loc.Get("NewWidgetGardenTitle"), GardenKind.Widgets));

    private void OnNewPortal(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("ChoosePortalFolder") };
        if (dlg.ShowDialog(OwnerWindow) != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        RefreshGardenList(_manager.CreateGarden(string.IsNullOrEmpty(name) ? dlg.FolderName : name, GardenKind.Portal, dlg.FolderName));
    }

    private void OnDeleteGarden(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        var detail = g.Kind == GardenKind.Portal ? Loc.Get("DeleteDetailPortal") : Loc.Get("DeleteDetailGarden");
        if (MessageBox.Show(OwnerWindow!, Loc.Format("ConfirmDelete", g.Title, detail), Loc.Get("GardensName"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _manager.DeleteGarden(g);
        RefreshGardenList(null);
    }
}
