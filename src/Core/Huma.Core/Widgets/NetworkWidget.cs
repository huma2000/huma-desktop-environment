using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;

namespace Huma.Core.Widgets;

/// <summary>The connection, as the taskbar's icon shows it (and the speeds, if chosen); the Wi-Fi networks in reach and each adapter's use when clicked.</summary>
internal sealed class NetworkWidget : Widget
{
    private readonly TextBlock _glyph, _down, _up, _warning;
    private StackPanel? _speeds;

    public NetworkWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _glyph = FaceGlyph(WiredGlyph);
        _warning = FaceGlyph("!", 0.3);
        _warning.FontFamily = Theme.Font;
        _warning.FontWeight = FontWeights.Bold;
        _warning.HorizontalAlignment = HorizontalAlignment.Right;
        _warning.VerticalAlignment = VerticalAlignment.Bottom;
        var icon = new Grid { Width = Math.Round(look.Size * 0.6), Children = { _glyph, _warning } };
        _down = FaceText();
        _up = FaceText();
        _down.FontSize = _up.FontSize = Math.Max(8, FaceFont - 2);
        _down.HorizontalAlignment = _up.HorizontalAlignment = HorizontalAlignment.Left;
        var face = new StackPanel { Orientation = look.Horizontal ? Orientation.Horizontal : Orientation.Vertical };
        face.Children.Add(icon);
        if (settings.Speeds)
        {
            var speeds = _speeds = new StackPanel { Margin = look.Horizontal ? new Thickness(4, 0, 2, 0) : new Thickness(0, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            speeds.Children.Add(_down);
            speeds.Children.Add(_up);
            face.Children.Add(speeds);
        }
        SetFace(face);
    }

    private const string WirelessGlyph = "\uE701", WiredGlyph = "\uE839";

    protected override void Update()
    {
        var network = SystemReadings.Network();
        _glyph.Text = network.Wireless ? WirelessGlyph : WiredGlyph;
        _glyph.Opacity = network.Connected ? 1 : 0.4;
        _warning.Visibility = network.Connected && !network.Internet ? Visibility.Visible : Visibility.Collapsed;
        var main = network.Main;
        _down.Text = "↓ " + SystemReadings.Speed(main?.ReceivedPerSecond ?? 0);
        _up.Text = "↑ " + SystemReadings.Speed(main?.SentPerSecond ?? 0);
        ToolTip = main is null ? Status(network) : $"{main.Name}\n{Status(network)}\n{_down.Text}   {_up.Text}";
        if (_speeds is { } speeds)
        {
            // As wide as the widest speed so far: the face (and the dock around it) doesn't change size
            // every second as the numbers do.
            speeds.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            speeds.MinWidth = Math.Max(speeds.MinWidth, Math.Ceiling(speeds.DesiredSize.Width - speeds.Margin.Left - speeds.Margin.Right));
        }
    }

    private static string Status(NetworkReading network) =>
        Loc.Get(!network.Connected ? "WidgetNoNetwork" : network.Internet ? "WidgetInternet" : "WidgetNoInternet");

    protected override Action? Program => () => Open("ms-settings:network-status");

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetSpeeds", Settings.Speeds, on => { Settings.Speeds = on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetNetworkSettings"), () => Open("ms-settings:network-status")));
    }

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = 300 };
        var status = Line();
        status.FontWeight = FontWeights.SemiBold;
        var adapters = new StackPanel();
        panel.Children.Add(status);
        panel.Children.Add(new WiFiList(WidgetFlyout.CloseNow));
        panel.Children.Add(adapters);
        panel.Children.Add(Link(Loc.Get("WidgetNetworkSettings"), () => Launch.Open("ms-settings:network-status")));
        WidgetTicker.Follow(panel, () =>
        {
            var network = SystemReadings.Network();
            status.Text = Status(network);
            adapters.Children.Clear();
            foreach (var a in network.Adapters)
            {
                adapters.Children.Add(Heading($"{a.Name} ({Kind(a.Type)})"));
                adapters.Children.Add(Line(a.Description, 0.7));
                adapters.Children.Add(Line($"↓ {SystemReadings.Speed(a.ReceivedPerSecond)}    ↑ {SystemReadings.Speed(a.SentPerSecond)}"));
                if (a.Address is { } address) adapters.Children.Add(Line(Loc.Format("WidgetAddress", address), 0.8));
                if (SystemReadings.LinkSpeed(a.SpeedBitsPerSecond) is { Length: > 0 } speed) adapters.Children.Add(Line(Loc.Format("WidgetLinkSpeed", speed), 0.8));
                adapters.Children.Add(Line(Loc.Format("WidgetTotals", SystemReadings.Size(a.Received), SystemReadings.Size(a.Sent)), 0.8));
            }
        });
        return panel;
    }

    private static string Kind(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "Ethernet",
        NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => Loc.Get("WidgetMobile"),
        _ => type.ToString(),
    };
}

