using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MagicSets.Services;

namespace MagicSets.Views;

/// <summary>
/// Magic sets: the sets of apps opened together (saved from the windows open now), reopening the
/// last session's apps, and PowerToys' workspaces.
/// </summary>
internal sealed class MagicSetsPage : ScrollViewer
{
    public const string PageId = "magicsets";

    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };

    public MagicSetsPage()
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
        AddSets();
        AddPowerToys();
    }

    private void AddSets()
    {
        var plans = DesktopPlans.Current;
        _panel.Children.Add(Heading("SetsAppSetsHeading"));
        _panel.Children.Add(Hint(Loc.Get("SetsAppSetsHint")));
        var save = Button("SetsAppSetSaveCommand", () =>
        {
            AppSets.SaveOpenWindows();
            Build();
        }, 0);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 4, 0, 8);
        _panel.Children.Add(save);
        var reopen = new CheckBox { Content = Loc.Get("SetsReopen"), IsChecked = plans.ReopenLastSession, Margin = new Thickness(0, 2, 0, 2) };
        reopen.Click += (_, _) =>
        {
            plans.ReopenLastSession = reopen.IsChecked == true;
            if (!plans.ReopenLastSession) plans.LastSession = null;
            DesktopPlans.Save();
        };
        _panel.Children.Add(reopen);
        _panel.Children.Add(Hint(Loc.Get("SetsReopenHint")));
        var screens = OpenWindows.Screens().Select(s => s.Device).ToList();
        foreach (var set in plans.Sets.ToList())
        {
            var box = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
            var head = new DockPanel { Style = (Style)FindResource("Row") };
            var name = new TextBox { Text = set.Name, Width = 220, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            System.Windows.Automation.AutomationProperties.SetName(name, Loc.Get("SetsAppSetName"));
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
            head.Children.Add(Button("SetsAppSetOpen", () => _ = AppSets.Open(set)));
            head.Children.Add(Button("SetsAppSetUpdate", () =>
            {
                AppSets.Update(set);
                Build();
            }));
            head.Children.Add(Button("SetsAppSetDelete", () =>
            {
                if (!ConfirmDialog.Ask(Loc.Get("SetsAppSetsHeading"), Loc.Format("SetsAppSetDeleteConfirm", set.Name))) return;
                plans.Sets.Remove(set);
                DesktopPlans.Save();
                Build();
            }));
            box.Children.Add(head);
            var reuse = new CheckBox { Content = Loc.Get("SetsAppSetReuse"), IsChecked = set.UseOpenWindows, Margin = new Thickness(0, 2, 0, 4) };
            reuse.Click += (_, _) =>
            {
                set.UseOpenWindows = reuse.IsChecked == true;
                DesktopPlans.Save();
            };
            box.Children.Add(reuse);
            foreach (var item in set.Apps.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(16, 1, 0, 1) };
                var remove = Button("SetsAppRemove", () =>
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
        if (screens.Count > 1) parts.Add(screen >= 0 ? Loc.Format("SetsAppSetScreen", screen + 1) : Loc.Get("SetsAppSetScreenGone"));
        if (!string.IsNullOrEmpty(item.DesktopName)) parts.Add(item.DesktopName);
        if (item.State == SetWindowState.Maximized) parts.Add(Loc.Get("SetsAppSetMaximized"));
        else if (item.State == SetWindowState.Minimized) parts.Add(Loc.Get("SetsAppSetMinimized"));
        return string.Join("  ·  ", parts);
    }

    private void AddPowerToys()
    {
        var workspaces = PowerToysWorkspaces.List();
        if (workspaces.Count == 0) return;
        _panel.Children.Add(Heading("SetsPowerToysHeading"));
        _panel.Children.Add(Hint(Loc.Get("SetsPowerToysHint")));
        foreach (var (id, name) in workspaces)
        {
            var row = new DockPanel { Style = (Style)FindResource("Row") };
            row.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("Label") });
            row.Children.Add(Button("SetsAppSetOpen", () => PowerToysWorkspaces.Open(id), 0));
            _panel.Children.Add(row);
        }
    }
}
