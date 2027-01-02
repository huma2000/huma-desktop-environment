using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>
/// The volume widget's mixer: the level of the device in use, the devices to choose from (for the
/// sound, and apart for calls), and every program's level, mute, loudness and device. Asked to, every
/// device with its own level and programs. It reads Windows once a second while shown, and how loud
/// things are 25 times a second.
/// </summary>
internal sealed class MixerView : StackPanel
{
    public const double Wide = 340;
    private const string PhoneGlyph = "\uE717", SpeakerGlyph = "\uE7F5", AppGlyph = "\uECAA", TickGlyph = "\uE73E";

    private readonly WidgetSettings _settings;
    private readonly Action _changed, _keep;
    private readonly AudioMixer _mixer = new();
    private readonly DispatcherTimer _meters = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Dictionary<(string Device, string? App), LevelRow> _rows = new();
    private IReadOnlyList<MixerDevice> _devices = Array.Empty<MixerDevice>();
    private string? _built;
    private (string Device, string App)? _choosing; // the program whose device is being chosen

    /// <param name="changed">The level or the device changed: the widget's face again.</param>
    /// <param name="keep">The settings changed: they're saved, without building the widget again.</param>
    public MixerView(WidgetSettings settings, Action changed, Action keep)
    {
        _settings = settings;
        _changed = changed;
        _keep = keep;
        _meters.Tick += (_, _) =>
        {
            foreach (var ((device, app), row) in _rows) row.Loudness = _mixer.Peak(device, app);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _meters.Start();
            else
            {
                _meters.Stop();
                _mixer.Dispose();
            }
        };
        WidgetTicker.Follow(this, Refresh);
    }

    private void Refresh()
    {
        if (_rows.Values.Any(r => r.Dragging)) return; // what's being dragged isn't replaced under the pointer
        _devices = _mixer.Read();
        var built = Shape();
        if (built != _built)
        {
            _built = built;
            Build();
        }
        foreach (var device in _devices)
        {
            if (_rows.TryGetValue((device.Device.Id, null), out var row)) row.Show(device.Device.Name, device.Level, device.Muted);
            foreach (var app in device.Apps)
                if (_rows.TryGetValue((device.Device.Id, app.Key), out row)) row.Show(AppName(device, app), app.Level, app.Muted);
        }
    }

    private bool Every => _settings.EveryDevice && _devices.Count > 1;

    /// <summary>A program elsewhere than on the device in use says where, when the devices aren't apart.</summary>
    private string AppName(MixerDevice device, MixerApp app) => Every || device.Device.IsDefault ? app.Name : app.Name + " · " + device.Device.Name;

    private IReadOnlyList<(MixerDevice Device, MixerApp App)> Apps() =>
        Every ? _devices.SelectMany(d => d.Apps.Select(a => (d, a))).ToList() : AudioMixer.Listed(_devices);

    /// <summary>What's shown and where, but levels: when it changes, it's built again.</summary>
    private string Shape() => string.Join("|",
        _devices.Select(d => $"{d.Device}").Concat(Apps().Select(x => x.Device.Device.Id + x.App.Key)).Append($"{Every} {_choosing}"));

