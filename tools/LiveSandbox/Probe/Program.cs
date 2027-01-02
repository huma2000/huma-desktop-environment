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
        using var player = new System.Media.SoundPlayer(@"C:\Windows\Media\Ring05.wav");
        player.PlayLooping();
        Thread.Sleep(3000);
        say("available: " + AudioRouting.Available);
        say("before: " + (AudioRouting.DeviceOf(me) ?? "none"));
        if (Audio.Devices().FirstOrDefault() is not { } device) return;
        say("sent: " + AudioRouting.Send(new[] { me }, device.Id));
        say("reads back the same: " + (AudioRouting.DeviceOf(me) == device.Id));
        say("taken away: " + AudioRouting.Send(new[] { me }, null));
        say("after: " + (AudioRouting.DeviceOf(me) ?? "none"));
    }
}
