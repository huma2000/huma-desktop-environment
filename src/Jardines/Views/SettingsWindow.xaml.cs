using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jardines.Models;
using Jardines.Services;

namespace Jardines.Views;

/// <summary>
/// Every setting in one window, as an alternative to the right-click menus: app-wide options on
/// the General tab, and each garden's options on the Gardens tab. Changes apply as you make them.
/// </summary>
public partial class SettingsWindow : Window
{
    private static SettingsWindow? _open;

    private readonly GardenManager _manager;
    private GardenModel? _garden;
    /// <summary>Filling the controls: their change events must not write back. True until set up (XAML loading fires them too).</summary>
    private bool _loading = true;

    private SettingsWindow(GardenManager manager)
    {
        InitializeComponent();
        _manager = manager;
        Localize();
        LoadGeneral();
        RefreshGardenList(null);
        Activated += (_, _) => RefreshGardenList(_garden); // gardens may have been added or deleted meanwhile
        Closed += (_, _) => _open = null;
    }

    /// <summary>Opens the settings (or brings them to the front), optionally on one garden's page.</summary>
    public static void Open(GardenManager manager, GardenModel? garden = null)
    {
        _open ??= new SettingsWindow(manager);
        if (garden is not null)
        {
            _open.Tabs.SelectedItem = _open.GardensTab;
            _open.RefreshGardenList(garden);
        }
        if (!_open.IsVisible) _open.Show();
        if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
        _open.Activate();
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

    private static T? Selected<T>(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: T value } ? value : default;

    private void Localize()
    {
        Title = Loc.Get("SettingsTitle");
        GeneralTab.Header = Loc.Get("SettingsGeneral");
        GardensTab.Header = Loc.Get("SettingsGardens");

        H_Interface.Text = Loc.Get("SettingsInterface");
        L_Language.Text = Loc.Get("Language");
        L_Theme.Text = Loc.Get("ThemeMenu");
        StartWithWindowsBox.Content = Loc.Get("StartWithWindows");
        H_Desktop.Text = Loc.Get("SettingsDesktop");
        L_QuickHide.Text = Loc.Get("QuickHideMenu");
        L_DesktopIconSize.Text = Loc.Get("DesktopIconSize");
        T_DesktopIconSizeHint.Text = Loc.Get("DesktopIconSizeHint");
        DrawToCreateBox.Content = Loc.Get("DrawToCreate");
        PushAsideBox.Content = Loc.Get("PushIconsAside");
        H_Snapping.Text = Loc.Get("SnappingMenu");
        SnapEdgesBox.Content = Loc.Get("SnapToEdges");
        SnapGardensBox.Content = Loc.Get("SnapToGardens");
        SnapGridBox.Content = Loc.Get("SnapToGrid");
        L_GridSize.Text = Loc.Get("GridSize");
        T_SnapHint.Text = Loc.Get("SnapHint");

        NewGardenButton.Content = Loc.Get("NewGarden");
        NewPortalButton.Content = Loc.Get("NewPortal");
        L_Title.Text = Loc.Get("GardenTitleLabel");
        L_Folder.Text = Loc.Get("PortalFolder");
        OpenFolderButton.Content = Loc.Get("OpenFolder");
        RolledUpBox.Content = Loc.Get("RolledUpSetting");
        LockedBox.Content = Loc.Get("LockGarden");
        L_IconStyle.Text = Loc.Get("IconStyleMenu");
        T_IconStyleHint.Text = Loc.Get("IconStyleHint");
        L_Overflow.Text = Loc.Get("OverflowMenu");
        L_Rules.Text = Loc.Get("AutoSortRulesTitle");
        T_RulesHint.Text = Loc.Format("RulesHint", Loc.Get("FolderKeyword"));
        H_Look.Text = Loc.Get("AppearanceMenu");
        L_Color.Text = Loc.Get("Color");
        L_Opacity.Text = Loc.Get("Opacity");
        BlurBox.Content = Loc.Get("BlurBackground");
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
        L_LabelLines.Text = Loc.Get("LabelLinesSetting");
        DeleteButton.Content = Loc.Get("DeleteGarden");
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
        Select(ThemeBox, c.Theme);
        StartWithWindowsBox.IsChecked = StartupRegistration.IsEnabled;

        Fill(QuickHideBox, new[]
        {
            ("TriggerCtrl", QuickHideTrigger.CtrlDoubleClick), ("TriggerShift", QuickHideTrigger.ShiftDoubleClick),
            ("TriggerAlt", QuickHideTrigger.AltDoubleClick), ("TriggerPlain", QuickHideTrigger.DoubleClick), ("TriggerOff", QuickHideTrigger.Off),
        }.Select(t => (Loc.Get(t.Item1), (object)t.Item2)));
        Select(QuickHideBox, c.QuickHideTrigger);

        Fill(DesktopIconSizeBox, new[] { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 96) }.Select(t => (Loc.Get(t.Item1), (object)t.Item2)));
        Select(DesktopIconSizeBox, _manager.DesktopIconSize);

        DrawToCreateBox.IsChecked = c.DrawToCreate;
        PushAsideBox.IsChecked = c.PushIconsAside;
        SnapEdgesBox.IsChecked = c.SnapToEdges;
        SnapGardensBox.IsChecked = c.SnapToGardens;
        SnapGridBox.IsChecked = c.SnapToGrid;
        GridSizeSlider.Value = Math.Clamp(c.GridSize, 4, 64);
        GridSizeText.Text = $"{GridSizeSlider.Value:0}";
        _loading = false;
    }

