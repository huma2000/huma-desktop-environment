using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MagicStart.Models;
using MagicStart.Services;

namespace MagicStart.Views;

/// <summary>The Start page in HUMA's settings: what opens it, how it shows the apps, its size.</summary>
internal sealed class StartPanel : ScrollViewer
{
    public const string PageId = "magicstart";

    private readonly StartMenu _menu;
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 8, 24, 20) };

    public StartPanel(StartMenu menu)
    {
        _menu = menu;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        Content = _panel;
        var s = menu.Settings;

        Heading("StartHeading");
        Hint("StartHint");
        var open = new Button { Content = Loc.Get("StartOpenNow"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 10) };
        open.Click += (_, _) => _menu.Toggle(null);
        _panel.Children.Add(open);

        Check("StartWindowsKey", s.WindowsKey, on => s.WindowsKey = on);
        Hint("StartWindowsKeyHint");
        Check("StartWinXMenu", s.WinXMenu, on => s.WinXMenu = on);
        Hint("StartWinXMenuHint");
        _panel.Children.Add(Row("StartHotkeyLabel", HotkeyBox()));
        _panel.Children.Add(_hotkeyNote);
        ShowHotkeyNote();

        _panel.Children.Add(Row("StartStyleLabel", Choice(new[]
        {
            (Loc.Get("StartStyleAutomatic"), (object)StartStyle.Automatic), (Loc.Get("StartStyleFull"), StartStyle.Full), (Loc.Get("StartStyleCascading"), StartStyle.Cascading),
        }, s.Style, v => s.Style = (StartStyle)v!)));
        _panel.Children.Add(Row("StartPlaceLabel", Choice(new[]
        {
            (Loc.Get("StartPlaceCenter"), (object)StartPlace.Center), (Loc.Get("StartPlaceLeft"), StartPlace.Left), (Loc.Get("StartPlaceRight"), StartPlace.Right),
        }, s.Place, v => s.Place = (StartPlace)v!)));
        Hint("StartPlaceHint");
        _panel.Children.Add(Row("StartViewLabel", Choice(new[] { (Loc.Get("StartViewList"), (object)StartView.List), (Loc.Get("StartViewGrid"), StartView.Grid) }, s.View, v => s.View = (StartView)v!)));
        _panel.Children.Add(Row("StartOrderLabel", Choice(new[] { (Loc.Get("StartOrderName"), (object)StartOrder.Alphabetical), (Loc.Get("StartOrderUser"), StartOrder.UserDefined) }, s.Order, v => s.Order = (StartOrder)v!)));
        Hint("StartOrderHint");
        _panel.Children.Add(Row("StartSizeLabel", Slider(s.SizePercent, 70, 160, v => s.SizePercent = (int)v)));

        Check("StartKeepReady", s.KeepReady, on => s.KeepReady = on);
        Hint("StartKeepReadyHint");
        if (PaletteExtensions.Available)
        {
            Check("StartPaletteExtensions", s.PaletteExtensions, on => s.PaletteExtensions = on);
            Hint("StartPaletteExtensionsHint");
        }
    }

    private readonly TextBlock _hotkeyNote = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };

    private void ShowHotkeyNote()
    {
        var taken = !_menu.HotkeyWorks;
        _hotkeyNote.Text = Loc.Get(taken ? "StartHotkeyTaken" : "StartHotkeyHint");
        _hotkeyNote.SetResourceReference(TextBlock.ForegroundProperty, taken ? "Huma.Error" : "Huma.MenuDisabled");
    }

    /// <summary>A box that takes the shortcut pressed in it; Backspace or Delete leaves none.</summary>
    private FrameworkElement HotkeyBox()
    {
        var box = new TextBox { Width = 220, IsReadOnly = true, IsReadOnlyCaretVisible = false, Text = _menu.Settings.Hotkey ?? Loc.Get("StartHotkeyNone") };
        box.GotKeyboardFocus += (_, _) => _menu.PauseHotkey(true);
        box.LostKeyboardFocus += (_, _) =>
        {
            _menu.PauseHotkey(false);
            ShowHotkeyNote();
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (key == System.Windows.Input.Key.Tab) return; // moves on, as always
            e.Handled = true;
            if (key is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None)
            {
                _menu.Settings.Hotkey = null;
                box.Text = Loc.Get("StartHotkeyNone");
                _menu.Apply();
                return;
            }
            if (GlobalHotkey.Format(System.Windows.Input.Keyboard.Modifiers, key) is not { } text || GlobalHotkey.Parse(text) is null) return;
            _menu.Settings.Hotkey = text;
            box.Text = text;
            _menu.Apply();
        };
        return box;
    }

    private void Heading(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Heading") });

    private void Hint(string key) => _panel.Children.Add(new TextBlock { Text = Loc.Get(key), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 2, 0, 8) });

    private void Check(string key, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = Loc.Get(key), IsChecked = value, Margin = new Thickness(0, 6, 0, 0) };
        RoutedEventHandler changed = (_, _) =>
        {
            set(box.IsChecked == true);
            _menu.Apply();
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
            _menu.Apply();
        };
        return box;
    }

    private FrameworkElement Slider(double value, double min, double max, Action<double> set)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, Width = 220, TickFrequency = 5, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, AutoToolTipPlacement = AutoToolTipPlacement.TopLeft,
        };
        var shown = new TextBlock { Text = value.ToString("0") + " %", Width = 60, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = e.NewValue.ToString("0") + " %";
            set(e.NewValue);
            _menu.Apply();
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, shown } };
    }
}
