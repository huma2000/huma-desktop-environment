using System.Windows;
using System.Windows.Controls;
using Spells.Models;
using Spells.Services;

namespace Spells.Views;

/// <summary>
/// The gestures' page: when HDE answers the touchpad and what each three- and four-finger gesture
/// does; mouse gestures on or off, what starts them, and the signs with what each does.
/// </summary>
internal sealed class SpellsPage : ScrollViewer
{
    public const string PageId = "spells";

    private readonly SpellController _controller;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };

    public SpellsPage(SpellController controller)
    {
        _controller = controller;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Build(); };
        Build();
    }

    private SpellSettings Settings => _controller.Settings;

    private TextBlock Heading(string key) => new() { Text = Loc.Get(key), Style = (Style)FindResource("Heading") };
    private TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("Hint") };

    private static Button Button(string key, Action click, double left = 8)
    {
        var button = new Button { Content = Loc.Get(key), Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 3, 10, 3) };
        button.Click += (_, _) => click();
        return button;
    }

    private void Save()
    {
        _controller.Apply();
        Build();
    }

    private void Build()
    {
        _panel.Children.Clear();
        AddTouchpad();
        AddMouse();
        AddSpots();
    }

    // ------------------------------------------------------------ the screens' corners and edges

    private void AddSpots()
    {
        _panel.Children.Add(Heading("SpellsSpotsHeading"));
        _panel.Children.Add(Hint(Loc.Get("SpellsSpotsHint")));
        foreach (var binding in Settings.Spots)
        {
            var b = binding;
            var line = new DockPanel { Style = (Style)FindResource("Row") };
            line.Children.Add(new TextBlock { Text = Loc.Get("SpellsSpot" + b.Spot), Style = (Style)FindResource("Label") });
            line.Children.Add(new TextBlock { Text = Describe(b.Action), VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 });
            line.Children.Add(Button("SpellsChange", () =>
            {
                if (ActionEditor.Edit(b.Action) is not { } action) return;
                b.Action = action;
                Save();
            }));
            line.Children.Add(Button("SpellsClear", () =>
            {
                b.Action = null;
                Save();
            }));
            line.Children.Add(new FrameworkElement());
            _panel.Children.Add(line);
        }
        _panel.Children.Add(Delay("SpellsCornerDelay", Settings.CornerDelayMs, [0, 150, 300, 500, 1000], v => Settings.CornerDelayMs = v));
        _panel.Children.Add(Delay("SpellsEdgeDelay", Settings.EdgeDelayMs, [300, 600, 1000, 1500, 2000], v => Settings.EdgeDelayMs = v));
        var full = new CheckBox { Content = Loc.Get("SpellsSpotsFullScreen"), IsChecked = Settings.SpotsInFullScreen, Margin = new Thickness(0, 6, 0, 4) };
        full.Click += (_, _) =>
        {
            Settings.SpotsInFullScreen = full.IsChecked == true;
            Save();
        };
        _panel.Children.Add(full);
    }

    private DockPanel Delay(string labelKey, int now, int[] choices, Action<int> set)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        var box = new ComboBox { MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var ms in choices.Append(now).Distinct().Order())
            box.Items.Add(new ComboBoxItem { Content = ms == 0 ? Loc.Get("SpellsAtOnce") : Loc.Format("SpellsMs", ms), Tag = ms, IsSelected = ms == now });
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.Get(labelKey));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem { Tag: int ms }) return;
            set(ms);
            Save();
        };
        row.Children.Add(box);
        return row;
    }

    private static string Describe(HumaAction? action) => action is null ? Loc.Get("SpellsNothing") : HumaActions.Describe(action);

    // ------------------------------------------------------------ the touchpad

    private void AddTouchpad()
    {
        _panel.Children.Add(Heading("SpellsTouchpadHeading"));
        _panel.Children.Add(Hint(Loc.Get("SpellsTouchpadHint")));
        if (TouchpadReader.Count() == 0) _panel.Children.Add(Hint(Loc.Get("SpellsNoTouchpad")));

        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get("SpellsTouchpadWhen"), Style = (Style)FindResource("Label") });
        var when = new ComboBox { MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (use, key) in new[] { (TouchpadUse.AsShell, "SpellsTouchpadAsShell"), (TouchpadUse.Always, "SpellsTouchpadAlways"), (TouchpadUse.Off, "SpellsTouchpadOff") })
            when.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = use, IsSelected = Settings.Touchpad == use });
        System.Windows.Automation.AutomationProperties.SetName(when, Loc.Get("SpellsTouchpadWhen"));
        when.SelectionChanged += (_, _) =>
        {
            if (when.SelectedItem is not ComboBoxItem { Tag: TouchpadUse use } || use == Settings.Touchpad) return;
            Settings.Touchpad = use;
            Save();
        };
        row.Children.Add(when);
        _panel.Children.Add(row);
        if (Settings.Touchpad == TouchpadUse.Always) _panel.Children.Add(Hint(Loc.Get("SpellsTouchpadAlwaysHint")));
        if (Settings.Touchpad == TouchpadUse.Off) return;

        foreach (var binding in Settings.TouchpadGestures)
        {
            var b = binding;
            var line = new DockPanel { Style = (Style)FindResource("Row") };
            var name = Loc.Format("SpellsTouch" + b.Motion, b.Fingers);
            line.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("Label") });
            var what = new TextBlock { Text = Describe(b.Action), VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 };
            line.Children.Add(what);
            line.Children.Add(Button("SpellsChange", () =>
            {
                if (ActionEditor.Edit(b.Action) is not { } action) return;
                b.Action = action;
                Save();
            }));
            line.Children.Add(Button("SpellsClear", () =>
            {
                b.Action = null;
                Save();
            }));
            line.Children.Add(Button("SpellsUsual", () =>
            {
                b.Action = SpellSettings.DefaultTouch(b.Fingers, b.Motion);
                Save();
            }));
            line.Children.Add(new FrameworkElement()); // the last child fills the row
            _panel.Children.Add(line);
        }
    }

    // ------------------------------------------------------------ the trail

    /// <summary>How the trail looks, and a box to try it in with the mouse.</summary>
    private void AddTrailStyle()
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get("SpellsTrailStyle"), Style = (Style)FindResource("Label") });
        var pick = new ComboBox { MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var look in Enum.GetValues<TrailStyle>())
            pick.Items.Add(new ComboBoxItem { Content = Loc.Get("SpellsTrail" + look), Tag = look, IsSelected = Settings.Trail == look });
        System.Windows.Automation.AutomationProperties.SetName(pick, Loc.Get("SpellsTrailStyle"));
        row.Children.Add(pick);
        _panel.Children.Add(row);

        var box = new TrailTryBox(Settings.Trail);
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedItem is not ComboBoxItem { Tag: TrailStyle look } || look == Settings.Trail) return;
            Settings.Trail = look;
            box.Look = look;
            _controller.Apply(); // not Save(): the page stays as it is, the try-it box too
        };
        _panel.Children.Add(box);
    }

    // ------------------------------------------------------------ the mouse

    private void AddMouse()
    {
        _panel.Children.Add(Heading("SpellsMouseHeading"));
        _panel.Children.Add(Hint(Loc.Get("SpellsMouseHint")));
        var on = new CheckBox { Content = Loc.Get("SpellsMouseOn"), IsChecked = Settings.MouseOn, Margin = new Thickness(0, 6, 0, 4) };
        on.Click += (_, _) =>
        {
            Settings.MouseOn = on.IsChecked == true;
            Save();
        };
        _panel.Children.Add(on);

        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get("SpellsTrigger"), Style = (Style)FindResource("Label") });
        var trigger = new ComboBox { MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (kind, key) in new[] { (MouseTrigger.Keys, "SpellsTriggerKeys"), (MouseTrigger.Right, "SpellsTriggerRight"), (MouseTrigger.Middle, "SpellsTriggerMiddle") })
            trigger.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = kind, IsSelected = Settings.MouseTrigger == kind });
        System.Windows.Automation.AutomationProperties.SetName(trigger, Loc.Get("SpellsTrigger"));
        trigger.SelectionChanged += (_, _) =>
        {
            if (trigger.SelectedItem is not ComboBoxItem { Tag: MouseTrigger kind } || kind == Settings.MouseTrigger) return;
            Settings.MouseTrigger = kind;
            Save();
        };
        row.Children.Add(trigger);
        _panel.Children.Add(row);

        if (Settings.MouseTrigger == MouseTrigger.Keys)
        {
            var keysRow = new DockPanel { Style = (Style)FindResource("Row") };
            keysRow.Children.Add(new TextBlock { Text = Loc.Get("SpellsKeys"), Style = (Style)FindResource("Label") });
            var keys = new StackPanel { Orientation = Orientation.Horizontal };
            var held = Settings.MouseKeys.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var name in new[] { "Ctrl", "Alt", "Shift", "Win" })
            {
                var box = new CheckBox { Content = name, IsChecked = held.Contains(name, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                box.Click += (_, _) =>
                {
                    var now = held.Where(k => !k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (box.IsChecked == true) now.Add(name);
                    Settings.MouseKeys = string.Join("+", new[] { "Ctrl", "Alt", "Shift", "Win" }.Where(k => now.Contains(k, StringComparer.OrdinalIgnoreCase)));
                    Save();
                };
                keys.Children.Add(box);
            }
            keysRow.Children.Add(keys);
            _panel.Children.Add(keysRow);
            if (MouseSpellHook.KeysOf(Settings.MouseKeys) == 0) _panel.Children.Add(Hint(Loc.Get("SpellsKeysNone")));
            else if (Settings.MouseKeys.Equals("Shift", StringComparison.OrdinalIgnoreCase)) _panel.Children.Add(Hint(Loc.Get("SpellsKeysShift")));
        }
        else _panel.Children.Add(Hint(Loc.Get(Settings.MouseTrigger == MouseTrigger.Right ? "SpellsTriggerRightHint" : "SpellsTriggerMiddleHint")));

        var trail = new CheckBox { Content = Loc.Get("SpellsShowTrail"), IsChecked = Settings.ShowTrail, Margin = new Thickness(0, 6, 0, 4) };
        trail.Click += (_, _) =>
        {
            Settings.ShowTrail = trail.IsChecked == true;
            Save();
        };
        _panel.Children.Add(trail);
        if (Settings.ShowTrail) AddTrailStyle();

        _panel.Children.Add(new TextBlock { Text = Loc.Get("SpellsSigns"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
        if (Settings.MouseGestures.Count == 0) _panel.Children.Add(Hint(Loc.Get("SpellsNoSigns")));
        foreach (var binding in Settings.MouseGestures.ToList())
        {
            var b = binding;
            var line = new DockPanel { Style = (Style)FindResource("Row") };
            var sign = new TextBlock { Text = StrokeRecognizer.Arrows(b.Strokes), FontSize = 18, Width = 110, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(sign, string.Join(", ", b.Strokes.Select(c => Loc.Get("SpellsStroke" + c))));
            line.Children.Add(sign);
            line.Children.Add(new TextBlock { Text = Describe(b.Action), VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 });
            line.Children.Add(Button("SpellsChange", () =>
            {
                if (ActionEditor.Edit(b.Action) is not { } action) return;
                b.Action = action;
                Save();
            }));
            line.Children.Add(Button("SpellsRedraw", () =>
            {
                if (SignDialog.Record(Window.GetWindow(this)) is not { } strokes || strokes == b.Strokes) return;
                Settings.MouseGestures.RemoveAll(other => other != b && other.Strokes == strokes); // the sign is this one's now
                b.Strokes = strokes;
                Save();
            }));
            line.Children.Add(Button("SpellsRemove", () =>
            {
                Settings.MouseGestures.Remove(b);
                Save();
            }));
            line.Children.Add(new FrameworkElement());
            _panel.Children.Add(line);
        }

        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        add.Children.Add(Button("SpellsAdd", AddSign, 0));
        add.Children.Add(Button("SpellsReset", () =>
        {
            if (!ConfirmDialog.Ask(Loc.Get("SpellsPageTitle"), Loc.Get("SpellsResetAsk"))) return;
            Settings.MouseGestures.Clear();
            Settings.MouseGestures.AddRange(SpellSettings.DefaultMouse());
            Save();
        }));
        _panel.Children.Add(add);
    }

    private void AddSign()
    {
        if (SignDialog.Record(Window.GetWindow(this)) is not { } strokes) return;
        var existing = Settings.MouseGestures.Find(b => b.Strokes == strokes);
        if (ActionEditor.Edit(existing?.Action) is not { } action) return;
        if (existing is not null) existing.Action = action;
        else Settings.MouseGestures.Add(new MouseBinding { Strokes = strokes, Action = action });
        Save();
    }
}