    private void OnGeneralChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var c = _manager.Config;

        if (Selected<string>(LanguageBox) is { } language && language != c.Language)
        {
            _manager.SetLanguage(language);
            Localize();
            LoadGeneral();
            RefreshGardenList(_garden);
        }
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: AppTheme theme } && theme != c.Theme)
        {
            c.Theme = theme;
            Theme.Apply(theme);
        }
        if (StartWithWindowsBox.IsChecked != StartupRegistration.IsEnabled) StartupRegistration.Set(StartWithWindowsBox.IsChecked == true);
        if (QuickHideBox.SelectedItem is ComboBoxItem { Tag: QuickHideTrigger trigger }) c.QuickHideTrigger = trigger;
        if (DesktopIconSizeBox.SelectedItem is ComboBoxItem { Tag: int size } && size != _manager.DesktopIconSize) _manager.SetDesktopIconSize(size);

        c.DrawToCreate = DrawToCreateBox.IsChecked == true;
        c.PushIconsAside = PushAsideBox.IsChecked == true;
        c.SnapToEdges = SnapEdgesBox.IsChecked == true;
        c.SnapToGardens = SnapGardensBox.IsChecked == true;
        c.SnapToGrid = SnapGridBox.IsChecked == true;
        c.GridSize = (int)GridSizeSlider.Value;
        GridSizeText.Text = $"{c.GridSize}";
        _manager.RequestSave();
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
        RolledUpBox.IsChecked = g.IsRolledUp;
        LockedBox.IsChecked = g.Locked;

        foreach (var row in new FrameworkElement[] { IconStyleRow, T_IconStyleHint, OverflowRow, RulesRow, T_RulesHint })
            row.Visibility = portal ? Visibility.Collapsed : Visibility.Visible;
        Fill(IconStyleBox, GardenOptions.IconStyles.Select(s => (Loc.Get(s.Key), (object)s.Value)));
        Select(IconStyleBox, g.IconStyle);
        Fill(OverflowBox, GardenOptions.Overflows.Select(o => (Loc.Get(o.Key), (object)o.Value)));
        Select(OverflowBox, g.EffectiveOverflow);
        OverflowBox.IsEnabled = !g.Locked && g.IconStyle == GardenIconStyle.Desktop;
        RulesBox.Text = GardenOptions.FormatRules(g.AutoCollect);

        Fill(ColorBox, GardenOptions.Palette.Select(p => (Loc.Get(p.Key), (object)p.Value)));
        if (!GardenOptions.Palette.Any(p => string.Equals(p.Value, g.Color, StringComparison.OrdinalIgnoreCase)))
            ColorBox.Items.Add(Item(g.Color, g.Color)); // a custom color from the config file
        Select(ColorBox, ColorBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals((string)i.Tag, g.Color, StringComparison.OrdinalIgnoreCase))?.Tag);
        OpacitySlider.Value = Math.Round(Math.Clamp(g.Opacity, 0.05, 1) * 100);
        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        BlurBox.IsChecked = g.Blur;

        if (FontBox.Items.Count == 0)
        {
            foreach (var name in Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
                FontBox.Items.Add(new ComboBoxItem { Content = name, Tag = name, FontFamily = new FontFamily(name) });
        }
        Select(FontBox, FontBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals((string)i.Tag, g.TitleFont, StringComparison.OrdinalIgnoreCase))?.Tag);
        Fill(TitleSizeBox, GardenOptions.TitleSizes.Select(s => ($"{s:0}", (object)s)));
        Select(TitleSizeBox, GardenOptions.TitleSizes.FirstOrDefault(s => Math.Abs(s - g.TitleSize) < 0.1));
        BoldBox.IsChecked = g.TitleBold;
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
        Fill(LabelLinesBox, new[] { 1, 2, 3 }.Select(n => ($"{n}", (object)n)));
        Select(LabelLinesBox, Math.Clamp(g.LabelLines, 1, 3));
        var iconView = g.View == PortalView.Icons;
        IconSizeBox.IsEnabled = ShowLabelsBox.IsEnabled = LabelLinesBox.IsEnabled = iconView;
        _loading = false;
    }

    private void OnGardenChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _garden is not { } g) return;

        if (!string.IsNullOrWhiteSpace(TitleBox.Text) && TitleBox.Text.Trim() != g.Title)
        {
            g.Title = TitleBox.Text.Trim();
            if (GardenList.SelectedItem is ListBoxItem item) item.Content = ListName(g);
        }

        var wasRolledUp = g.IsRolledUp;
        g.IsRolledUp = RolledUpBox.IsChecked == true;
        if (wasRolledUp && !g.IsRolledUp && g.Kind == GardenKind.Standard) _manager.PushAsideSoon(g);
        g.Locked = LockedBox.IsChecked == true;
        if (OverflowBox.IsEnabled && OverflowBox.SelectedItem is ComboBoxItem { Tag: GardenOverflow overflow } && overflow != g.Overflow)
        {
            g.Overflow = overflow;
            g.ScrollRow = 0;
        }

        if (ColorBox.SelectedItem is ComboBoxItem { Tag: string color }) g.Color = color;
        g.Opacity = OpacitySlider.Value / 100.0;
        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        g.Blur = BlurBox.IsChecked == true;

        if (FontBox.SelectedItem is ComboBoxItem { Tag: string font }) g.TitleFont = font;
        if (TitleSizeBox.SelectedItem is ComboBoxItem { Tag: double size }) g.TitleSize = size;
        g.TitleBold = BoldBox.IsChecked == true;
        if (AlignBox.SelectedItem is ComboBoxItem { Tag: TitleAlignment align }) g.TitleAlign = align;
        g.HideTitle = HideTitleBox.IsChecked == true;

        if (ViewBox.SelectedItem is ComboBoxItem { Tag: PortalView view }) g.View = view;
        if (IconSizeBox.SelectedItem is ComboBoxItem { Tag: int iconSize }) g.IconSize = iconSize;
        g.ShowLabels = ShowLabelsBox.IsChecked == true;
        if (LabelLinesBox.SelectedItem is ComboBoxItem { Tag: int lines }) g.LabelLines = lines;

        // Switching how icons are shown also parks or brings back the real icons.
        if (IconStyleBox.SelectedItem is ComboBoxItem { Tag: GardenIconStyle style } && style != g.IconStyle)
            _manager.SetIconStyle(g, style);
        else
            _manager.ApplyGardenSettings(g);

        // Enable/disable the options that depend on others (not while typing the title: that
        // would reset the text box under the cursor).
        if (sender != TitleBox) LoadGarden(g);
    }

    private void OnRulesCommitted(object sender, RoutedEventArgs e)
    {
        if (_loading || _garden is not { } g) return;
        var rules = GardenOptions.ParseRules(RulesBox.Text);
        if (rules.SequenceEqual(g.AutoCollect)) return;
        g.AutoCollect = rules;
        RulesBox.Text = GardenOptions.FormatRules(rules);
        _manager.RequestSave();
    }

    private void OnChooseIcon(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("ChooseTitleIcon"),
            Filter = $"{Loc.Get("ImageFiles")}|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif|{Loc.Get("AnyFile")}|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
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
        if (_garden?.PortalPath is { } path && Directory.Exists(path)) Process.Start(DesktopPaths.Explorer, $"\"{path}\"");
    }

    private void OnNewGarden(object sender, RoutedEventArgs e) =>
        RefreshGardenList(_manager.CreateGarden(Loc.Get("NewGarden")));

    private void OnNewPortal(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("ChoosePortalFolder") };
        if (dlg.ShowDialog(this) != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        RefreshGardenList(_manager.CreateGarden(string.IsNullOrEmpty(name) ? dlg.FolderName : name, GardenKind.Portal, dlg.FolderName));
    }

    private void OnDeleteGarden(object sender, RoutedEventArgs e)
    {
        if (_garden is not { } g) return;
        var detail = g.Kind == GardenKind.Portal ? Loc.Get("DeleteDetailPortal") : Loc.Get("DeleteDetailGarden");
        if (MessageBox.Show(this, Loc.Format("ConfirmDelete", g.Title, detail), "Jardines",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _manager.DeleteGarden(g);
        RefreshGardenList(null);
    }
}
