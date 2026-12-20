using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>
/// The sound's level, as the taskbar's speaker shows it; the wheel over it turns it up or down.
/// A sound lets the new level be heard. Clicked: the device sound goes to, its level, and each program's level (the volume mixer).
/// </summary>
internal sealed class VolumeWidget : Widget
{
    private readonly TextBlock _glyph;

    public VolumeWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _glyph = FaceGlyph(Glyph(0.5f, false));
        SetFace(new Grid { Width = Math.Round(look.Size * 0.7), Children = { _glyph } });
        MouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (Audio.Master() is not { } master) return;
            Audio.SetLevel(master.Level + Math.Sign(e.Delta) * 0.02f); // 2 a notch, as the taskbar's
            Update();
            if (!Settings.Silent) VolumeSound.Soon();
        };
    }

    /// <summary>The taskbar's speaker: muted, or with as many waves as the level.</summary>
    internal static string Glyph(float level, bool muted) =>
        muted ? "\uE74F" : level <= 0 ? "\uE992" : level < 0.34 ? "\uE993" : level < 0.67 ? "\uE994" : "\uE995";

    protected override void Update()
    {
        if (Audio.Master() is not { } master)
        {
            _glyph.Text = Glyph(0, true);
            _glyph.Opacity = 0.4;
            ToolTip = Loc.Get("WidgetNoSound");
            return;
        }
        _glyph.Opacity = 1;
        _glyph.Text = Glyph(master.Level, master.Muted);
        ToolTip = $"{master.Name}: {(master.Muted ? Loc.Get("WidgetMuted") : Percent(master.Level))}";
    }

    private static string Percent(float level) => Math.Round(level * 100) + "%";

    protected override Action? Program => () => Open("ms-settings:sound");

    public override void AddOptions(ItemsControl menu)
    {
        menu.Items.Add(Check("WidgetVolumeSound", !Settings.Silent, on => { Settings.Silent = !on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetSoundSettings"), () => Open("ms-settings:sound")));
        menu.Items.Add(Entry(Loc.Get("WidgetMixer"), () => Open("ms-settings:apps-volume")));
    }

    // ------------------------------------------------------------ the flyout

    protected override FrameworkElement Details()
    {
        var panel = new StackPanel { Width = 320 };
        var devices = new StackPanel();
        var master = new LevelRow(true);
        var apps = new StackPanel();
        panel.Children.Add(Line(Loc.Get("WidgetVolume"), 0.7));
        panel.Children.Add(master);
        panel.Children.Add(Heading(Loc.Get("WidgetOutput")));
        panel.Children.Add(devices);
        panel.Children.Add(Heading(Loc.Get("WidgetApps")));
        panel.Children.Add(apps);
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        var mixer = Link(Loc.Get("WidgetMixer"), () => Launch.Open("ms-settings:apps-volume"));
        mixer.Margin = new Thickness(0, 12, 16, 0);
        links.Children.Add(mixer);
        links.Children.Add(Link(Loc.Get("WidgetSoundSettings"), () => Launch.Open("ms-settings:sound")));
        panel.Children.Add(links);

        master.LevelChanged += level => { Audio.SetLevel(level); Update(); };
        master.Settled += now =>
        {
            if (Settings.Silent) return;
            if (now) VolumeSound.Now();
            else VolumeSound.Soon();
        };
        master.MuteClicked += muted => { Audio.SetMuted(muted); Update(); };
        string? devicesKey = null, appsKey = null;
        var rows = new Dictionary<string, LevelRow>();
        WidgetTicker.Follow(panel, () =>
        {
            if (Audio.Master() is { } m) master.Show(m.Name, m.Level, m.Muted);
            var list = Audio.Devices();
            var key = string.Join("|", list.Select(d => d.Id + d.IsDefault));
            if (key != devicesKey)
            {
                devicesKey = key;
                devices.Children.Clear();
                foreach (var device in list) devices.Children.Add(DeviceRow(device));
            }
            var playing = Audio.Apps();
            key = string.Join("|", playing.Select(a => a.Key));
            if (key != appsKey)
            {
                appsKey = key;
                apps.Children.Clear();
                rows.Clear();
                foreach (var app in playing)
                {
                    var row = new LevelRow(false);
                    var id = app.Key;
                    row.LevelChanged += level => Audio.SetAppLevel(id, level);
                    row.MuteClicked += muted => Audio.SetAppMuted(id, muted);
                    rows[id] = row;
                    apps.Children.Add(row);
                }
                if (playing.Count == 0) apps.Children.Add(Line(Loc.Get("WidgetNoApps"), 0.6));
            }
            foreach (var app in playing) rows[app.Key].Show(app.Name, app.Level, app.Muted);
        });
        return panel;
    }

    private static FrameworkElement DeviceRow(AudioDevice device)
    {
        var row = Widget.Rounded(new Border { Padding = new Thickness(6, 4, 6, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand });
        var check = new TextBlock
        {
            Text = device.IsDefault ? "\uE73E" : "", FontFamily = new FontFamily(IconFont), Width = 20, VerticalAlignment = VerticalAlignment.Center, Foreground = Accent,
        };
        row.Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { check, new TextBlock { Text = device.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 270 } },
        };
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!device.IsDefault) Audio.SetDefault(device.Id);
        };
        return row;
    }

    /// <summary>A name over a mute button, a slider and the level: the device's or a program's.</summary>
    private sealed class LevelRow : StackPanel
    {
        private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 2) };
        private readonly TextBlock _mute = new() { FontFamily = new FontFamily(IconFont), FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _value = new() { Width = 38, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        private readonly LevelSlider _slider = new() { Width = 220, Margin = new Thickness(8, 0, 4, 0) };
        private bool _muted;

        public event Action<float>? LevelChanged;
        public event Action<bool>? MuteClicked;
        /// <summary>The level's chosen: true once the slider is let go, false at each notch of the wheel.</summary>
        public event Action<bool>? Settled;

        public LevelRow(bool master)
        {
            if (!master) Children.Add(_name);
            var muteButton = Widget.Rounded(new Border { Width = 28, Height = 28, Background = Brushes.Transparent, Child = _mute, Cursor = Cursors.Hand });
            _mute.HorizontalAlignment = HorizontalAlignment.Center;
            muteButton.MouseEnter += (_, _) => muteButton.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
            muteButton.MouseLeave += (_, _) => muteButton.Background = Brushes.Transparent;
            muteButton.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _muted = !_muted;
                _mute.Text = Glyph((float)_slider.Value, _muted);
                MuteClicked?.Invoke(_muted);
            };
            _slider.ValueChanged += level =>
            {
                _value.Text = Percent(level);
                _mute.Text = Glyph(level, _muted && level <= 0);
                LevelChanged?.Invoke(level);
                if (!_slider.Dragging) Settled?.Invoke(false);
            };
            _slider.LetGo += () => Settled?.Invoke(true);
            Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, master ? 4 : 0, 0, 0), Children = { muteButton, _slider, _value } });
        }

        /// <summary>Windows' values now (not while the user drags the slider).</summary>
        public void Show(string name, float level, bool muted)
        {
            _name.Text = name;
            ToolTip = name;
            _muted = muted;
            _mute.Text = Glyph(level, muted);
            if (_slider.Dragging) return;
            _slider.Value = level;
            _value.Text = Percent(level);
        }
    }
}

