using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Desktops.Services;

namespace Desktops.Views;

/// <summary>
/// Desktops and app sets (v0.35): naming the desktops, the apps that always open on one, and the
/// sets of apps opened together (saved from the windows open now). Windows' desktops beside
/// Explorer, HDE's own as the shell.
/// </summary>
internal sealed class DesktopsPage : ScrollViewer
{
    public const string PageId = "desktops";

    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };

    public DesktopsPage()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Build(); };
        Build();
    }

    private TextBlock Heading(string key) => new() { Text = Loc.Get(key), Style = (Style)FindResource("Heading") };
    private TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint") };

    private static Button Button(string key, Action click, double left = 8)
    {
        var button = new Button { Content = Loc.Get(key), Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 3, 10, 3) };
        button.Click += (_, _) => click();
        return button;
    }

    private void Build()
    {
        _panel.Children.Clear();
        var desktops = VirtualDesktops.List();
        if (desktops.Count == 0) desktops.Add(new VirtualDesktops.Desktop(Guid.Empty, Loc.Format("HumaVirtualDesktopNumber", 1)));
        AddNames(desktops);
        AddRules(desktops);
        AddSets();
        AddPowerToys();
    }

    private void AddNames(List<VirtualDesktops.Desktop> desktops)
    {
        _panel.Children.Add(Heading("DesktopsHeading"));
        var canRename = VirtualDesktopControl.CanRename;
        _panel.Children.Add(Hint(Loc.Get(OwnDesktops.Running ? "DesktopsHintHde" : canRename ? "DesktopsHintWindows" : "DesktopsHintCant")));
        for (var i = 0; i < desktops.Count; i++)
        {
            var index = i;
            var row = new DockPanel { Style = (Style)FindResource("Row") };
            row.Children.Add(new TextBlock { Text = Loc.Format("HumaVirtualDesktopNumber", i + 1), Style = (Style)FindResource("Label") });
            var box = new TextBox { Text = desktops[i].Name, Width = 220, IsEnabled = canRename, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(box, Loc.Format("HumaVirtualDesktopNumber", i + 1));
            void Commit()
            {
                var name = box.Text.Trim();
                if (name == desktops[index].Name) return;
                // Its usual name, typed back: not named any more.
                if (name == Loc.Format("HumaVirtualDesktopNumber", index + 1)) name = "";
                if (!VirtualDesktopControl.Rename(index, name)) box.Text = desktops[index].Name;
                else desktops[index] = desktops[index] with { Name = name.Length > 0 ? name : Loc.Format("HumaVirtualDesktopNumber", index + 1) };
            }
            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
            row.Children.Add(box);
            if (OwnDesktops.Running) AddWallpaper(row, index);
            _panel.Children.Add(row);
        }
        if (!OwnDesktops.Running) return;
        // HDE's own desktops (as the shell): switching per screen.
        var plans = DesktopPlans.Current;
        var perScreen = new CheckBox { Content = Loc.Get("DesktopsPerScreen"), IsChecked = plans.HdePerScreen, Margin = new Thickness(0, 8, 0, 2) };
        perScreen.Click += (_, _) =>
        {
            plans.HdePerScreen = perScreen.IsChecked == true;
            DesktopPlans.Save();
            Build();
        };
        _panel.Children.Add(perScreen);
        _panel.Children.Add(Hint(Loc.Get("DesktopsPerScreenHint")));
    }

    /// <summary>A desktop's own picture (HDE's own desktops): chosen from a file, or taken off.</summary>
    private void AddWallpaper(DockPanel row, int index)
    {
        var plans = DesktopPlans.Current;
        var picture = index < plans.HdeWallpapers.Count ? plans.HdeWallpapers[index] : "";
        void Store(string value)
        {
            while (plans.HdeWallpapers.Count <= index) plans.HdeWallpapers.Add("");
            plans.HdeWallpapers[index] = value;
            DesktopPlans.Save();
            Build();
        }
        var choose = Button("DesktopsWallpaper", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.Get("DesktopsWallpaperFilter") + "|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.jfif;*.webp", Title = Loc.Get("DesktopsWallpaper") };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) Store(dialog.FileName);
        });
        choose.ToolTip = string.IsNullOrEmpty(picture) ? Loc.Get("DesktopsWallpaperNone") : picture;
        row.Children.Add(choose);
        if (!string.IsNullOrEmpty(picture))
        {
            row.Children.Add(new TextBlock { Text = System.IO.Path.GetFileName(picture), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 180 });
            row.Children.Add(Button("DesktopsWallpaperClear", () => Store("")));
        }
    }

    private ComboBox DesktopPicker(List<VirtualDesktops.Desktop> desktops, int selected)
    {
        var pick = new ComboBox { Width = 200, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var d in desktops) pick.Items.Add(d.Name);
        pick.SelectedIndex = selected >= 0 && selected < desktops.Count ? selected : -1;
        System.Windows.Automation.AutomationProperties.SetName(pick, Loc.Get("DesktopsDesktop"));
        return pick;
    }

    private void AddRules(List<VirtualDesktops.Desktop> desktops)
    {
        var plans = DesktopPlans.Current;
        _panel.Children.Add(Heading("DesktopsRulesHeading"));
        _panel.Children.Add(Hint(Loc.Get(OwnDesktops.Running || ExplorerDesktops.Available ? "DesktopsRulesHint" : "DesktopsRulesHintPublic")));
        var screens = OpenWindows.Screens().Select(s => s.Device).ToList();
        foreach (var rule in plans.Rules.ToList()) AddRule(rule, desktops, screens);

        // Adding: one of the apps open now.
        var apps = OpenWindows.All().Where(w => w.ProcessId != Environment.ProcessId && (w.AppId ?? w.Program) is not null)
            .GroupBy(w => (w.AppId ?? w.Program)!, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .Where(w => WindowRules.RuleFor(plans.Rules, w.AppId, w.Program) is null)
            .Select(w => (Window: w, Name: WindowApps.Name(w.AppId, w.Program))).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var add = new DockPanel { Style = (Style)FindResource("Row") };
        var app = new ComboBox { Width = 220, VerticalAlignment = VerticalAlignment.Center };
        foreach (var a in apps) app.Items.Add(a.Name);
        System.Windows.Automation.AutomationProperties.SetName(app, Loc.Get("DesktopsRulesApp"));
        add.Children.Add(app);
        add.Children.Add(Button("DesktopsRulesAdd", () =>
        {
            if (app.SelectedIndex < 0) return;
            var (window, name) = apps[app.SelectedIndex];
            plans.Rules.Add(new WindowRule { AppId = window.AppId, Program = window.AppId is null ? window.Program : null, Title = name });
            DesktopPlans.Save();
            Build();
        }));
        _panel.Children.Add(add);
    }

    /// <summary>One rule: its app, then what it does to the app's new windows.</summary>
    private void AddRule(WindowRule rule, List<VirtualDesktops.Desktop> desktops, List<string> screens)
    {
        var plans = DesktopPlans.Current;
        var box = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
        var head = new DockPanel { Style = (Style)FindResource("Row") };
        head.Children.Add(new TextBlock { Text = rule.Title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 200 });
        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = 0.75 };
        head.Children.Add(Button("DesktopsRulesApplyNow", () =>
        {
            var found = WindowRules.ApplyNow(rule);
            status.Text = found == 0 ? Loc.Get("DesktopsRulesNoWindow") : "";
        }));
        head.Children.Add(Button("DesktopsRulesRemove", () =>
        {
            plans.Rules.Remove(rule);
            DesktopPlans.Save();
            Build();
        }));
        head.Children.Add(status);
        box.Children.Add(head);

        // The desktop: any (where it opens), or one of them.
        var desktopRow = new DockPanel { Style = (Style)FindResource("Row") };
        desktopRow.Children.Add(new TextBlock { Text = Loc.Get("DesktopsDesktop"), Style = (Style)FindResource("Label") });
        var pick = new ComboBox { Width = 220, VerticalAlignment = VerticalAlignment.Center };
        pick.Items.Add(Loc.Get("DesktopsRulesAnyDesktop"));
        foreach (var d in desktops) pick.Items.Add(d.Name);
        pick.SelectedIndex = rule.HasDesktop ? DesktopPlans.Resolve(desktops, rule.DesktopId, rule.DesktopName) + 1 : 0;
        System.Windows.Automation.AutomationProperties.SetName(pick, Loc.Get("DesktopsDesktop"));
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedIndex < 0) return;
            (rule.DesktopId, rule.DesktopName) = pick.SelectedIndex == 0 ? (Guid.Empty, "") : (desktops[pick.SelectedIndex - 1].Id, desktops[pick.SelectedIndex - 1].Name);
            DesktopPlans.Save();
        };
        desktopRow.Children.Add(pick);
        box.Children.Add(desktopRow);

        // The place and size: where it opens, or where one of its windows is now.
        var placeRow = new DockPanel { Style = (Style)FindResource("Row") };
        placeRow.Children.Add(new TextBlock { Text = Loc.Get("DesktopsRulesPlace"), Style = (Style)FindResource("Label") });
        placeRow.Children.Add(new TextBlock { Text = DescribePlace(rule, screens), VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 });
        placeRow.Children.Add(Button("DesktopsRulesUsePlace", () =>
        {
            var window = OpenWindows.All().FirstOrDefault(w => w.ProcessId != Environment.ProcessId && DesktopPlans.SameApp(rule.AppId, rule.Program, w.AppId, w.Program));
            if (window is null)
            {
                status.Text = Loc.Get("DesktopsRulesNoWindow");
                return;
            }
            var (frame, state) = OpenWindows.Placement(window.Handle);
            var (screen, work) = OpenWindows.ScreenOf(window.Handle);
            (rule.Frame, rule.Screen, rule.ScreenWork) = (frame, screen, work);
            if (state != SetWindowState.Normal) rule.State = state;
            DesktopPlans.Save();
            Build();
        }));
        if (rule.Frame is not null)
            placeRow.Children.Add(Button("DesktopsRulesForgetPlace", () =>
            {
                (rule.Frame, rule.Screen, rule.ScreenWork) = (null, null, default);
                DesktopPlans.Save();
                Build();
            }));
        box.Children.Add(placeRow);

        // Shown: as it opens, normal, maximized, minimized.
        var stateRow = new DockPanel { Style = (Style)FindResource("Row") };
        stateRow.Children.Add(new TextBlock { Text = Loc.Get("DesktopsRulesState"), Style = (Style)FindResource("Label") });
        var state = new ComboBox { Width = 220, VerticalAlignment = VerticalAlignment.Center };
        foreach (var key in new[] { "DesktopsRulesStateAsOpens", "DesktopsRulesStateNormal", "DesktopsRulesStateMaximized", "DesktopsRulesStateMinimized" }) state.Items.Add(Loc.Get(key));
        state.SelectedIndex = rule.State is { } s ? (int)s + 1 : 0;
        System.Windows.Automation.AutomationProperties.SetName(state, Loc.Get("DesktopsRulesState"));
        state.SelectionChanged += (_, _) =>
        {
            rule.State = state.SelectedIndex <= 0 ? null : (SetWindowState)(state.SelectedIndex - 1);
            DesktopPlans.Save();
        };
        stateRow.Children.Add(state);
        box.Children.Add(stateRow);

        CheckBox Check(string key, bool value, Action<bool> set)
        {
            var check = new CheckBox { Content = Loc.Get(key), IsChecked = value, Margin = new Thickness(0, 2, 0, 2) };
            check.Click += (_, _) =>
            {
                set(check.IsChecked == true);
                DesktopPlans.Save();
            };
            return check;
        }
        box.Children.Add(Check("DesktopsRulesOnTop", rule.OnTop, v => rule.OnTop = v));
        if (OwnDesktops.Running || rule.EveryDesktop) box.Children.Add(Check("DesktopsRulesEveryDesktop", rule.EveryDesktop, v => rule.EveryDesktop = v));
        _panel.Children.Add(box);
    }

    /// <summary>"Where it opens", or the saved place: size, corner and screen.</summary>
    private static string DescribePlace(WindowRule rule, List<string> screens)
    {
        if (rule.Frame is not { } f) return Loc.Get("DesktopsRulesPlaceAsOpens");
        var screen = screens.FindIndex(d => string.Equals(d, rule.Screen, StringComparison.OrdinalIgnoreCase));
        var where = screens.Count > 1 ? " · " + (screen >= 0 ? Loc.Format("DesktopsAppSetScreen", screen + 1) : Loc.Get("DesktopsAppSetScreenGone")) : "";
        return Loc.Format("DesktopsRulesPlaceSaved", f.Width, f.Height, f.Left - rule.ScreenWork.Left, f.Top - rule.ScreenWork.Top) + where;
    }

    private void AddSets()
    {
        var plans = DesktopPlans.Current;
        _panel.Children.Add(Heading("DesktopsAppSetsHeading"));
        _panel.Children.Add(Hint(Loc.Get("DesktopsAppSetsHint")));
        var save = Button("DesktopsAppSetSaveCommand", () =>
        {
            AppSets.SaveOpenWindows();
            Build();
        }, 0);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 4, 0, 8);
        _panel.Children.Add(save);
        var reopen = new CheckBox { Content = Loc.Get("DesktopsReopen"), IsChecked = plans.ReopenLastSession, Margin = new Thickness(0, 2, 0, 2) };
        reopen.Click += (_, _) =>
        {
            plans.ReopenLastSession = reopen.IsChecked == true;
            if (!plans.ReopenLastSession) plans.LastSession = null;
            DesktopPlans.Save();
        };
        _panel.Children.Add(reopen);
        _panel.Children.Add(Hint(Loc.Get("DesktopsReopenHint")));
        var screens = OpenWindows.Screens().Select(s => s.Device).ToList();
        foreach (var set in plans.Sets.ToList())
        {
            var box = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
            var head = new DockPanel { Style = (Style)FindResource("Row") };
            var name = new TextBox { Text = set.Name, Width = 220, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            System.Windows.Automation.AutomationProperties.SetName(name, Loc.Get("DesktopsAppSetName"));
            void Rename()
            {
                var text = name.Text.Trim();
                if (text.Length == 0 || text == set.Name) return;
                set.Name = text;
                DesktopPlans.Save();
            }
            name.LostKeyboardFocus += (_, _) => Rename();
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Rename(); };
            head.Children.Add(name);
            head.Children.Add(Button("DesktopsAppSetOpen", () => _ = AppSets.Open(set)));
            head.Children.Add(Button("DesktopsAppSetUpdate", () =>
            {
                AppSets.Update(set);
                Build();
            }));
            head.Children.Add(Button("DesktopsAppSetDelete", () =>
            {
                if (!ConfirmDialog.Ask(Loc.Get("DesktopsAppSetsHeading"), Loc.Format("DesktopsAppSetDeleteConfirm", set.Name))) return;
                plans.Sets.Remove(set);
                DesktopPlans.Save();
                Build();
            }));
            box.Children.Add(head);
            var reuse = new CheckBox { Content = Loc.Get("DesktopsAppSetReuse"), IsChecked = set.UseOpenWindows, Margin = new Thickness(0, 2, 0, 4) };
            reuse.Click += (_, _) =>
            {
                set.UseOpenWindows = reuse.IsChecked == true;
                DesktopPlans.Save();
            };
            box.Children.Add(reuse);
            foreach (var item in set.Apps.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(16, 1, 0, 1) };
                var remove = Button("DesktopsRulesRemove", () =>
                {
                    set.Apps.Remove(item);
                    DesktopPlans.Save();
                    Build();
                });
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(new TextBlock { Text = Describe(item, screens), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                box.Children.Add(row);
            }
            _panel.Children.Add(box);
        }
    }

    /// <summary>"Notepad · 960 × 1040 · screen 2 · Work · maximized".</summary>
    private static string Describe(AppSetItem item, List<string> screens)
    {
        var parts = new List<string> { item.Title, $"{item.Frame.Width} × {item.Frame.Height}" };
        var screen = screens.FindIndex(s => string.Equals(s, item.Screen, StringComparison.OrdinalIgnoreCase));
        if (screens.Count > 1) parts.Add(screen >= 0 ? Loc.Format("DesktopsAppSetScreen", screen + 1) : Loc.Get("DesktopsAppSetScreenGone"));
        if (!string.IsNullOrEmpty(item.DesktopName)) parts.Add(item.DesktopName);
        if (item.State == SetWindowState.Maximized) parts.Add(Loc.Get("DesktopsAppSetMaximized"));
        else if (item.State == SetWindowState.Minimized) parts.Add(Loc.Get("DesktopsAppSetMinimized"));
        return string.Join("  ·  ", parts);
    }

    private void AddPowerToys()
    {
        var workspaces = PowerToysWorkspaces.List();
        if (workspaces.Count == 0) return;
        _panel.Children.Add(Heading("DesktopsPowerToysHeading"));
        _panel.Children.Add(Hint(Loc.Get("DesktopsPowerToysHint")));
        foreach (var (id, name) in workspaces)
        {
            var row = new DockPanel { Style = (Style)FindResource("Row") };
            row.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("Label") });
            row.Children.Add(Button("DesktopsAppSetOpen", () => PowerToysWorkspaces.Open(id), 0));
            _panel.Children.Add(row);
        }
    }
}