    private void Build()
    {
        Children.Clear();
        _rows.Clear();
        Children.Add(Faint(Loc.Get("WidgetVolume")));
        if (_devices.Count == 0)
        {
            Children.Add(Text(Loc.Get("WidgetNoSound")));
            return;
        }
        if (Every)
        {
            foreach (var device in _devices)
            {
                if (device != _devices[0]) Children.Add(new Border { Height = 10 });
                Children.Add(DeviceRow(device.Device));
                Children.Add(DeviceLevel(device));
                foreach (var app in device.Apps) AddApp(device, app);
            }
        }
        else
        {
            if (_devices.FirstOrDefault(d => d.Device.IsDefault) is { } used) Children.Add(DeviceLevel(used));
            Children.Add(Heading(Loc.Get("WidgetOutput")));
            foreach (var device in _devices) Children.Add(DeviceRow(device.Device));
        }
        if (_devices.Count > 1)
        {
            var more = new TextBlock { Text = Loc.Get(Every ? "WidgetOneDevice" : "WidgetEveryDevice"), Cursor = Cursors.Hand, Margin = new Thickness(26, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            more.SetResourceReference(TextBlock.ForegroundProperty, "Huma.Accent");
            more.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _settings.EveryDevice = !_settings.EveryDevice;
                _keep();
                Refresh();
            };
            Children.Add(more);
        }
        if (Every) return;
        Children.Add(Heading(Loc.Get("WidgetApps")));
        var apps = Apps();
        foreach (var (device, app) in apps) AddApp(device, app);
        if (apps.Count == 0) Children.Add(Faint(Loc.Get("WidgetNoApps")));
    }

    // ------------------------------------------------------------ devices

    private LevelRow DeviceLevel(MixerDevice device)
    {
        var id = device.Device.Id;
        var row = new LevelRow(null, null);
        row.LevelChanged += level => { _mixer.SetLevel(id, null, level); _changed(); };
        row.MuteClicked += muted => { _mixer.SetMuted(id, null, muted); _changed(); };
        if (device.Device.IsDefault)
            row.Settled += now =>
            {
                if (_settings.Silent) return;
                if (now) VolumeSound.Now();
                else VolumeSound.Soon();
            };
        _rows[(id, null)] = row;
        return row;
    }

    /// <summary>A device to click for the sound to go to it, and a telephone for calls to.</summary>
    private FrameworkElement DeviceRow(AudioDevice device)
    {
        var row = Hover(new Border { Padding = new Thickness(6, 4, 6, 4) });
        var line = new DockPanel();
        line.Children.Add(Tick(device.IsDefault));
        if (_devices.Count > 1)
        {
            var calls = IconButton(PhoneGlyph, Loc.Get(device.ForCalls ? "WidgetCallsHere" : "WidgetCallsUse"), () =>
            {
                if (!device.ForCalls) Audio.SetCalls(device.Id);
                Refresh();
            });
            if (device.ForCalls) ((TextBlock)calls.Child).Foreground = Widget.Accent;
            else calls.Opacity = 0.45;
            DockPanel.SetDock(calls, Dock.Right);
            line.Children.Add(calls);
        }
        line.Children.Add(new TextBlock
        {
            Text = device.Name, ToolTip = device.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = device.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
        });
        row.Child = line;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (device.IsDefault) return;
            Audio.SetDefault(device.Id);
            Refresh();
            _changed();
        };
        return row;
    }

    // ------------------------------------------------------------ programs

    private void AddApp(MixerDevice device, MixerApp app)
    {
        var id = device.Device.Id;
        var at = (id, app.Key);
        Border? route = null;
        if (_devices.Count > 1 && !app.IsSystem && AudioRouting.Available)
            route = IconButton(SpeakerGlyph, Loc.Format("WidgetAppDevice", app.Name), () =>
            {
                _choosing = _choosing == at ? null : at;
                Refresh();
            });
        var row = new LevelRow(AppIcon(app), route);
        row.LevelChanged += level => _mixer.SetLevel(id, app.Key, level);
        row.MuteClicked += muted => _mixer.SetMuted(id, app.Key, muted);
        _rows[at] = row;
        if (Every) row.Margin = new Thickness(20, row.Margin.Top, 0, 0); // under its device
        Children.Add(row);
        if (route is not null && _choosing == at) Children.Add(Devices(app));
    }

