namespace Huma.Core.Widgets;

/// <summary>The sound's commands, for docks' buttons, magic wheels, spells (shortcuts) and searches.</summary>
public static class SoundCommands
{
    public const string Mixer = "sound.mixer", Mute = "sound.mute", NextDevice = "sound.nextdevice";

    public static void Register()
    {
        HumaActions.Register(Mixer, () => Loc.Get("SoundMixerCommand"), VolumeWidget.OpenMixer);
        HumaActions.Register(Mute, () => Loc.Get("SoundMuteCommand"), () =>
        {
            if (Audio.Master() is { } now) Audio.SetMuted(!now.Muted);
        });
        HumaActions.Register(NextDevice, () => Loc.Get("SoundNextDeviceCommand"), () =>
        {
            Audio.NextDevice();
            VolumeSound.Soon(); // heard on the new one
        });
    }
}
