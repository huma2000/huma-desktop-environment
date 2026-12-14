using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Huma.Core.Native;

namespace Huma;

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
        _panel.Children.Add(Heading("HumaDesktopsHeading"));
        var canRename = VirtualDesktopControl.CanRename;
        _panel.Children.Add(Hint(Loc.Get(HdeDesktops.Running ? "HumaDesktopsHintHde" : canRename ? "HumaDesktopsHintWindows" : "HumaDesktopsHintCant")));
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
            _panel.Children.Add(row);
        }
    }

    private ComboBox DesktopPicker(List<VirtualDesktops.Desktop> desktops, int selected)
    {
        var pick = new ComboBox { Width = 200, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var d in desktops) pick.Items.Add(d.Name);
        pick.SelectedIndex = selected >= 0 && selected < desktops.Count ? selected : -1;
        System.Windows.Automation.AutomationProperties.SetName(pick, Loc.Get("HumaDesktopsDesktop"));
        return pick;
    }

    private void AddRules(List<VirtualDesktops.Desktop> desktops)
    {
        var plans = DesktopPlans.Current;
        _panel.Children.Add(Heading("HumaDesktopRulesHeading"));
        _panel.Children.Add(Hint(Loc.Get(HdeDesktops.Running || ExplorerDesktops.Available ? "HumaDesktopRulesHint" : "HumaDesktopRulesHintPublic")));
        foreach (var rule in plans.Rules.ToList())
        {
            var row = new DockPanel { Style = (Style)FindResource("Row") };
            row.Children.Add(new TextBlock { Text = rule.Title, Style = (Style)FindResource("Label") });
            var pick = DesktopPicker(desktops, DesktopPlans.Resolve(desktops, rule.DesktopId, rule.DesktopName));
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedIndex < 0) return;
                rule.DesktopId = desktops[pick.SelectedIndex].Id;
                rule.DesktopName = desktops[pick.SelectedIndex].Name;
                DesktopPlans.Save();
            };
            row.Children.Add(pick);
            row.Children.Add(Button("HumaDesktopRulesRemove", () =>
            {
                plans.Rules.Remove(rule);
                DesktopPlans.Save();
                Build();
            }));
            _panel.Children.Add(row);
        }

        // Adding: one of the apps open now.
        var apps = OpenWindows.All().Where(w => w.ProcessId != Environment.ProcessId && (w.AppId ?? w.Program) is not null)
            .GroupBy(w => (w.AppId ?? w.Program)!, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .Where(w => AppDesktopRules.RuleFor(plans.Rules, w.AppId, w.Program) is null)
            .Select(w => (Window: w, Name: WindowApps.Name(w.AppId, w.Program))).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var add = new DockPanel { Style = (Style)FindResource("Row") };
        var app = new ComboBox { Width = 220, VerticalAlignment = VerticalAlignment.Center };
        foreach (var a in apps) app.Items.Add(a.Name);
        System.Windows.Automation.AutomationProperties.SetName(app, Loc.Get("HumaDesktopRulesApp"));
        var desktop = DesktopPicker(desktops, VirtualDesktopControl.CurrentIndex(desktops));
        add.Children.Add(app);
        add.Children.Add(desktop);
        add.Children.Add(Button("HumaDesktopRulesAdd", () =>
        {
            if (app.SelectedIndex < 0 || desktop.SelectedIndex < 0) return;
            var (window, name) = apps[app.SelectedIndex];
            plans.Rules.Add(new AppDesktopRule
            {
                AppId = window.AppId, Program = window.AppId is null ? window.Program : null, Title = name,
                DesktopId = desktops[desktop.SelectedIndex].Id, DesktopName = desktops[desktop.SelectedIndex].Name,
            });
            DesktopPlans.Save();
            Build();
        }));
        _panel.Children.Add(add);
    }

    private void AddSets()
    {
        var plans = DesktopPlans.Current;
        _panel.Children.Add(Heading("HumaAppSetsHeading"));
        _panel.Children.Add(Hint(Loc.Get("HumaAppSetsHint")));
        var save = Button("HumaAppSetSaveCommand", () =>
        {
            AppSets.SaveOpenWindows();
            Build();
        }, 0);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 4, 0, 8);
        _panel.Children.Add(save);
        var screens = OpenWindows.Screens().Select(s => s.Device).ToList();
        foreach (var set in plans.Sets.ToList())
        {
            var box = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
            var head = new DockPanel { Style = (Style)FindResource("Row") };
            var name = new TextBox { Text = set.Name, Width = 220, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            System.Windows.Automation.AutomationProperties.SetName(name, Loc.Get("HumaAppSetName"));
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
            head.Children.Add(Button("HumaAppSetOpen", () => _ = AppSets.Open(set)));
            head.Children.Add(Button("HumaAppSetUpdate", () =>
            {
                AppSets.Update(set);
                Build();
            }));
            head.Children.Add(Button("HumaAppSetDelete", () =>
            {
                if (!ConfirmDialog.Ask(Loc.Get("HumaAppSetsHeading"), Loc.Format("HumaAppSetDeleteConfirm", set.Name))) return;
                plans.Sets.Remove(set);
                DesktopPlans.Save();
                Build();
            }));
            box.Children.Add(head);
            var reuse = new CheckBox { Content = Loc.Get("HumaAppSetReuse"), IsChecked = set.UseOpenWindows, Margin = new Thickness(0, 2, 0, 4) };
            reuse.Click += (_, _) =>
            {
                set.UseOpenWindows = reuse.IsChecked == true;
                DesktopPlans.Save();
            };
            box.Children.Add(reuse);
            foreach (var item in set.Apps.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(16, 1, 0, 1) };
                var remove = Button("HumaDesktopRulesRemove", () =>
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
        if (screens.Count > 1) parts.Add(screen >= 0 ? Loc.Format("HumaAppSetScreen", screen + 1) : Loc.Get("HumaAppSetScreenGone"));
        if (!string.IsNullOrEmpty(item.DesktopName)) parts.Add(item.DesktopName);
        if (item.State == SetWindowState.Maximized) parts.Add(Loc.Get("HumaAppSetMaximized"));
        else if (item.State == SetWindowState.Minimized) parts.Add(Loc.Get("HumaAppSetMinimized"));
        return string.Join("  ·  ", parts);
    }

    private void AddPowerToys()
    {
        var workspaces = PowerToysWorkspaces.List();
        if (workspaces.Count == 0) return;
        _panel.Children.Add(Heading("HumaPowerToysHeading"));
        _panel.Children.Add(Hint(Loc.Get("HumaPowerToysHint")));
        foreach (var (id, name) in workspaces)
        {
            var row = new DockPanel { Style = (Style)FindResource("Row") };
            row.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("Label") });
            row.Children.Add(Button("HumaAppSetOpen", () => PowerToysWorkspaces.Open(id), 0));
            _panel.Children.Add(row);
        }
    }
}
