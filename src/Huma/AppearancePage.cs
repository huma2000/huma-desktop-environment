using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Huma;

/// <summary>
/// HUMA's look in one place: a theme to start from, light or dark, the accent, the type, the
/// corners and every colour, for the light and the dark look. Everything shows at once in every
/// module. Themes can be saved to a file and loaded from one; and every garden and dock that has
/// its own colours can be made to follow the theme again.
/// </summary>
internal sealed class AppearancePage : ScrollViewer
{
    public const string PageId = "appearance";
    private const long MaxThemeFile = 256 * 1024;

    private readonly IReadOnlyList<IHumaModule> _modules;
    private readonly ThemeSpec _before = Theme.Spec; // "Back to how it was"
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private ThemeSpec _spec = Theme.Spec;
    private bool? _editingDark; // null: the look in use

    public AppearancePage(IReadOnlyList<IHumaModule> modules)
    {
        _modules = modules;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        _saveSoon.Tick += (_, _) =>
        {
            _saveSoon.Stop();
            Theme.Spec.Save();
        };
        Unloaded += (_, _) => SaveNow();
        // Changed elsewhere (the tray's light/dark menu, say): shown when the page comes back.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && Theme.Spec.ToJson() != _spec.ToJson()) Build();
        };
        Build();
    }

    private void SaveNow()
    {
        if (!_saveSoon.IsEnabled) return;
        _saveSoon.Stop();
        Theme.Spec.Save();
    }

    /// <summary>A change shown everywhere now; written to disk a moment later (sliders change often).</summary>
    private void Change(Action<ThemeSpec> change)
    {
        change(_spec);
        Theme.Set(_spec, save: false);
        _spec = Theme.Spec; // as normalized
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    /// <summary>A whole new theme (a preset, a file): shown and saved, and the page made again.</summary>
    private void Replace(ThemeSpec spec)
    {
        _saveSoon.Stop();
        Theme.Set(spec);
        Build();
    }

    /// <summary>After the event being handled (the page is made again, and the control that raised it goes).</summary>
    private void Later(Action action) => Dispatcher.InvokeAsync(action);

    // ------------------------------------------------------------ the page

    private void Build()
    {
        _spec = Theme.Spec;
        _panel.Children.Clear();

        Heading("HumaThemeHeading");
        Hint("HumaThemeHint");
        _panel.Children.Add(Row("HumaThemePreset", Presets()));
        var name = new TextBox { Text = _spec.Name, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        name.LostFocus += (_, _) =>
        {
            var text = name.Text.Trim();
            if (text.Length > 0 && text != _spec.Name) Change(s => s.Name = text);
        };
        _panel.Children.Add(Row("HumaThemeName", name));
        _panel.Children.Add(Row("HumaThemeMode", Choice(
            new[] { (Loc.Get("HumaModeAuto"), (object)AppTheme.Auto), (Loc.Get("HumaModeLight"), AppTheme.Light), (Loc.Get("HumaModeDark"), AppTheme.Dark) },
            _spec.Mode, v =>
            {
                Change(s => s.Mode = (AppTheme)v!);
                if (_editingDark is null) Later(Build); // the colours shown are the look in use
            })));
        _panel.Children.Add(Row("HumaThemeAccent", Choice(
            new[] { (Loc.Get("HumaAccentTheme"), (object)ThemeAccent.Theme), (Loc.Get("HumaAccentWindows"), ThemeAccent.Windows) },
            _spec.AccentFrom, v => Change(s => s.AccentFrom = (ThemeAccent)v!))));

        Heading("HumaTypeHeading");
        _panel.Children.Add(Row("HumaFont", Fonts()));
        _panel.Children.Add(Row("HumaFontSize", Slider(_spec.FontSize, 9, 20, v => Change(s => s.FontSize = v))));

        Heading("HumaCornersHeading");
        Hint("HumaCornersHint");
        _panel.Children.Add(Row("HumaCornerSmall", Slider(_spec.Corners.Small, 0, 12, v => Change(s => s.Corners.Small = v))));
        _panel.Children.Add(Row("HumaCornerMenu", Slider(_spec.Corners.Menu, 0, 16, v => Change(s => s.Corners.Menu = v))));
        _panel.Children.Add(Row("HumaCornerSurface", Slider(_spec.Corners.Surface, 0, 32, v => Change(s => s.Corners.Surface = v))));
        _panel.Children.Add(Row("HumaCornerGarden", Slider(_spec.Corners.Garden, 0, 24, v => Change(s => s.Corners.Garden = v))));

        Heading("HumaEdgesHeading");
        Hint("HumaEdgesHint");
        _panel.Children.Add(Row("HumaDecor", Choice(
            new[] { (Loc.Get("HumaDecorModern"), (object)ThemeDecor.Modern), (Loc.Get("HumaDecorHaiku"), ThemeDecor.Haiku), (Loc.Get("HumaDecorFluent"), ThemeDecor.Fluent), (Loc.Get("HumaDecorClassic"), ThemeDecor.Classic), (Loc.Get("HumaDecorGlossy"), ThemeDecor.Glossy) },
            _spec.Decor, v => Change(s => s.Decor = (ThemeDecor)v!))));
        _panel.Children.Add(Row("HumaFrame", Choice(
            Enum.GetValues<ThemeFrame>().Select(f => (Loc.Get("HumaFrame" + f), (object)f)).ToArray(),
            _spec.Frame, v => Change(s => s.Frame = (ThemeFrame)v!))));
        _panel.Children.Add(Row("HumaTitleBars", Choice(
            new[] { (Loc.Get("HumaTitleBarsOwn"), (object)0), (Loc.Get("HumaTitleBarsAll"), 1), (Loc.Get("HumaTitleBarsTabs"), 2) },
            !_spec.TintAppTitleBars ? 0 : _spec.AppTabs ? 2 : 1, v =>
            {
                Change(s =>
                {
                    s.TintAppTitleBars = (int)v! > 0;
                    s.AppTabs = (int)v! == 2;
                });
                Later(Build); // the tabs' hint, shown or not
            })));
        if (_spec.TintAppTitleBars && _spec.AppTabs)
        {
            Hint("HumaTitleBarsTabsHint");
            if (AppTabs.ExceptionCount > 0)
            {
                var again = new Button { Content = Loc.Get("HumaTitleBarsTabsAgain"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
                again.Click += (_, _) =>
                {
                    AppTabs.ClearExceptions();
                    Later(Build);
                };
                _panel.Children.Add(again);
            }
            // Windows run as administrator get tabs only through HDE's helper, started here (asked first).
            if (!AdminWindows.Running)
            {
                var admin = new Button { Content = Loc.Get("HumaAdminStart"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
                admin.Click += async (_, _) =>
                {
                    if (await AdminWindows.StartAsync(AdminAsk.Ask)) Later(Build);
                };
                _panel.Children.Add(admin);
            }
            else Hint("HumaAdminRunning");
        }
        _panel.Children.Add(Toggle("HumaBevel", _spec.Bevel, on => Change(s => s.Bevel = on)));
        _panel.Children.Add(Toggle("HumaTitleTabs", _spec.TitleTabs, on => Change(s => s.TitleTabs = on)));

        Heading("HumaColorsHeading");
        Hint("HumaColorsHint");
        var dark = _editingDark ?? Theme.IsDark;
        _panel.Children.Add(Row("HumaColorsOf", Choice(
            new[] { (Loc.Get("HumaColorsLight"), (object)false), (Loc.Get("HumaColorsDark"), true) },
            dark, v =>
            {
                _editingDark = (bool)v!;
                Later(Build);
            })));
        foreach (var color in Enum.GetValues<ThemeColor>()) _panel.Children.Add(ColorRow(color, dark));

        Heading("HumaThemeShareHeading");
        Hint("HumaThemeShareHint");
        _panel.Children.Add(Buttons(
            ("HumaThemeImport", Import),
            ("HumaThemeExport", Export),
            ("HumaThemeUndo", () => Replace(_before)),
            ("HumaThemeReset", () => Replace(ThemePresets.Huma()))));

        Heading("HumaFollowHeading");
        Hint("HumaFollowHint");
        _panel.Children.Add(Buttons(("HumaFollowButton", FollowTheme)));
    }

    private ComboBox Presets()
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        box.Items.Add(new ComboBoxItem { Content = Loc.Get("HumaThemePresetPick"), IsEnabled = false });
        foreach (var (key, make) in ThemePresets.All) box.Items.Add(new ComboBoxItem { Content = Loc.Get(key), Tag = make });
        box.SelectedIndex = 0;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: Func<ThemeSpec> make }) Later(() => Replace(make()));
        };
        return box;
    }

    private ComboBox Fonts()
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left, MaxDropDownHeight = 420 };
        var names = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!names.Contains(_spec.Font, StringComparer.OrdinalIgnoreCase)) names.Insert(0, _spec.Font);
        foreach (var n in names)
        {
            var item = new ComboBoxItem { Content = n, Tag = n };
            item.Loaded += (_, _) => item.FontFamily = new FontFamily(n); // each in its own type, once seen
            box.Items.Add(item);
        }
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, _spec.Font, StringComparison.OrdinalIgnoreCase));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: string font }) Change(s => s.Font = font);
        };
        return box;
    }

    /// <summary>A colour: its swatch and value; typed, picked from the screen, or back to the theme's default.</summary>
    private FrameworkElement ColorRow(ThemeColor color, bool dark)
    {
        var own = (dark ? _spec.Dark : _spec.Light).TryGetValue(color, out var set) ? set : null;
        var shown = _spec.Get(color, dark);
        var swatch = new Border
        {
            Width = 34, Height = 22, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(shown), BorderBrush = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center,
        };
        var text = new TextBox { Text = ThemeSpec.Format(shown), Width = 110, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(text, Loc.Get("HumaColor" + color));
        var stale = false; // the row is made again after a change; its box losing focus then means nothing
        void Set(string? value)
        {
            stale = true;
            Change(s =>
            {
                var map = dark ? s.Dark : s.Light;
                if (value is null) map.Remove(color);
                else map[color] = value;
            });
            Later(Build);
        }
        void Typed()
        {
            if (stale) return;
            if (ThemeSpec.Parse(text.Text.Trim()) is { } c)
            {
                if (c != shown) Set(ThemeSpec.Format(c));
            }
            else text.Text = ThemeSpec.Format(shown);
        }
        text.LostFocus += (_, _) => Typed();
        text.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Typed();
        };
        // Any colour, in the picker (which also takes one from the screen); the swatch opens it too.
        void Choose()
        {
            if (ColorPicker.Ask(ThemeSpec.Format(shown), alpha: true) is { } chosen && ThemeSpec.Parse(chosen) != shown) Set(chosen);
        }
        var pick = new Button { Content = Loc.Get("ColorPickerMore"), Margin = new Thickness(8, 0, 0, 0) };
        pick.Click += (_, _) => Choose();
        swatch.Cursor = Cursors.Hand;
        swatch.MouseLeftButtonUp += (_, _) => Choose();
        var reset = new Button { Content = Loc.Get("HumaColorDefault"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = own is not null };
        reset.Click += (_, _) => Set(null);
        var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, text, pick, reset } };
        var row = Row("HumaColor" + color, line);
        row.ToolTip = Loc.Get("HumaColorTip" + color);
        return row;
    }

    // ------------------------------------------------------------ files and the modules

    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = Loc.Get("HumaThemeFilter") + " (*.humatheme)|*.humatheme|JSON (*.json)|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        ThemeSpec? spec = null;
        try
        {
            if (new FileInfo(dialog.FileName).Length <= MaxThemeFile) spec = ThemeSpec.FromJson(File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Reading a theme file failed", ex);
        }
        if (spec is null)
        {
            MessageBox.Show(Window.GetWindow(this)!, Loc.Get("HumaThemeImportFailed"), Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Replace(spec);
    }

    private void Export()
    {
        SaveNow();
        var dialog = new SaveFileDialog
        {
            Filter = Loc.Get("HumaThemeFilter") + " (*.humatheme)|*.humatheme",
            FileName = (FileNames.IsValidName(_spec.Name) ? _spec.Name : "HDE") + ".humatheme",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, Theme.Spec.ToJson()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving a theme file failed", ex);
            MessageBox.Show(Window.GetWindow(this)!, ex.Message, Loc.Get("HumaSettingsTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void FollowTheme()
    {
        if (!ConfirmDialog.Ask(Loc.Get("HumaFollowHeading"), Loc.Get("HumaFollowConfirm"))) return;
        foreach (var module in _modules)
        {
            try { module.FollowTheme(); }
            catch (Exception ex) { Log.Error($"The {module.Id} module couldn't follow the theme", ex); }
        }
    }

    // ------------------------------------------------------------ building blocks

    private static CheckBox Toggle(string key, bool on, Action<bool> set)
    {
        var box = new CheckBox { Content = Loc.Get(key), IsChecked = on, Margin = new Thickness(0, 4, 0, 4) };
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    private void Heading(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Heading") });

    private void Hint(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Hint") });

    private DockPanel Row(string labelKey, FrameworkElement control)
    {
        var row = new DockPanel { Style = (Style)FindResource("Row") };
        row.Children.Add(new TextBlock { Text = Loc.Get(labelKey), Style = (Style)FindResource("Label") });
        System.Windows.Automation.AutomationProperties.SetName(control, Loc.Get(labelKey));
        DockPanel.SetDock(control, Dock.Left);
        row.Children.Add(control);
        return row;
    }

    private static ComboBox Choice((string Text, object Value)[] choices, object current, Action<object?> set)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (text, value) in choices) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, current));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem chosen) set(chosen.Tag);
        };
        return box;
    }

    /// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/>, with its value beside it.</summary>
    private static FrameworkElement Slider(double value, double min, double max, Action<double> set)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, Width = 220, TickFrequency = 1, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, AutoToolTipPlacement = AutoToolTipPlacement.TopLeft,
        };
        var shown = new TextBlock { Text = value.ToString("0"), Width = 40, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = e.NewValue.ToString("0");
            set(e.NewValue);
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, shown } };
    }

    private static StackPanel Buttons(params (string Key, Action Click)[] buttons)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
        foreach (var (key, click) in buttons)
        {
            var button = new Button { Content = Loc.Get(key), Margin = new Thickness(0, 0, 8, 0) };
            button.Click += (_, _) => click();
            line.Children.Add(button);
        }
        return line;
    }
}
