using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>
/// The Wi-Fi networks in reach, kept up to date while shown: a saved one connects with a click; any
/// other opens Windows' own list, where its password is typed. In the network widget and the quick
/// settings. Takes no room on a PC without Wi-Fi.
/// </summary>
public sealed class WiFiList : StackPanel
{
    private const int Most = 8;
    private readonly StackPanel _rows = new();
    private readonly Button _search = new() { Content = new TextBlock { Text = "\uE72C", FontFamily = new FontFamily(Widget.IconFont) }, Padding = new Thickness(6, 4, 6, 4) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Action _leave;
    private bool _reading;
    private List<WiFiNetwork>? _shown;
    private bool _shownHidden;
    private string? _connecting;
    private DateTime _connectingUntil;

    /// <param name="leave">Closes the window it's in, when something else opens.</param>
    public WiFiList(Action leave)
    {
        _leave = leave;
        Visibility = Visibility.Collapsed;
        var head = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
        _search.ToolTip = Loc.Get("WiFiSearch");
        System.Windows.Automation.AutomationProperties.SetName(_search, Loc.Get("WiFiSearch"));
        _search.Click += (_, _) => Search();
        DockPanel.SetDock(_search, Dock.Right);
        head.Children.Add(_search);
        head.Children.Add(new TextBlock { Text = Loc.Get("WiFiTitle"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Children.Add(head);
        Children.Add(_rows);
        _timer.Tick += (_, _) => Read(scan: false);
        Loaded += (_, _) =>
        {
            _timer.Start();
            Read(scan: true);
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>
    /// The question being answered, shared by every list: the first time a program asks for the networks,
    /// Windows asks the user whether it may (their names tell where the PC is) and the answer waits for them.
    /// </summary>
    private static Task<(List<WiFiNetwork>? Networks, bool Hidden)>? _asked;
    /// <summary>Refused: not asked again until the user searches.</summary>
    private static bool _refused;

    private static Task<(List<WiFiNetwork>? Networks, bool Hidden)> Ask(bool scan)
    {
        if (_asked is { IsCompleted: false } waiting) return waiting;
        return _asked = Task.Run<(List<WiFiNetwork>?, bool)>(() =>
        {
            if (!WiFi.Present()) return (null, false);
            var networks = WiFi.Networks();
            var hidden = WiFi.LastError == 5;
            if (scan && !hidden) WiFi.Scan(); // what it finds comes in over the next seconds
            return (networks, hidden);
        });
    }

    /// <summary>Asks the adapter to look again.</summary>
    private void Search()
    {
        _refused = false;
        Read(scan: true);
    }

    /// <summary>The hardware answers when it wants, and the user too: asked on another thread, one question at a time.</summary>
    private async void Read(bool scan)
    {
        if (_reading) return;
        if (_refused)
        {
            Show([], true);
            return;
        }
        _reading = true;
        if (scan) _search.IsEnabled = false;
        try
        {
            var asked = Ask(scan);
            if (await Task.WhenAny(asked, Task.Delay(1500)) != asked && _shown is null) ShowWaiting();
            var (networks, hidden) = await asked;
            _refused = hidden;
            Show(networks, hidden);
        }
        catch (Exception ex)
        {
            Log.Error("The Wi-Fi networks couldn't be read", ex);
        }
        finally
        {
            _reading = false;
            _search.IsEnabled = true;
        }
    }

    internal void ShowWaiting()
    {
        Visibility = Visibility.Visible;
        _rows.Children.Clear();
        _rows.Children.Add(Text("WiFiWaiting"));
        _rows.Children.Add(LinkTo("WiFiWindowsList", WiFi.OpenWindowsList));
    }

    private static TextBlock Text(string key) => new() { Text = Loc.Get(key), TextWrapping = TextWrapping.Wrap, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left };

    internal void Show(List<WiFiNetwork>? networks, bool hidden)
    {
        Visibility = networks is null ? Visibility.Collapsed : Visibility.Visible;
        if (networks is null) return;
        var was = _connecting;
        if (_connecting is not null && (DateTime.UtcNow > _connectingUntil || networks.Any(n => n.Connected && NameOf(n) == _connecting))) _connecting = null;
        // Rebuilt only when something changed: a button isn't replaced under the pointer.
        if (_shown is not null && was == _connecting && hidden == _shownHidden && networks.SequenceEqual(_shown, Looks)) return;
        (_shown, _shownHidden) = (networks, hidden);
        Build();
    }

    /// <summary>Two networks look the same here: the signal counts only by its glyph.</summary>
    private static readonly IEqualityComparer<WiFiNetwork> Looks = EqualityComparer<WiFiNetwork>.Create(
        (a, b) => a! with { Signal = 0 } == b! with { Signal = 0 } && WiFi.Glyph(a.Signal) == WiFi.Glyph(b.Signal), n => n.Name.GetHashCode());

    private static string NameOf(WiFiNetwork network) => network.Name.Length > 0 ? network.Name : network.Profile;

    private void Build()
    {
        _rows.Children.Clear();
        var networks = _shown!;
        if (networks.Count == 0)
        {
            _rows.Children.Add(Text(_shownHidden ? "WiFiLocation" : "WiFiNone"));
            if (_shownHidden) _rows.Children.Add(LinkTo("WiFiLocationSettings", () => Launch.Open("ms-settings:privacy-location")));
        }
        foreach (var network in networks.Take(Most)) _rows.Children.Add(Row(network));
        _rows.Children.Add(LinkTo("WiFiWindowsList", WiFi.OpenWindowsList));
    }

    private FrameworkElement Row(WiFiNetwork network)
    {
        var name = NameOf(network);
        var connecting = _connecting == name;
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var icon = new TextBlock
        {
            Text = WiFi.Glyph(network.Signal), FontFamily = new FontFamily(Widget.IconFont), FontSize = Theme.Scaled(16),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var act = new Button
        {
            Content = Loc.Get(network.Connected ? "WiFiDisconnect" : network.Saved ? "WiFiConnect" : "WiFiConnectNew"),
            Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), IsEnabled = _connecting is null,
        };
        System.Windows.Automation.AutomationProperties.SetName(act, $"{act.Content} {name}");
        if (!network.Connected && !network.Saved) act.ToolTip = Loc.Get("WiFiConnectNewTip");
        act.Click += (_, _) => Act(network, name);
        DockPanel.SetDock(act, Dock.Right);
        row.Children.Add(act);
        var state = connecting ? Loc.Get("WiFiConnecting") : network.Connected ? Loc.Get("WiFiConnected") : network.Secured ? null : Loc.Get("WiFiOpen");
        row.Children.Add(new TextBlock
        {
            Text = state is null ? name : $"{name}  ·  {state}", ToolTip = name, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = network.Connected ? FontWeights.SemiBold : FontWeights.Normal,
        });
        return row;
    }

    private async void Act(WiFiNetwork network, string name)
    {
        if (!network.Connected && !network.Saved)
        {
            Go(WiFi.OpenWindowsList);
            return;
        }
        if (!network.Connected)
        {
            (_connecting, _connectingUntil) = (name, DateTime.UtcNow.AddSeconds(20));
            Build();
        }
        var done = await Task.Run(() => network.Connected ? WiFi.Disconnect() : WiFi.Connect(network.Profile));
        if (!done && _connecting is not null)
        {
            _connecting = null;
            Build();
        }
        Read(scan: false);
    }

    private void Go(Action open)
    {
        _leave();
        try
        {
            open();
        }
        catch (Exception ex)
        {
            Log.Error("Windows' Wi-Fi settings couldn't be opened", ex);
        }
    }

    private Button LinkTo(string key, Action open)
    {
        var button = new Button { Content = Loc.Get(key), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 3, 8, 3) };
        button.Click += (_, _) => Go(open);
        return button;
    }
}
