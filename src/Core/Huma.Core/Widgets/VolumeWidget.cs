using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Huma.Core.Widgets;

/// <summary>
/// The sound's level, as the taskbar's speaker shows it; the wheel over it turns it up or down, the
/// middle button mutes it. A sound lets the new level be heard. Clicked: the volume mixer
/// (<see cref="MixerView"/>): the devices, and each program's level, loudness and device.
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
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            if (Audio.Master() is not { } master) return;
            Audio.SetMuted(!master.Muted);
            Update();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Shown.Add(this);
            else Shown.Remove(this);
        };
    }

    /// <summary>Those on the screens now.</summary>
    private static readonly HashSet<VolumeWidget> Shown = new();

    /// <summary>Opens the mixer at a volume widget, the one on the pointer's screen first; Windows' own page if there's none.</summary>
    public static void OpenMixer()
    {
        var setup = DisplaySetup.Current();
        var here = setup.AtCursor().Device;
        var widget = Shown.Where(w => PresentationSource.FromVisual(w) is not null)
            .OrderByDescending(w => setup.FromRect(WidgetFlyout.ScreenRect(w)).Device == here).FirstOrDefault();
        if (widget is not null) widget.Open();
        else Open(MixerPage);
    }

    internal const string MixerPage = "ms-settings:apps-volume", SoundPage = "ms-settings:sound";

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

    protected override Action? Program => () => Open(SoundPage);

    public override void AddOptions(ItemsControl menu)
    {
        if (Audio.Master() is { } master) menu.Items.Add(Check("WidgetMute", master.Muted, on => { Audio.SetMuted(on); Update(); }));
        var devices = Audio.Devices();
        if (devices.Count > 1)
        {
            menu.Items.Add(Pick("WidgetOutput", devices, d => d.IsDefault, Audio.SetDefault));
            menu.Items.Add(Pick("WidgetCallsOutput", devices, d => d.ForCalls, Audio.SetCalls));
            menu.Items.Add(Check("WidgetEveryDevice", Settings.EveryDevice, on => { Settings.EveryDevice = on; Changed(); }));
        }
        menu.Items.Add(Check("WidgetVolumeSound", !Settings.Silent, on => { Settings.Silent = !on; Changed(); }));
        menu.Items.Add(Entry(Loc.Get("WidgetSoundSettings"), () => Open(SoundPage)));
        menu.Items.Add(Entry(Loc.Get("WidgetMixer"), () => Open(MixerPage)));
    }

    /// <summary>A menu of the devices, the chosen one ticked.</summary>
    private static MenuItem Pick(string key, IReadOnlyList<AudioDevice> devices, Func<AudioDevice, bool> chosen, Action<string> choose)
    {
        var menu = new MenuItem { Header = Loc.Get(key) };
        foreach (var device in devices)
        {
            // Text, not the name itself: a menu takes an underscore in it for a shortcut's mark.
            var item = new MenuItem { Header = new TextBlock { Text = device.Name }, IsChecked = chosen(device) };
            item.Click += (_, _) => choose(device.Id);
            menu.Items.Add(item);
        }
        return menu;
    }

    protected override FrameworkElement Details()
    {
        var view = new MixerView(Settings, Update, Keep);
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        var mixer = Link(Loc.Get("WidgetMixer"), () => Launch.Open(MixerPage));
        mixer.Margin = new Thickness(0, 12, 16, 0);
        links.Children.Add(mixer);
        links.Children.Add(Link(Loc.Get("WidgetSoundSettings"), () => Launch.Open(SoundPage)));

        // As tall as the screen lets it, and scrolled beyond that (many devices and programs).
        var monitor = DisplaySetup.Current().FromRect(WidgetFlyout.ScreenRect(this));
        var panel = new DockPanel { Width = MixerView.Wide };
        DockPanel.SetDock(links, Dock.Bottom);
        panel.Children.Add(links);
        panel.Children.Add(new ScrollViewer
        {
            Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(200, monitor.Work.Height / monitor.Scale - 140), Focusable = false,
        });
        return panel;
    }
}

/// <summary>A level from 0 to 1, dragged or clicked: a track, its filled part in the accent colour, and a knob.</summary>
public sealed class LevelSlider : Grid
{
    private readonly Border _track, _fill, _knob, _loud;
    private double _value, _peak;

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
        _loud = new Border
        {
            Height = 2, CornerRadius = new CornerRadius(1), Background = accent, Opacity = 0.7, Width = 0, Margin = new Thickness(0, 0, 0, 3),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
        };
        Children.Add(_loud);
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

    /// <summary>How loud it is now (0 to 1), a thin line under the track, no longer than the level lets it be.</summary>
    public double Peak
    {
        set
        {
            // Up at once, down little by little, as meters do; in steps that can be seen, so silence draws nothing.
            _peak = Math.Max(Math.Clamp(value, 0, 1), _peak * 0.8);
            if (_peak < 0.005) _peak = 0;
            var width = Math.Round((ActualWidth - _knob.Width / 2) * _peak * _value);
            if (width >= 0 && _loud.Width != width) _loud.Width = width;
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
