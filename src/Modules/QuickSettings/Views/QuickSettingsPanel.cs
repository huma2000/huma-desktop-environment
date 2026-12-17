using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Huma.Core.Widgets;

using QuickSettings.Services;

namespace QuickSettings.Views;

/// <summary>
/// HDE's quick settings (v0.34), Explorer's Win+A panel when it isn't there:
/// - volume, mute and the sound output, through the widgets' Core Audio code;
/// - brightness (<see cref="Brightness"/>);
/// - Wi-Fi networks, connecting to saved ones (<see cref="WiFi"/>);
/// - the battery;
/// - buttons for what has no public switch (Bluetooth, night light, energy saver…), opening
///   Windows' Settings there.
/// In the main screen's bottom right corner; closes when something else is clicked, or with Esc.
/// </summary>
public sealed class QuickSettingsPanel : Window
{
    private static QuickSettingsPanel? _open;
    private readonly DispatcherTimer _brightnessLater = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private int _brightnessWanted = -1;

    public static bool IsOpen => _open is not null;

    public static void Toggle()
    {
        if (_open is { } open)
        {
            open.Close();
            return;
        }
        _open = new QuickSettingsPanel();
        ShellPanels.QuickSettingsOpen = true;
        _open.Show();
        _open.Activate();
    }

    public static void CloseNow() => _open?.Close();

    private QuickSettingsPanel()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Title = Loc.Get("QsTitle");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") }); // buttons, boxes and sliders in the theme's colors, not Windows' light ones
        Width = 380;
        SizeToContent = SizeToContent.Height;

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = Loc.Get("QsTitle"), FontSize = Theme.Scaled(16), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        AddVolume(stack);
        var brightness = Section(stack, Loc.Get("QsBrightness"));
        var wifi = Section(stack, Loc.Get("QsWiFi"));
        var battery = new TextBlock { Opacity = 0.75, Margin = new Thickness(0, 4, 0, 8), Visibility = Visibility.Collapsed };
        stack.Children.Add(battery);
        AddButtons(stack);

        var panel = new Border { Padding = new Thickness(16), BorderThickness = new Thickness(1), Child = stack, Margin = new Thickness(8) };
        panel.SetResourceReference(Border.BackgroundProperty, "Huma.DialogBackground");
        panel.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        panel.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        panel.SetResourceReference(TextElement.ForegroundProperty, "Huma.MenuForeground");
        Content = panel;

