using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Groups.Models;
using Groups.Services;

namespace Groups.Views;

/// <summary>
/// The window groups' page in HDE's settings: grouping by dragging, where the tabs go, the rules
/// for programs' new windows, programs never grouped, and the saved groups.
/// </summary>
internal sealed class GroupsPanel : ScrollViewer
{
    public const string PageId = "groups";

    private readonly GroupManager _manager;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };
    private readonly ListBox _rules = new() { Height = 120, Margin = new Thickness(0, 4, 0, 4) };
    private readonly ListBox _never = new() { Height = 90, Margin = new Thickness(0, 4, 0, 4) };
    private readonly ListBox _saved = new() { Height = 110, Margin = new Thickness(0, 4, 0, 4) };

    public GroupsPanel(GroupManager manager)
    {
        _manager = manager;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        var s = manager.Settings;

        Heading("GroupsHeading");
        Hint("GroupsHint");
        Check("GroupsByDragging", s.GroupByDragging, v => s.GroupByDragging = v);
        _panel.Children.Add(Row("GroupsHoldLabel", Choice(new[]
        {
            (Loc.Get("GroupsHoldNone"), (object)HoldKey.None), ("Shift", HoldKey.Shift), ("Ctrl", HoldKey.Ctrl), ("Alt", HoldKey.Alt),
        }, s.HoldToNotGroup, v => s.HoldToNotGroup = (HoldKey)v!)));
        _panel.Children.Add(Row("GroupsTabsLabel", Choice(new[]
        {
            (Loc.Get("GroupsTabsAbove"), (object)TabsPlace.Above), (Loc.Get("GroupsTabsTitleBar"), TabsPlace.TitleBar),
        }, s.Tabs, v => s.Tabs = (TabsPlace)v!)));
        Hint("GroupsTabsHint");
        Hint("GroupsKeysHint");
        Hint("GroupsLimitsHint");

        Heading("GroupsRulesHeading");
        Hint("GroupsRulesHint");
        _panel.Children.Add(_rules);
        var program = new TextBox { Width = 160, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(program, Loc.Get("GroupsRuleProgram"));
        var group = new TextBox { Width = 140, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        System.Windows.Automation.AutomationProperties.SetName(group, Loc.Get("GroupsRuleGroup"));
        var mode = new ComboBox { Width = 190, Margin = new Thickness(8, 0, 0, 0) };
        mode.Items.Add(new ComboBoxItem { Content = Loc.Get("GroupsRuleTogether"), Tag = RuleMode.WithEachOther });
        mode.Items.Add(new ComboBoxItem { Content = Loc.Get("GroupsRuleInto"), Tag = RuleMode.IntoGroup });
        mode.SelectedIndex = 0;
        mode.SelectionChanged += (_, _) => group.IsEnabled = mode.SelectedIndex == 1;
        var add = SmallButton("GroupsRuleAdd", () =>
        {
            var exe = Path.GetFileName(program.Text.Trim().Trim('"'));
            if (exe.Length == 0) return;
            var into = mode.SelectedIndex == 1 && group.Text.Trim().Length > 0;
            s.Rules.RemoveAll(r => string.Equals(r.Program, exe, StringComparison.OrdinalIgnoreCase));
            s.Rules.Add(new GroupRule { Program = exe, Mode = into ? RuleMode.IntoGroup : RuleMode.WithEachOther, Group = into ? group.Text.Trim() : null });
            program.Text = group.Text = "";
            Changed();
        });
        add.Margin = new Thickness(8, 0, 0, 0);
        _panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { program, mode, group, add } });
        _panel.Children.Add(SmallButton("GroupsRemove", () =>
        {
            if (_rules.SelectedItem is ListBoxItem { Tag: GroupRule rule })
            {
                s.Rules.Remove(rule);
                Changed();
            }
        }, first: true));
        _panel.Children.Add(Row("GroupsDelayLabel", Slider(s.JoinDelayMilliseconds, GroupsSettings.MinDelay, 3000, 100, "ms", v => s.JoinDelayMilliseconds = (int)v)));
        Hint("GroupsDelayHint");

        Heading("GroupsNeverHeading");
        Hint("GroupsNeverHint");
        _panel.Children.Add(_never);
        var never = new TextBox { Width = 160, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(never, Loc.Get("GroupsRuleProgram"));
        var addNever = SmallButton("GroupsNeverAdd", () =>
        {
            var exe = Path.GetFileName(never.Text.Trim().Trim('"'));
            if (exe.Length == 0 || GroupLogic.IsNever(exe, s.Never)) return;
            s.Never.Add(exe);
            never.Text = "";
            Changed();
        });
        addNever.Margin = new Thickness(8, 0, 0, 0);
        var removeNever = SmallButton("GroupsRemove", () =>
        {
            if (_never.SelectedItem is ListBoxItem { Tag: string exe })
            {
                s.Never.RemoveAll(n => string.Equals(n, exe, StringComparison.OrdinalIgnoreCase));
                Changed();
            }
        });
        _panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { never, addNever, removeNever } });

        Heading("GroupsSavedHeading");
        Hint("GroupsSavedHint");
        _panel.Children.Add(_saved);
        _panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                SmallButton("GroupsSavedOpen", () =>
                {
                    if (_saved.SelectedItem is ListBoxItem { Tag: SavedGroup g }) _manager.Open(g.Name);
                }, first: true),
                SmallButton("GroupsRemove", () =>
                {
                    if (_saved.SelectedItem is ListBoxItem { Tag: SavedGroup g })
                    {
                        s.Saved.Remove(g);
                        Changed();
                    }
                }),
            },
        });
        Fill();
    }

    private void Changed()
    {
        _manager.Apply();
        Fill();
    }

    /// <summary>The lists, as the settings are now.</summary>
    private void Fill()
    {
        var s = _manager.Settings;
        _rules.Items.Clear();
        foreach (var r in s.Rules)
        {
            var what = r.Mode == RuleMode.IntoGroup ? Loc.Format("GroupsRuleIntoShown", r.Group ?? "") : Loc.Get("GroupsRuleTogetherShown");
            _rules.Items.Add(new ListBoxItem { Content = $"{r.Program}  —  {what}", Tag = r });
        }
        if (s.Rules.Count == 0) _rules.Items.Add(new ListBoxItem { Content = Loc.Get("GroupsNone"), IsEnabled = false });
        _never.Items.Clear();
        foreach (var n in s.Never) _never.Items.Add(new ListBoxItem { Content = n, Tag = n });
        if (s.Never.Count == 0) _never.Items.Add(new ListBoxItem { Content = Loc.Get("GroupsNone"), IsEnabled = false });
        _saved.Items.Clear();
        foreach (var g in s.Saved)
            _saved.Items.Add(new ListBoxItem { Content = $"{g.Name}  —  {string.Join(", ", g.Members.Select(m => Path.GetFileNameWithoutExtension(m.Program)))}", Tag = g });
        if (s.Saved.Count == 0) _saved.Items.Add(new ListBoxItem { Content = Loc.Get("GroupsSavedNone"), IsEnabled = false });
    }

    // ------------------------------------------------------------ building blocks (as the other modules' pages)

    private void Heading(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Heading") });

    private void Hint(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 2, 0, 8) });

    private static Button SmallButton(string key, Action click, bool first = false)
    {
        var button = new Button { Content = Loc.Get(key), Margin = new Thickness(first ? 0 : 8, 0, 0, 4) };
        button.Click += (_, _) => click();
        return button;
    }

    private void Check(string key, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = Loc.Get(key), IsChecked = value, Margin = new Thickness(0, 6, 0, 0) };
        RoutedEventHandler changed = (_, _) =>
        {
            set(box.IsChecked == true);
            _manager.Apply();
        };
        box.Checked += changed;
        box.Unchecked += changed;
        _panel.Children.Add(box);
    }

    private DockPanel Row(string labelKey, FrameworkElement control)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        System.Windows.Automation.AutomationProperties.SetName(control, Loc.Get(labelKey));
        DockPanel.SetDock(control, Dock.Left);
        row.Children.Add(control);
        return row;
    }

    private ComboBox Choice((string Text, object Value)[] choices, object current, Action<object?> set)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (text, value) in choices) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, current));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem chosen) return;
            set(chosen.Tag);
            _manager.Apply();
        };
        return box;
    }

    private FrameworkElement Slider(double value, double min, double max, double step, string unit, Action<double> set)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, Width = 220, TickFrequency = step, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, AutoToolTipPlacement = AutoToolTipPlacement.TopLeft,
        };
        string Show(double v) => unit.Length == 0 ? v.ToString("0") : $"{v:0} {unit}";
        var shown = new TextBlock { Text = Show(value), Width = 70, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = Show(e.NewValue);
            set(e.NewValue);
            _manager.Apply();
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, shown } };
    }
}
