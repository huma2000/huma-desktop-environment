using System.IO;
using System.Resources;
using Huma.Core;
using Huma.Core.Widgets;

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
            else Route(Say);
        }
        catch (Exception ex)
        {
            Say("FAILED " + ex);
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
