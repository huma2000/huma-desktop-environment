using System.IO;
using System.Resources;
using Huma.Core;
using Huma.Core.Native;
using Huma.Core.Widgets;

// "play <file>": a player with every control, which says what it's asked, for three minutes.
// "tell <file>": what plays now is told each command, as the widget does.
// "phone <file.png> <language>": the phone widget's flyout, drawn off the screen with made-up contents.
// "state <file>": the sound now. "route <file>": this process is given a device, which is read back and taken away.
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Loc.AddStrings(new ResourceManager("Huma.Resources.Strings", typeof(Huma.HostSettings).Assembly));
        void Say(string text) => File.AppendAllText(args[1], text + Environment.NewLine);
        try
        {
            if (args[0] == "state") State(Say);
            else if (args[0] == "play") Play(Say);
            else if (args[0] == "tell") Tell(Say);
            else if (args[0] == "phone") Phone(args[1], args[2]);
            else Route(Say);
        }
        catch (Exception ex)
        {
            Say("FAILED " + ex);
        }
    }

    private static void Play(Action<string> say)
    {
        // Through a window, as browsers and players do (a MediaPlayer's own controls never heard of the buttons).
        using var window = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("HUMA probe") { Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000) });
        var smtc = Windows.Media.SystemMediaTransportControlsInterop.GetForWindow(window.Handle);
        var length = TimeSpan.FromMinutes(4);
        void At(TimeSpan where) => smtc.UpdateTimelineProperties(new Windows.Media.SystemMediaTransportControlsTimelineProperties { EndTime = length, MaxSeekTime = length, Position = where });
        smtc.ButtonPressed += (_, e) =>
        {
            say("button " + e.Button);
            if (e.Button == Windows.Media.SystemMediaTransportControlsButton.Pause) smtc.PlaybackStatus = Windows.Media.MediaPlaybackStatus.Paused;
            if (e.Button == Windows.Media.SystemMediaTransportControlsButton.Play) smtc.PlaybackStatus = Windows.Media.MediaPlaybackStatus.Playing;
        };
        smtc.ShuffleEnabledChangeRequested += (_, e) => { say("shuffle " + e.RequestedShuffleEnabled); smtc.ShuffleEnabled = e.RequestedShuffleEnabled; };
        smtc.AutoRepeatModeChangeRequested += (_, e) => { say("repeat " + e.RequestedAutoRepeatMode); smtc.AutoRepeatMode = e.RequestedAutoRepeatMode; };
        smtc.PlaybackPositionChangeRequested += (_, e) => { say("position " + (int)e.RequestedPlaybackPosition.TotalSeconds); At(e.RequestedPlaybackPosition); };
        smtc.IsEnabled = smtc.IsPlayEnabled = smtc.IsPauseEnabled = smtc.IsNextEnabled = smtc.IsPreviousEnabled = true;
        smtc.ShuffleEnabled = false;
        smtc.AutoRepeatMode = Windows.Media.MediaPlaybackAutoRepeatMode.None;
        smtc.DisplayUpdater.Type = Windows.Media.MediaPlaybackType.Music;
        smtc.DisplayUpdater.MusicProperties.Title = "A piece with quite a long name";
        smtc.DisplayUpdater.MusicProperties.Artist = "Someone";
        smtc.DisplayUpdater.Update();
        smtc.PlaybackStatus = Windows.Media.MediaPlaybackStatus.Playing;
        At(TimeSpan.FromSeconds(30));
        say("ready");
        var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        end.Tick += (_, _) => window.Dispatcher.InvokeShutdown();
        end.Start();
        System.Windows.Threading.Dispatcher.Run();
    }

    private static void Phone(string file, string language)
    {
        Loc.SetLanguage(language);
        _ = new System.Windows.Application();
        Theme.Set(new ThemeSpec(), save: false);
        var now = DateTime.Now;
        PhoneItem Item(long id, PhoneItemKind kind, string who, string text) => new(id, kind, who, text, now, "");
        var full = new PhoneReading(true, new PhoneCard("A phone", "Connected", 85, "x", new[] { new PhoneRecent("An app", "1 new notification", "", null), new PhoneRecent("Another", "2 new notifications", "", null) }), 9, new[]
        {
            Item(1, PhoneItemKind.Message, "Someone", "A message long enough to need its two lines, and then to be cut where the second of them ends, as this one"),
            Item(2, PhoneItemKind.Call, "Someone else", "Missed call"),
            Item(3, PhoneItemKind.Notification, "An app", "Something happened"), Item(4, PhoneItemKind.Notification, "Another", "Something else"),
            Item(5, PhoneItemKind.Notification, "A third", "More"), Item(6, PhoneItemKind.Notification, "A fourth", "More"), Item(7, PhoneItemKind.Notification, "A fifth", "More"), Item(8, PhoneItemKind.Notification, "A sixth", "More"),
        });
        var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        row.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") });
        foreach (var (tab, phone, counts) in new[] { (null, full, false), ("WidgetPhoneNotifications", full, false), ("WidgetPhoneRecent", full, false), ("WidgetPhoneCalls", full with { Items = Array.Empty<PhoneItem>() }, false), ((string?)null, full, true) })
        {
            var panel = new System.Windows.Controls.StackPanel { Width = 340 };
            PhoneWidget.Fill(panel, phone, counts, new PhoneWidget.Place { Tab = tab });
            var plate = new System.Windows.Controls.Border { Padding = new System.Windows.Thickness(14), Child = panel, VerticalAlignment = System.Windows.VerticalAlignment.Bottom };
            plate.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Huma.MenuBackground");
            plate.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Huma.MenuForeground");
            plate.SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "Huma.FontSize");
            plate.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "Huma.FontFamily");
            row.Children.Add(plate);
        }
        row.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        row.Arrange(new System.Windows.Rect(row.DesiredSize));
        row.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        row.UpdateLayout();
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)row.ActualWidth, (int)row.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(row);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(picture) } };
        using var to = File.Create(file);
        png.Save(to);
    }

    private static void Tell(Action<string> say)
    {
        if (MediaSessions.ReadAsync().Result is not { } now) { say("nothing plays"); return; }
        say(now.ToString());
        foreach (var (command, value) in new[] { (MediaCommand.Next, 0L), (MediaCommand.Previous, 0), (MediaCommand.PlayPause, 0), (MediaCommand.PlayPause, 0), (MediaCommand.Shuffle, 1), (MediaCommand.Repeat, 2), (MediaCommand.Seek, 60 * TimeSpan.TicksPerSecond) })
        {
            say($"{command}: {MediaSessions.SendAsync(command, now.App, value).Result}");
            Thread.Sleep(700);
            say("  status " + MediaSessions.ReadAsync().Result?.Status);
        }
    }

    private static void State(Action<string> say)
    {
        say(Audio.Master() is { } now ? $"{now.Name} {now.Level:0.00} muted {now.Muted}" : "no device");
        using var mixer = new AudioMixer();
        foreach (var device in mixer.Read())
            foreach (var app in device.Apps)
                say($"{app.Name} playing {app.Playing} peak {mixer.Peak(device.Device.Id, app.Key):0.00}");
    }

    private static void Route(Action<string> say)
    {
        var me = Environment.ProcessId;
        // Playing something, as a program in the mixer does.
        // (Not with SoundPlayer: Windows' old sound calls stay on the device they started on.)
        using var player = new Windows.Media.Playback.MediaPlayer { Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(@"C:\Windows\Media\Ring05.wav")), IsLoopingEnabled = true };
        player.Play();
        Thread.Sleep(3000);
        say("available: " + AudioRouting.Available);
        say("before: " + (AudioRouting.DeviceOf(me) ?? "none"));
        if (Audio.Devices().LastOrDefault() is not { } device) return; // another than the one in use, if there is
        say("playing on: " + Where(me));
        say("sending to: " + device.Name);
        say("sent: " + AudioRouting.Send(new[] { me }, device.Id));
        say("reads back the same: " + (AudioRouting.DeviceOf(me) == device.Id));
        Thread.Sleep(2000);
        say("playing on: " + Where(me));
        say("taken away: " + AudioRouting.Send(new[] { me }, null));
        say("after: " + (AudioRouting.DeviceOf(me) ?? "none"));
        Thread.Sleep(2000);
        say("playing on: " + Where(me));
    }

    private static string Where(int process)
    {
        using var mixer = new AudioMixer();
        return string.Join(", ", mixer.Read().Where(d => d.Apps.Any(a => a.Playing && a.Processes.Contains(process))).Select(d => d.Device.Name));
    }
}
