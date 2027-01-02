using Huma.Core.Widgets;

namespace Huma.Tests;

public class AudioMixerTests
{
    private static AudioMixer.Stream Stream(string key, int pid, float level = 1, bool muted = false, bool playing = true) => new(key, pid, key, null, key, level, muted, playing);
    private static MixerDevice Device(string id, bool used, params AudioMixer.Stream[] streams) => new(new AudioDevice(id, id, used), 1, false, AudioMixer.Group(streams));

    [Fact]
    public void A_program_s_streams_are_one_line()
    {
        var apps = AudioMixer.Group(new[]
        {
            Stream(AudioMixer.SystemKey, 0), Stream("web.exe", 7, 0.5f, muted: true), Stream("WEB.exe", 5, 0.3f), Stream("web.exe", 5, 1, playing: false), Stream("music.exe", 9, 0.2f, playing: false),
        });
        Assert.Equal(new[] { "music.exe", "web.exe", AudioMixer.SystemKey }, apps.Select(a => a.Key)); // by name, Windows' sounds last
        Assert.Equal(new[] { 5, 7 }, apps[1].Processes);
        Assert.Equal(0.5f, apps[1].Level); // of those playing
        Assert.False(apps[1].Muted); // one is heard
        Assert.True(apps[1].Playing);
        Assert.False(apps[0].Playing);
    }

    [Fact]
    public void A_program_sent_to_another_device_is_still_listed_once()
    {
        var listed = AudioMixer.Listed(new[]
        {
            Device("speakers", true, Stream("moved", 1, playing: false), Stream("here", 2), Stream("both", 3), Stream("idle", 4, playing: false), Stream(AudioMixer.SystemKey, 0)),
            Device("headphones", false, Stream("moved", 1), Stream("both", 3), Stream("idle", 4, playing: false), Stream("paused", 5, playing: false), Stream(AudioMixer.SystemKey, 0)),
            Device("screen", false, Stream("paused", 5, playing: false)),
        });
        Assert.Equal(new[] { "both speakers", "both headphones", "here speakers", "idle speakers", "moved headphones", "paused headphones", "system speakers" },
            listed.Select(x => x.App.Key + " " + x.Device.Device.Id));
    }

    [Fact]
    public void Calls_follow_the_sound_until_they_have_a_device_of_their_own()
    {
        Assert.Equal(new[] { 0, 1, 2 }, Audio.Roles("a", "a"));
        Assert.Equal(new[] { 0, 1, 2 }, Audio.Roles("a", null));
        Assert.Equal(new[] { 0, 1 }, Audio.Roles("a", "b"));
    }

    [Fact]
    public void The_next_device_goes_round_by_name()
    {
        var devices = new[] { new AudioDevice("2", "b", true), new AudioDevice("1", "a", false), new AudioDevice("3", "c", false) };
        Assert.Equal("3", Audio.Next(devices)?.Id);
        Assert.Equal("1", Audio.Next(new[] { devices[1], devices[2] with { IsDefault = true } })?.Id);
        Assert.Null(Audio.Next(devices.Take(1).ToList()));
    }

    [Fact]
    public void A_program_s_device_reads_back_from_windows_name_for_it()
    {
        const string id = "{0.0.0.00000000}.{0fc8e5a4-3e1b-4a3a-b3a2-4f2b0e5c9d11}";
        Assert.Equal(id, AudioRouting.FromPath(AudioRouting.ToPath(id)));
        Assert.Null(AudioRouting.FromPath(""));
        Assert.Null(AudioRouting.FromPath(@"\\?\SWD#MMDEVAPI#"));
    }

    [Fact]
    public void Windows_mixer_can_be_read_and_let_go()
    {
        // Whatever sound this PC has (a build server has none): it reads without failing, and nothing is changed.
        using var mixer = new AudioMixer();
        foreach (var _ in new[] { 1, 2 })
            foreach (var device in mixer.Read())
            {
                Assert.InRange(mixer.Peak(device.Device.Id, null), 0, 1);
                foreach (var app in device.Apps) Assert.InRange(mixer.Peak(device.Device.Id, app.Key), 0, 1);
            }
        mixer.Dispose();
        Assert.Equal(0, mixer.Peak("gone", null));
        Assert.Null(AudioRouting.DeviceOf(Environment.ProcessId)); // the tests were never given a device
    }
}