/// <summary>The battery's charge, as on the taskbar; whether it's charging and how long it lasts when clicked.</summary>
internal sealed class BatteryWidget : Widget
{
    private readonly TextBlock _glyph, _percent;

    public BatteryWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _glyph = FaceGlyph(Glyph(new BatteryReading(false, 0, true, false, null, false)));
        _percent = FaceText();
        var face = new StackPanel { Orientation = look.Horizontal ? Orientation.Horizontal : Orientation.Vertical };
        face.Children.Add(_glyph);
        _percent.Margin = look.Horizontal ? new Thickness(4, 0, 2, 0) : new Thickness(0, 2, 0, 0);
        _percent.VerticalAlignment = VerticalAlignment.Center;
        face.Children.Add(_percent);
        SetFace(face);
    }

    protected override void Update()
    {
        var battery = SystemReadings.Battery();
        _glyph.Text = Glyph(battery);
        _percent.Text = battery.Present ? battery.Percent + "%" : "";
        _percent.Visibility = battery.Present ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = Describe(battery);
    }

    /// <summary>The taskbar's battery glyphs: ten steps, charging or in battery saver.</summary>
    internal static string Glyph(BatteryReading b)
    {
        if (!b.Present) return "\uE83E"; // plugged in, no battery
        var step = Math.Clamp(b.Percent / 10, 0, 10);
        int code = b.Charging
            ? step <= 8 ? 0xE85A + step : step == 9 ? 0xE83E : 0xEA93
            : b.Saver
                ? step <= 8 ? 0xE863 + step : step == 9 ? 0xEA94 : 0xEA95
                : step <= 9 ? 0xE850 + step : 0xE83F;
        return char.ConvertFromUtf32(code);
    }

    private static string Describe(BatteryReading b)
    {
        if (!b.Present) return Loc.Get("WidgetNoBattery");
        var lines = new List<string>
        {
            $"{b.Percent}% – " + Loc.Get(b.Charging ? "WidgetBatteryCharging" : b.PluggedIn ? "WidgetBatteryPlugged" : "WidgetBatteryOnBattery"),
        };
        if (!b.PluggedIn && b.Remaining is { } left) lines.Add(Loc.Format("WidgetBatteryLeft", $"{(int)left.TotalHours}:{left.Minutes:00}"));
        if (b.Saver) lines.Add(Loc.Get("WidgetBatterySaver"));
        return string.Join("\n", lines);
    }

    protected override Action? Program => () => Open("ms-settings:batterysaver");

    public override void AddOptions(ItemsControl menu) =>
        menu.Items.Add(Entry(Loc.Get("WidgetPowerSettings"), () => Open("ms-settings:batterysaver")));

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = 260 };
        var value = Big();
        var bar = Bar(260, 6, Accent, FlyoutTrack);
        bar.Track.Margin = new Thickness(0, 4, 0, 6);
        var text = Line();
        panel.Children.Add(Line(Loc.Get("WidgetBattery"), 0.7));
        panel.Children.Add(value);
        panel.Children.Add(bar.Track);
        panel.Children.Add(text);
        panel.Children.Add(Link(Loc.Get("WidgetPowerSettings"), () => Launch.Open("ms-settings:batterysaver")));
        WidgetTicker.Follow(panel, () =>
        {
            var battery = SystemReadings.Battery();
            value.Text = battery.Present ? battery.Percent + "%" : "–";
            Fill(bar, battery.Percent / 100.0);
            bar.Track.Visibility = battery.Present ? Visibility.Visible : Visibility.Collapsed;
            text.Text = Describe(battery);
        });
        return panel;
    }
}
