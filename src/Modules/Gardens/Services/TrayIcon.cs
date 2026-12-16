using System.IO;
using System.Windows;
using System.Windows.Controls;
using Gardens.Models;
using Gardens.Native;

namespace Gardens.Services;

/// <summary>
/// Gardens' part of HUMA's tray icon menu (HumaTray, in the core): gardens, pages, snapshots,
/// displays… and a double-click hides or shows the gardens. HUMA's own items (its settings, start
/// with Windows, exit) follow it.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const string SectionId = "gardens";
    private readonly GardenManager _manager;

    public TrayIcon(GardenManager manager)
    {
        _manager = manager;
        HumaTray.AddSection(SectionId, 0, Build);
        HumaTray.DoubleClick = _manager.ToggleQuickHide;
    }

    /// <summary>A short notification from the tray icon.</summary>
    public void ShowBalloon(string text) => HumaTray.ShowBalloon(text);

    private void Build(ItemsControl menu)
    {
        var s = _manager.Config.Shortcuts;

        Add(menu, Loc.Get("TrayGardensSettings"), () => Views.SettingsPanel.Open(_manager), shortcut: s.OpenSettings);
        Add(menu, Loc.Get("SearchMenu"), () => Views.SearchWindow.Open(_manager), shortcut: s.Search);
        Add(menu, Loc.Get(_manager.IsPeeking ? "EndPeekMenu" : "PeekMenu"), _manager.TogglePeek, shortcut: s.Peek);

        var pages = Sub(menu, Loc.Get("PagesMenu"));
        for (var i = 0; i < _manager.Config.Pages.Count; i++)
        {
            var index = i;
            Add(pages, _manager.PageName(i), () => _manager.SetPage(index), isChecked: i == _manager.Config.CurrentPage);
        }
        pages.Items.Add(new Separator());
        Add(pages, Loc.Get("NewPageMenu"), () =>
        {
            var name = InputDialog.Prompt(Loc.Get("NewPageTitle"), Loc.Get("PageNameLabel"), Loc.Format("PageNumber", _manager.Config.Pages.Count + 1));
            if (!string.IsNullOrWhiteSpace(name)) _manager.SetPage(_manager.AddPage(name.Trim()));
        });
        Add(pages, Loc.Get("RenamePageMenu"), () =>
        {
            var page = _manager.Config.CurrentPage;
            var name = InputDialog.Prompt(Loc.Get("RenamePageTitle"), Loc.Get("PageNameLabel"), _manager.PageName(page));
            if (!string.IsNullOrWhiteSpace(name)) _manager.RenamePage(page, name.Trim());
        });
        if (_manager.Config.Pages.Count > 1)
        {
            Add(pages, Loc.Get("DeletePageMenu"), () =>
            {
                var page = _manager.Config.CurrentPage;
                var into = _manager.PageName(page == 0 ? 1 : page - 1);
                if (Confirm(Loc.Format("ConfirmDeletePage", _manager.PageName(page), into))) _manager.DeletePage(page);
            });
        }
        menu.Items.Add(new Separator());

        Add(menu, Loc.Get("NewGarden"), () => _manager.CreateGarden(Loc.Get("NewGarden")), shortcut: s.NewGarden);
        Add(menu, Loc.Get("NewPortal"), NewPortal);
        Add(menu, Loc.Get("NewWidgetGarden"), () => _manager.CreateGarden(Loc.Get("NewWidgetGardenTitle"), GardenKind.Widgets));
        Add(menu, Loc.Get("SetupMenu"), () => Views.SetupWizard.Run(_manager));
        menu.Items.Add(new Separator());

        if (_manager.ArrangeBlocked)
        {
            Add(menu, Loc.Get("FixAutoArrange"), _manager.FixArrangeFlags);
            menu.Items.Add(new Separator());
        }

        Add(menu, Loc.Get(_manager.GardensHidden ? "ShowGardens" : "HideGardens"), _manager.ToggleQuickHide, shortcut: s.ToggleGardens);
        Add(menu, Loc.Format("DrawGardensMenu", Gestures.Describe(s.DrawGarden, drag: true)), () =>
        {
            s.DrawGarden.Enabled = !s.DrawGarden.Enabled;
            _manager.RequestSave();
        }, isChecked: s.DrawGarden.Enabled);
        Add(menu, Loc.Get("ShortcutsMenu"), () => Views.SettingsPanel.OpenShortcuts(_manager));
        Add(menu, Loc.Get("PushIconsAside"), () =>
        {
            _manager.Config.PushIconsAside = !_manager.Config.PushIconsAside;
            _manager.RequestSave();
        }, isChecked: _manager.Config.PushIconsAside);

        var snapping = Sub(menu, Loc.Get("SnappingMenu"));
        Toggle(snapping, Loc.Get("SnapToEdges"), () => _manager.Config.SnapToEdges, v => _manager.Config.SnapToEdges = v);
        Toggle(snapping, Loc.Get("SnapToGardens"), () => _manager.Config.SnapToGardens, v => _manager.Config.SnapToGardens = v);
        Toggle(snapping, Loc.Get("SnapToGrid"), () => _manager.Config.SnapToGrid, v => _manager.Config.SnapToGrid = v);
        snapping.Items.Add(new MenuItem { Header = Loc.Get("SnapHint"), IsEnabled = false });

        var iconSize = Sub(menu, Loc.Get("DesktopIconSize"));
        var currentSize = _manager.DesktopIconSize;
        foreach (var (key, px) in new[] { ("IconSmall", 32), ("IconMedium", 48), ("IconLarge", 96) })
            Add(iconSize, Loc.Get(key), () => _manager.SetDesktopIconSize(px), isChecked: currentSize == px);

        var theme = Sub(menu, Loc.Get("ThemeMenu"));
        foreach (var (key, value) in new[] { ("ThemeAuto", AppTheme.Auto), ("ThemeLight", AppTheme.Light), ("ThemeDark", AppTheme.Dark) })
        {
            Add(theme, Loc.Get(key), () =>
            {
                _manager.Config.Theme = value;
                Theme.Apply(value);
                _manager.RequestSave();
            }, isChecked: Theme.Spec.Mode == value);
        }

        Add(menu, Loc.Get("ApplyRules"), () => ShowBalloon(Loc.Format("RulesApplied", _manager.ApplyRulesNow())));

        var snapshots = Sub(menu, Loc.Get("Snapshots"));
        Add(snapshots, Loc.Get("SaveSnapshot"), () =>
        {
            _manager.SaveSnapshot();
            ShowBalloon(Loc.Get("SnapshotSaved"));
        });
        var saved = _manager.Store.ListSnapshots().Take(15).ToList();
        if (saved.Count > 0) snapshots.Items.Add(new Separator());
        foreach (var file in saved)
        {
            Add(snapshots, Loc.Format("RestoreSnapshot", Path.GetFileNameWithoutExtension(file)), () =>
            {
                if (Confirm(Loc.Get("ConfirmRestore"))) _manager.RestoreSnapshot(file);
            });
        }

        var displays = Sub(menu, Loc.Get("DisplayLayouts"));
        foreach (var line in _manager.Display.Describe().Split('\n'))
            displays.Items.Add(new MenuItem { Header = line, IsEnabled = false });
        displays.Items.Add(new MenuItem { Header = Loc.Format("LayoutsRemembered", _manager.SavedLayoutCount), IsEnabled = false });
        displays.Items.Add(new Separator());
        Add(displays, Loc.Get("ReapplyLayout"), _manager.ApplyDisplayLayout);
        Add(displays, Loc.Get("ForgetLayouts"), () =>
        {
            if (Confirm(Loc.Get("ConfirmForgetLayouts"))) _manager.ForgetOtherDisplayLayouts();
        });
        AddScreenMoves(displays, _manager);

        menu.Items.Add(new Separator());
        var language = Sub(menu, Loc.Get("Language"));
        foreach (var (code, name) in new[] { (Loc.Automatic, Loc.Get("LanguageAuto")) }.Concat(Loc.Languages))
        {
            Add(language, name, () => _manager.SetLanguage(code),
                isChecked: string.Equals(_manager.Config.Language, code, StringComparison.OrdinalIgnoreCase));
        }
        Add(menu, Loc.Get("OpenSettingsFolder"), () => Launch.Explorer($"\"{_manager.Store.Folder}\""));
        Add(menu, Loc.Get("DebugPackageMenu"), () => CreateDebugPackage(_manager, null));
    }

    /// <summary>Asks, makes the debug package on the desktop, and shows it in a folder window.</summary>
    internal static void CreateDebugPackage(GardenManager manager, Window? owner)
    {
        var ask = Loc.Get("DebugPackageConfirm");
        var answer = owner is null
            ? MessageBox.Show(ask, Loc.Get("GardensName"), MessageBoxButton.OKCancel, MessageBoxImage.Information)
            : MessageBox.Show(owner, ask, Loc.Get("GardensName"), MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (answer != MessageBoxResult.OK) return;

        var path = DebugPackage.Create(manager);
        if (path is null)
        {
            MessageBox.Show(Loc.Get("DebugPackageFailed"), Loc.Get("GardensName"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Launch.Explorer($"/select,\"{path}\"");
    }

    /// <summary>"Swap screens 1 and 2", "Move everything from screen 1 to screen 2"… (with more than one screen).</summary>
    internal static void AddScreenMoves(ItemsControl menu, GardenManager manager)
    {
        var count = manager.Display.Monitors.Count;
        if (count < 2) return;
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        for (var a = 0; a < count; a++)
            for (var b = a + 1; b < count; b++)
            {
                var (from, to) = (a, b);
                Add(menu, Loc.Format("SwapScreens", from + 1, to + 1), () => manager.MoveScreen(from, to, swap: true));
            }
        for (var a = 0; a < count; a++)
            for (var b = 0; b < count; b++)
            {
                if (a == b) continue;
                var (from, to) = (a, b);
                Add(menu, Loc.Format("MoveScreen", from + 1, to + 1), () => manager.MoveScreen(from, to, swap: false));
            }
    }

    private static MenuItem Sub(ItemsControl parent, string header) => HumaTray.Sub(parent, header);

    private static void Add(ItemsControl parent, string header, Action action, bool isChecked = false, string? shortcut = null) =>
        HumaTray.Add(parent, header, action, isChecked, shortcut);

    private void Toggle(ItemsControl parent, string header, Func<bool> get, Action<bool> set) =>
        Add(parent, header, () =>
        {
            set(!get());
            _manager.RequestSave();
        }, isChecked: get());

    private void NewPortal()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("ChoosePortalFolder") };
        if (dlg.ShowDialog() != true) return;
        var name = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
        _manager.CreateGarden(string.IsNullOrEmpty(name) ? dlg.FolderName : name, GardenKind.Portal, dlg.FolderName);
    }

    private static bool Confirm(string text) =>
        MessageBox.Show(text, Loc.Get("GardensName"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void Dispose()
    {
        HumaTray.RemoveSection(SectionId);
        if (HumaTray.DoubleClick == _manager.ToggleQuickHide) HumaTray.DoubleClick = null;
    }
}
