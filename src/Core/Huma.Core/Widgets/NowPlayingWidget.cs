using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>
/// What plays now (music, a video, a podcast: whatever an app tells Windows about), with its picture
/// and the buttons to go back, pause and skip (on a dock too, unless turned off); the middle button
/// pauses. Its flyout also has shuffle and repeat, and goes to another point of the piece. Windows is asked every two seconds while a widget
/// shows it, and not at all otherwise.
/// </summary>
internal sealed class NowPlayingWidget : Widget
{
    private const string Music = "", Previous = "", Next = "", Play = "", Pause = "",
        Shuffle = "\uE8B1", RepeatAll = "\uE8EE", RepeatOne = "\uE8ED";

    // Shared by every widget: one question to Windows at a time.
    private static NowPlayingInfo? _latest;
    private static DateTime _askedAt;
    private static bool _asking;
    private static (byte[]? Bytes, BitmapSource? Image) _picture;
    private static readonly Dictionary<string, string> AppNames = new();

    private readonly TextBlock _glyph;
    private readonly TextBlock? _title, _artist;
    private readonly Image? _cover;
    private readonly StackPanel? _buttons;
    private string? _shown;
    private ContentControl? _body;
    private ((Border Track, Border Fill) Bar, TextBlock Time)? _progress;
    private (LevelSlider Slider, TextBlock Time)? _seek;
    private DateTime _seekShownUntil;