        ShowBattery(battery);
        // Brightness and Wi-Fi talk to hardware: read off the UI thread, shown when they answer.
        brightness.Visibility = wifi.Visibility = Visibility.Collapsed;
        Task.Run(Brightness.Get).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (t.IsCompletedSuccessfully && t.Result is { } level) FillBrightness(brightness, level); }));
        Task.Run(() => WiFi.Present() ? WiFi.Networks() : null).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (t.IsCompletedSuccessfully && t.Result is { } networks) FillWiFi(wifi, networks); }));
        _brightnessLater.Tick += (_, _) =>
        {
            _brightnessLater.Stop();
            var wanted = _brightnessWanted;
            Task.Run(() => Brightness.Set(wanted));
        };

        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => Close();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => { if (_open == this) { _open = null; ShellPanels.QuickSettingsOpen = false; } };
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth;
        Top = area.Bottom - ActualHeight;
    }

    private static StackPanel Section(StackPanel parent, string heading)
    {
        var section = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        section.Children.Add(new TextBlock { Text = heading, Opacity = 0.75, FontSize = Theme.Scaled(12), Margin = new Thickness(0, 0, 0, 4) });
        parent.Children.Add(section);
        return section;
    }

    private void AddVolume(StackPanel stack)
    {
        if (Audio.Master() is not { } master) return;
        var section = Section(stack, Loc.Get("QsVolume"));
        var mute = new ToggleButton { Content = Glyph(master.Muted ? "" : ""), IsChecked = master.Muted, Width = 34, Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), ToolTip = Loc.Get("QsMute") };
        System.Windows.Automation.AutomationProperties.SetName(mute, Loc.Get("QsMute"));
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(master.Level * 100), VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true, SmallChange = 2, LargeChange = 10 };
        System.Windows.Automation.AutomationProperties.SetName(slider, Loc.Get("QsVolume"));
        var number = new TextBlock { Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = ((int)slider.Value).ToString(Loc.Culture) };
        slider.ValueChanged += (_, e) =>
        {
            Audio.SetLevel((float)(e.NewValue / 100));
            number.Text = ((int)e.NewValue).ToString(Loc.Culture);
        };
        mute.Click += (_, _) =>
        {
            Audio.SetMuted(mute.IsChecked == true);
            mute.Content = Glyph(mute.IsChecked == true ? "" : "");
        };
        var row = new DockPanel();
        DockPanel.SetDock(mute, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(mute);
        row.Children.Add(number);
        row.Children.Add(slider);
        section.Children.Add(row);

        var devices = Audio.Devices();
        if (devices.Count > 1)
        {
            var pick = new ComboBox { Margin = new Thickness(0, 6, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(pick, Loc.Get("QsOutput"));
            foreach (var device in devices) pick.Items.Add(device.Name);
            pick.SelectedIndex = devices.ToList().FindIndex(d => d.IsDefault);
            pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0) Audio.SetDefault(devices[pick.SelectedIndex].Id); };
            section.Children.Add(pick);
        }
    }

    private void FillBrightness(StackPanel section, int level)
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = level, IsMoveToPointEnabled = true, SmallChange = 5, LargeChange = 10 };
        System.Windows.Automation.AutomationProperties.SetName(slider, Loc.Get("QsBrightness"));
        var number = new TextBlock { Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = level.ToString(Loc.Culture) };
        slider.ValueChanged += (_, e) =>
        {
            number.Text = ((int)e.NewValue).ToString(Loc.Culture);
            _brightnessWanted = (int)e.NewValue;
            _brightnessLater.Stop();
            _brightnessLater.Start(); // one call a moment after the slider stops (screens are slow to answer)
        };
        var row = new DockPanel();
        var icon = Glyph("");
        icon.Margin = new Thickness(8, 0, 16, 0);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(number);
        row.Children.Add(slider);
        section.Children.Add(row);
        section.Visibility = Visibility.Visible;
    }

    private void FillWiFi(StackPanel section, List<WiFiNetwork> networks)
    {
        section.Visibility = Visibility.Visible;
        if (networks.Count == 0)
        {
            var hidden = WiFi.LastError == 5;
            section.Children.Add(new TextBlock { Text = Loc.Get(hidden ? "QsWiFiLocation" : "QsNoNetworks"), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
            if (hidden) section.Children.Add(LinkButton(Loc.Get("QsLocationSettings"), () => Launch.Open("ms-settings:privacy-location")));
        }
        foreach (var network in networks.Take(8))
        {
            var bars = network.Signal >= 75 ? "" : network.Signal >= 50 ? "" : network.Signal >= 25 ? "" : "";
            var name = network.Name.Length > 0 ? network.Name : network.Profile;
            var label = new TextBlock { Text = network.Connected ? $"{name}  ·  {Loc.Get("QsConnected")}" : name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var icon = Glyph(bars);
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            if (network.Connected || network.Saved)
            {
                var act = new Button { Content = Loc.Get(network.Connected ? "QsDisconnect" : "QsConnect"), Padding = new Thickness(8, 2, 8, 2) };
                act.Click += (_, _) =>
                {
                    act.IsEnabled = false;
                    var connected = network.Connected;
                    Task.Run(() => connected ? WiFi.Disconnect() : WiFi.Connect(network.Profile));
                };
                DockPanel.SetDock(act, Dock.Right);
                row.Children.Add(act);
            }
            row.Children.Add(label);
            section.Children.Add(row);
        }
        section.Children.Add(LinkButton(Loc.Get("QsWiFiSettings"), () => Launch.Open("ms-settings:network-wifi")));
    }

    private static void ShowBattery(TextBlock line)
    {
        if (!GetSystemPowerStatus(out var power) || power.BatteryFlag == 128 /* no battery */ || power.BatteryLifePercent > 100) return;
        line.Text = Loc.Format(power.ACLineStatus == 1 ? "QsCharging" : "QsBattery", power.BatteryLifePercent);
        line.Visibility = Visibility.Visible;
    }

    private void AddButtons(StackPanel stack)
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 4, 0, 0) };
        void Tile(string glyph, string key, Action run)
        {
            var content = new StackPanel { Children = { Glyph(glyph), new TextBlock { Text = Loc.Get(key), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Scaled(11), Margin = new Thickness(0, 4, 0, 0) } } };
            var button = new Button { Content = content, Margin = new Thickness(3), Padding = new Thickness(4, 8, 4, 8), MinHeight = 64 };
            System.Windows.Automation.AutomationProperties.SetName(button, Loc.Get(key));
            button.Click += (_, _) =>
            {
                Close();
                run();
            };
            grid.Children.Add(button);
        }
        // A switch: shows whether it's on, stays open when clicked; right-click opens its page in Settings.
        void Toggle(string glyph, string key, Func<bool> isOn, Func<bool, bool> set, string settings)
        {
            var content = new StackPanel { Children = { Glyph(glyph), new TextBlock { Text = Loc.Get(key), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Scaled(11), Margin = new Thickness(0, 4, 0, 0) } } };
            var button = new ToggleButton { Content = content, Margin = new Thickness(3), Padding = new Thickness(4, 8, 4, 8), MinHeight = 64, IsChecked = isOn() };
            System.Windows.Automation.AutomationProperties.SetName(button, Loc.Get(key));
            button.ToolTip = Loc.Get("QsToggleHint");
            button.Click += (_, _) =>
            {
                if (!set(button.IsChecked == true)) button.IsChecked = isOn(); // not switched: show how it is
            };
            button.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                Close();
                Launch.Open(settings);
            };
            grid.Children.Add(button);
        }
        Tile("", "QsBluetooth", () => Launch.Open("ms-settings:bluetooth"));
        Tile("", "QsProject", () => Launch.Open(System.IO.Path.Combine(Environment.SystemDirectory, "DisplaySwitch.exe")));
        if (NightLight.Available) Toggle("", "QsNightLight", () => NightLight.Current == true, on => NightLight.Set(on), "ms-settings:nightlight");
        else Tile("", "QsNightLight", () => Launch.Open("ms-settings:nightlight"));
        Tile("", "QsEnergy", () => Launch.Open("ms-settings:batterysaver"));
        Tile("", "QsAccessibility", () => Launch.Open("ms-settings:easeofaccess"));
        Tile("", "QsSettings", () => Launch.Open("ms-settings:"));
        if (HumaActions.Offers(ShellPanels.NotificationsCommand)) Tile("", "HumaNoteCenter", () => HumaActions.RunCommand(ShellPanels.NotificationsCommand)); // the shell module's, as the shell
        stack.Children.Add(grid);
    }

    private static TextBlock Glyph(string glyph) => new()
    {
        Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private static Button LinkButton(string text, Action run)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        button.Click += (_, _) =>
        {
            CloseNow();
            run();
        };
        return button;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
}