    /// <summary>The devices a program can be sent to, under its line; the first is whichever is in use.</summary>
    private FrameworkElement Devices(MixerApp app)
    {
        var given = app.Processes.Select(AudioRouting.DeviceOf).FirstOrDefault(d => d is not null);
        var list = new StackPanel { Margin = new Thickness(24, 2, 0, 4) };
        list.Children.Add(Choice(Loc.Get("WidgetAppDeviceDefault"), given is null, null));
        foreach (var device in _devices.OrderBy(d => d.Device.Name, StringComparer.CurrentCultureIgnoreCase))
            list.Children.Add(Choice(device.Device.Name, string.Equals(given, device.Device.Id, StringComparison.OrdinalIgnoreCase), device.Device.Id));
        return list;

        Border Choice(string name, bool chosen, string? device)
        {
            var row = Hover(new Border { Padding = new Thickness(6, 3, 6, 3) });
            var line = new DockPanel();
            line.Children.Add(Tick(chosen));
            line.Children.Add(new TextBlock { Text = name, ToolTip = name, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Child = line;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _choosing = null;
                if (!AudioRouting.Send(app.Processes, device)) Launch.Open(VolumeWidget.MixerPage); // refused: Windows' own page can
                Refresh(); // it moves in a moment: the next readings show it there
            };
            return row;
        }
    }

    private FrameworkElement AppIcon(MixerApp app)
    {
        ImageSource? icon = null;
        if (!app.IsSystem)
        {
            try { icon = WindowApps.Icon(IntPtr.Zero, app.AppId, app.Program, 16, VisualTreeHelper.GetDpi(this).DpiScaleX); }
            catch (Exception ex) { Log.Error("A program's icon for the mixer couldn't be read", ex); }
        }
        return icon is null ? Glyph(app.IsSystem ? SpeakerGlyph : AppGlyph, 14) : new Image { Source = icon, Width = 16, Height = 16 };
    }

    // ------------------------------------------------------------ pieces

    private static TextBlock Glyph(string glyph, double size) => new()
    {
        Text = glyph, FontFamily = new FontFamily(Widget.IconFont), FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    private static TextBlock Tick(bool on)
    {
        var tick = Glyph(on ? TickGlyph : "", 14);
        tick.Width = 20;
        tick.Foreground = Widget.Accent;
        return tick;
    }

    private static TextBlock Text(string text) => new() { Text = text, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };

    private static TextBlock Faint(string text)
    {
        var line = Text(text);
        line.SetResourceReference(TextBlock.ForegroundProperty, "Huma.MenuDisabled");
        return line;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = Theme.FontSize + 1, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    /// <summary>Lit up while pointed at.</summary>
    private static Border Hover(Border border)
    {
        Widget.Rounded(border);
        border.Background = Brushes.Transparent;
        border.Cursor = Cursors.Hand;
        border.MouseEnter += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        return border;
    }

    private static Border IconButton(string glyph, string tip, Action click)
    {
        var button = Hover(new Border { Width = 26, Height = 24, Child = Glyph(glyph, 13), ToolTip = tip });
        AutomationProperties.SetName(button, tip);
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        return button;
    }

    /// <summary>A mute button, a slider with how loud it is, and the level; a program's under its icon and name, with the button for its device.</summary>
    private sealed class LevelRow : StackPanel
    {
        private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        private readonly TextBlock _mute = Glyph("", 16);
        private readonly TextBlock _value = new() { Width = 38, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        private readonly LevelSlider _slider = new() { Margin = new Thickness(8, 0, 4, 0) };
        private bool _muted;

        public event Action<float>? LevelChanged;
        public event Action<bool>? MuteClicked;

        /// <summary>The level's chosen: true once the slider is let go, false at each notch of the wheel.</summary>
        public event Action<bool>? Settled;

        public bool Dragging => _slider.Dragging;

        public double Loudness { set => _slider.Peak = _muted ? 0 : value; }

        public LevelRow(FrameworkElement? icon, Border? route)
        {
            Margin = new Thickness(0, 4, 0, 0);
            if (icon is not null)
            {
                var title = new DockPanel { Margin = new Thickness(6, 2, 0, 0) };
                title.Children.Add(icon);
                if (route is not null)
                {
                    DockPanel.SetDock(route, Dock.Right);
                    title.Children.Add(route);
                }
                title.Children.Add(_name);
                Children.Add(title);
            }
            var mute = Hover(new Border { Width = 28, Height = 28, Child = _mute, ToolTip = Loc.Get("WidgetMute") });
            AutomationProperties.SetName(mute, Loc.Get("WidgetMute"));
            mute.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _muted = !_muted;
                _mute.Text = VolumeWidget.Glyph((float)_slider.Value, _muted);
                MuteClicked?.Invoke(_muted);
            };
            _slider.ValueChanged += level =>
            {
                _muted = _muted && level <= 0; // turned up: heard again
                _value.Text = Percent(level);
                _mute.Text = VolumeWidget.Glyph(level, _muted);
                LevelChanged?.Invoke(level);
                if (!_slider.Dragging) Settled?.Invoke(false);
            };
            _slider.LetGo += () => Settled?.Invoke(true);
            var line = new DockPanel();
            DockPanel.SetDock(_value, Dock.Right);
            line.Children.Add(mute);
            line.Children.Add(_value);
            line.Children.Add(_slider);
            Children.Add(line);
        }

        /// <summary>Windows' values now (not while the user drags the slider).</summary>
        public void Show(string name, float level, bool muted)
        {
            _name.Text = name;
            _name.ToolTip = name;
            _muted = muted;
            _mute.Text = VolumeWidget.Glyph(level, muted);
            if (_slider.Dragging) return;
            _slider.Value = level;
            _value.Text = Percent(level);
        }

        private static string Percent(float level) => Math.Round(level * 100) + "%";
    }
}