    public NowPlayingWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        _glyph = FaceGlyph(Music, look.Size >= 64 ? 0.4 : 0.45);
        if (look.Size >= 64)
        {
            _cover = new Image { Width = look.Size * 0.9, Height = look.Size * 0.9, Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
            var coverFrame = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _cover, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            coverFrame.Clip = new RectangleGeometry(new Rect(0, 0, _cover.Width, _cover.Height), 6, 6);
            _glyph.Margin = new Thickness(4, 0, 12, 0);
            _title = FaceText(bold: true);
            _artist = FaceText();
            foreach (var t in new[] { _title, _artist })
            {
                t.FontSize = Math.Round(FaceFont * (t == _title ? 0.6 : 0.5));
                t.HorizontalAlignment = HorizontalAlignment.Left;
                t.TextAlignment = TextAlignment.Left;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.MaxWidth = look.Size * 2.2;
            }
            _artist.Opacity = 0.75;
            _buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-4, 4, 0, 0) };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist, _buttons } };
            SetFace(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6), Children = { coverFrame, _glyph, words } });
        }
        else if (look.Horizontal)
        {
            _title = FaceText();
            _title.FontSize = Math.Round(FaceFont * 0.85);
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            _title.Width = look.Size * 3.5; // the same whatever plays: the dock doesn't change length with every piece
            _title.TextAlignment = TextAlignment.Left;
            _title.Margin = new Thickness(6, 0, 0, 0);
            _title.VerticalAlignment = VerticalAlignment.Center;
            var face = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0), Children = { _glyph, _title } };
            if (!settings.NoButtons)
            {
                _buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, -4, 0), VerticalAlignment = VerticalAlignment.Center };
                face.Children.Add(_buttons);
            }
            SetFace(face);
        }
        else if (!settings.NoButtons)
        {
            _buttons = new StackPanel { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            SetFace(new StackPanel { Children = { _glyph, _buttons } });
        }
        else SetFace(_glyph);
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            if (_latest is { CanToggle: true } info) Command(MediaCommand.PlayPause, info.App);
        };
    }

    /// <summary>On a dock (not on the desktop, where there's room for the picture).</summary>
    private bool Small => Look.Size < 64;

    public override void AddOptions(ItemsControl menu)
    {
        if (Small) menu.Items.Add(Check("WidgetButtons", !Settings.NoButtons, on => { Settings.NoButtons = !on; Changed(); }));
    }

    /// <summary>Tells the app shown (even if another one has just started playing), and shows what came of it once it has answered.</summary>
    private async void Command(MediaCommand command, string app, long value = 0)
    {
        await MediaSessions.SendAsync(command, app, value);
        foreach (var wait in new[] { 250, 750 }) // some answer at once, some take their time
        {
            await Task.Delay(wait);
            _askedAt = default;
            await Ask();
            Update();
        }
    }

    protected override void Update()
    {
        _ = Ask();
        var info = _latest;
        var look = Signature(info);
        if (look != _shown)
        {
            _shown = look;
            Show(info);
            if (_body is { IsLoaded: true }) _body.Content = Body(info);
        }
        if (_seek is { } s && info is { Length.Ticks: > 0 } && !s.Slider.Dragging && DateTime.UtcNow >= _seekShownUntil)
        {
            var now = info.PositionNow(DateTime.UtcNow);
            s.Slider.Value = now.TotalSeconds / info.Length.TotalSeconds;
            s.Time.Text = Where(now, info.Length);
        }
        if (_progress is { } p && info is { Length.Ticks: > 0 })
        {
            var now = info.PositionNow(DateTime.UtcNow);
            Fill(p.Bar, now.TotalSeconds / info.Length.TotalSeconds);
            p.Time.Text = Where(now, info.Length);
        }
    }

    /// <summary>What the face and the flyout show, to redo them only when it changes (not every two seconds).</summary>
    private static string Signature(NowPlayingInfo? i) =>
        i is null ? "" : $"{i.Key}\n{i.Status}{i.CanPrevious}{i.CanNext}{i.CanToggle}{i.CanSeek}{i.Shuffle}{i.Repeat}{i.Album}{i.Art?.Length}{(i.Length.Ticks > 0)}{AppNames.GetValueOrDefault(i.App)}";

    private static string Where(TimeSpan now, TimeSpan length) => TimerState.Format(now) + " / " + TimerState.Format(length);

    private static async Task Ask()
    {
        if (_asking || DateTime.UtcNow - _askedAt < TimeSpan.FromSeconds(2)) return;
        _asking = true;
        _askedAt = DateTime.UtcNow;
        try
        {
            var info = await MediaSessions.ReadAsync();
            if (info is { App.Length: > 0 } && !AppNames.ContainsKey(info.App)) LookUpName(info.App);
            _latest = info;
        }
        finally
        {
            _asking = false;
        }
    }

    private static async void LookUpName(string app)
    {
        AppNames[app] = Fallback(app); // asked once
        if (await InstalledApps.NameAsync(app) is { Length: > 0 } name) AppNames[app] = name;
    }

    /// <summary>"Spotify.exe" → "Spotify", "Publisher.App_hash!App" → "App": until the Apps folder says better.</summary>
    internal static string Fallback(string app)
    {
        var name = app.Contains('!') ? app[(app.LastIndexOf('!') + 1)..] : app;
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Contains('\\') ? Path.GetFileName(name) : name;
    }

    private static string AppName(NowPlayingInfo info) => AppNames.TryGetValue(info.App, out var name) ? name : Fallback(info.App);

    private static BitmapSource? Picture(byte[]? bytes)
    {
        if (bytes is null) return null;
        if (ReferenceEquals(bytes, _picture.Bytes)) return _picture.Image;
        BitmapSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 192;
            bitmap.StreamSource = new MemoryStream(bytes);
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            // Not a picture WPF reads: none shown.
        }
        _picture = (bytes, image);
        return image;
    }

    private void Show(NowPlayingInfo? info)
    {
        _glyph.Opacity = info is null ? 0.5 : 1;
        ToolTip = info is null ? Loc.Get("WidgetNothingPlaying")
            : string.Join("\n", new[] { info.Title, info.Artist, AppName(info) }.Where(t => t.Length > 0));
        if (_title is not null)
        {
            _title.Text = info is null ? (_artist is null ? "" : Loc.Get("WidgetNothingPlaying")) : info.Title.Length > 0 ? info.Title : AppName(info);
            _title.Visibility = _title.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_artist is not null) _artist.Text = info?.Artist ?? "";
        if (_cover is not null)
        {
            _cover.Source = Picture(info?.Art);
            _cover.Visibility = _cover.Source is null ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)_cover.Parent).Visibility = _cover.Visibility;
            _glyph.Visibility = _cover.Source is null ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_buttons is not null)
        {
            _buttons.Children.Clear();
            _buttons.Visibility = info is null ? Visibility.Collapsed : Visibility.Visible;
            if (info is not null && Small) AddButtons(_buttons, info, Math.Round(Look.Size * 0.42), Look.Text, Look.Hover);
            else if (info is not null) AddButtons(_buttons, info, Math.Round(FaceFont * 0.6), Look.Text);
        }
    }

    private void AddButtons(Panel row, NowPlayingInfo info, double size, Brush? text, Brush? hover = null)
    {
        var app = info.App;
        row.Children.Add(Button(app, Previous, "WidgetPrevious", MediaCommand.Previous, info.CanPrevious, size, text, hover));
        row.Children.Add(info.IsPlaying
            ? Button(app, Pause, "WidgetPause", MediaCommand.PlayPause, info.CanToggle, size, text, hover)
            : Button(app, Play, "WidgetPlay", MediaCommand.PlayPause, info.CanToggle, size, text, hover));
        row.Children.Add(Button(app, Next, "WidgetNext", MediaCommand.Next, info.CanNext, size, text, hover));
    }

    private Border Button(string app, string glyph, string tip, MediaCommand command, bool enabled, double size, Brush? text, Brush? hover = null, long value = 0)
    {
        var mark = new TextBlock { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (text is not null) mark.Foreground = text;
        var button = Rounded(new Border
        {
            Width = size * 2, Height = size * 2, Background = Brushes.Transparent, Child = mark, ToolTip = Loc.Get(tip),
            Opacity = enabled ? 1 : 0.35, Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
        });
        button.MouseEnter += (_, _) =>
        {
            if (!enabled) return;
            if (hover is not null) button.Background = hover;
            else button.SetResourceReference(Border.BackgroundProperty, "Huma.MenuHighlight");
        };
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true; // the button, not the widget (no flyout)
            if (enabled) Command(command, app, value);
        };
        return button;
    }

    protected override Action? Program => _latest is { App.Length: > 0 } info ? () => Open(InstalledApps.AppsFolder + "\\" + info.App) : null;

    protected override FrameworkElement Details()
    {
        _body = new ContentControl { Content = Body(_latest), Width = 320 };
        return _body;
    }

    private FrameworkElement Body(NowPlayingInfo? info)
    {
        _progress = null;
        _seek = null;
        var panel = new StackPanel();
        panel.Children.Add(Line(info is null ? Loc.Get("WidgetNowPlaying") : AppName(info), 0.7));
        if (info is null)
        {
            panel.Children.Add(Line(Loc.Get("WidgetNothingPlaying"), 0.8));
            return panel;
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = info.Title, FontSize = Theme.FontSize + 2, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = (Theme.FontSize + 2) * 2.8, TextTrimming = TextTrimming.CharacterEllipsis };
        words.Children.Add(title);
        if (info.Artist.Length > 0) words.Children.Add(Line(info.Artist, 0.85));
        if (info.Album.Length > 0) words.Children.Add(Line(info.Album, 0.6));
        foreach (var t in words.Children.OfType<TextBlock>()) t.TextTrimming = TextTrimming.CharacterEllipsis;
        var top = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (Picture(info.Art) is { } picture)
        {
            var cover = new Border
            {
                Width = 96, Height = 96, Margin = new Thickness(0, 0, 12, 0), CornerRadius = new CornerRadius(6),
                Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill },
            };
            DockPanel.SetDock(cover, Dock.Left);
            top.Children.Add(cover);
        }
        top.Children.Add(words);
        panel.Children.Add(top);
        if (info.Length.Ticks > 0 && info.CanSeek) panel.Children.Add(Seeker(info));
        else if (info.Length.Ticks > 0)
        {
            var bar = Bar(320, 4, Accent, FlyoutTrack);
            bar.Track.Margin = new Thickness(0, 12, 0, 2);
            var time = Line("", 0.6);
            panel.Children.Add(bar.Track);
            panel.Children.Add(time);
            _progress = (bar, time);
            var now = info.PositionNow(DateTime.UtcNow);
            Fill(bar, now.TotalSeconds / info.Length.TotalSeconds);
            time.Text = Where(now, info.Length);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        if (info.Shuffle is { } shuffle)
            buttons.Children.Add(Lit(Button(info.App, Shuffle, shuffle ? "WidgetShuffleOn" : "WidgetShuffleOff", MediaCommand.Shuffle, true, 16, null, value: shuffle ? 0 : 1), shuffle));
        AddButtons(buttons, info, 18, null);
        if (info.Repeat is { } repeat)
            buttons.Children.Add(Lit(Button(info.App, repeat == MediaRepeat.One ? RepeatOne : RepeatAll,
                repeat switch { MediaRepeat.All => "WidgetRepeatAll", MediaRepeat.One => "WidgetRepeatOne", _ => "WidgetRepeatOff" },
                MediaCommand.Repeat, true, 16, null, value: (long)NowPlayingInfo.After(repeat)), repeat != MediaRepeat.None));
        foreach (FrameworkElement button in buttons.Children) button.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(buttons);
        if (info.App.Length > 0)
        {
            var app = info.App;
            panel.Children.Add(Link(Loc.Format("WidgetOpenApp", AppName(info)), () => Launch.Open(InstalledApps.AppsFolder + "\\" + app)));
        }
        return panel;
    }

    /// <summary>A button that's on: its mark in the accent colour.</summary>
    private static Border Lit(Border button, bool on)
    {
        if (on) ((TextBlock)button.Child).Foreground = Accent;
        return button;
    }

    /// <summary>Where the piece is, dragged or clicked to another point of it: the app is told once it's let go.</summary>
    private FrameworkElement Seeker(NowPlayingInfo info)
    {
        var start = info.PositionNow(DateTime.UtcNow);
        var slider = new LevelSlider { Margin = new Thickness(0, 6, 0, 0), Value = start.TotalSeconds / info.Length.TotalSeconds };
        var time = Line(Where(start, info.Length), 0.6);
        TimeSpan At() => TimeSpan.FromSeconds(info.Length.TotalSeconds * slider.Value);
        void Go()
        {
            _seekShownUntil = DateTime.UtcNow.AddSeconds(1); // where it was left, until the app says it's there
            Command(MediaCommand.Seek, info.App, At().Ticks);
        }
        slider.ValueChanged += _ =>
        {
            time.Text = Where(At(), info.Length);
            if (!slider.Dragging) Go(); // the wheel
        };
        slider.LetGo += Go;
        _seek = (slider, time);
        return new StackPanel { Children = { slider, time } };
    }
}