/// <summary>A level from 0 to 1, dragged or clicked: a track, its filled part in the accent colour, and a knob.</summary>
public sealed class LevelSlider : Grid
{
    private readonly Border _track, _fill, _knob;
    private double _value;

    public event Action<float>? ValueChanged;

    /// <summary>The mouse let go of it.</summary>
    public event Action? LetGo;

    public bool Dragging { get; private set; }

    public LevelSlider()
    {
        Height = 24;
        Background = Brushes.Transparent; // the whole height takes the mouse
        Cursor = Cursors.Hand;
        var track = Widget.Track(0x60);
        track.Freeze();
        var accent = Widget.Accent;
        _track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = track, VerticalAlignment = VerticalAlignment.Center };
        _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = accent, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        _knob = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = accent, BorderThickness = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
        };
        _knob.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBackground");
        Children.Add(_track);
        Children.Add(_fill);
        Children.Add(_knob);
        SizeChanged += (_, _) => Draw();
        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Dragging = CaptureMouse();
            Set(e.GetPosition(this).X);
        };
        MouseMove += (_, e) =>
        {
            if (Dragging) Set(e.GetPosition(this).X);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var held = Dragging;
            Dragging = false;
            ReleaseMouseCapture();
            if (held) LetGo?.Invoke();
        };
        LostMouseCapture += (_, _) => Dragging = false;
        MouseWheel += (_, e) =>
        {
            e.Handled = true;
            Value = _value + Math.Sign(e.Delta) * 0.02;
            ValueChanged?.Invoke((float)_value);
        };
    }

    public double Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, 0, 1);
            Draw();
        }
    }

    private void Set(double x)
    {
        var room = Math.Max(1, ActualWidth - _knob.Width);
        Value = (x - _knob.Width / 2) / room;
        ValueChanged?.Invoke((float)_value);
    }

    private void Draw()
    {
        var room = Math.Max(0, ActualWidth - _knob.Width);
        _knob.Margin = new Thickness(room * _value, 0, 0, 0);
        _fill.Width = room * _value + _knob.Width / 2;
    }
}
