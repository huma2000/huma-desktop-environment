using System.Runtime.InteropServices;
using Huma.Core.Native;

namespace Huma.Core.Widgets;

/// <summary>A program with sound on a device: one line, however many streams and processes it has.</summary>
/// <param name="Key">What tells it from the others: its app ID or program file.</param>
/// <param name="Playing">It has a stream open now (even a silent one).</param>
public sealed record MixerApp(string Key, IReadOnlyList<int> Processes, string Name, string? AppId, string? Program, float Level, bool Muted, bool Playing)
{
    /// <summary>Windows' own sounds (the beeps), which no program plays.</summary>
    public bool IsSystem => Key == AudioMixer.SystemKey;
}

/// <summary>A sound device with its level and the programs with sound on it.</summary>
public sealed record MixerDevice(AudioDevice Device, float Level, bool Muted, IReadOnlyList<MixerApp> Apps);

/// <summary>
/// Every sound device and the programs on each, as read by the last <see cref="Read"/>, with their
/// levels to set and how loud they are this moment (<see cref="Peak"/>, cheap enough to ask many
/// times a second). It keeps Windows' objects meanwhile: dispose of it when it's no longer shown.
/// </summary>
public sealed class AudioMixer : IDisposable
{
    internal const string SystemKey = "system";

    /// <summary>One stream's reading, before a program's are put together.</summary>
    internal sealed record Stream(string Key, int Process, string Name, string? AppId, string? Program, float Level, bool Muted, bool Playing);

    private Dictionary<(string Device, string? App), List<Audio.Control>> _controls = new();

    /// <summary>The devices now, the one in use first. A device that fails is left out.</summary>
    public IReadOnlyList<MixerDevice> Read()
    {
        var before = _controls;
        var controls = new Dictionary<(string, string?), List<Audio.Control>>();
        var found = new List<MixerDevice>();
        foreach (var device in Audio.Devices())
            if (Audio.ReadDevice(device, controls) is { } read) found.Add(read);
        _controls = controls;
        Release(before);
        return found;
    }

    /// <summary>A device's level, or a program's on it (every stream of it).</summary>
    public void SetLevel(string device, string? app, float level) => Each(device, app, c => c.SetLevel(Math.Clamp(level, 0, 1)));

    public void SetMuted(string device, string? app, bool muted) => Each(device, app, c => c.SetMuted(muted));

    /// <summary>How loud it is now (0 to 1), before its level is applied.</summary>
    public float Peak(string device, string? app)
    {
        var peak = 0f;
        Each(device, app, c => peak = Math.Max(peak, c.Peak()));
        return peak;
    }

    private void Each(string device, string? app, Action<Audio.Control> act)
    {
        if (!_controls.TryGetValue((device, app), out var list)) return;
        foreach (var control in list)
        {
            try { act(control); }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidCastException) { /* unplugged or closed: the next reading leaves it out */ }
        }
    }

    public void Dispose()
    {
        Release(_controls);
        _controls = new();
    }

    private static void Release(Dictionary<(string, string?), List<Audio.Control>> controls)
    {
        foreach (var control in controls.Values.SelectMany(c => c)) control.Dispose();
    }

    // ------------------------------------------------------------ what's listed

    /// <summary>
    /// A program's streams as one line: as loud as the loudest of those playing, muted if all are.
    /// By name, Windows' own sounds last: a line doesn't move while it's pointed at.
    /// </summary>
    internal static IReadOnlyList<MixerApp> Group(IEnumerable<Stream> streams) => streams.GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Select(g =>
    {
        var heard = g.Any(s => s.Playing) ? g.Where(s => s.Playing).ToList() : g.ToList();
        var first = heard[0];
        return new MixerApp(first.Key, g.Select(s => s.Process).Distinct().Order().ToList(), first.Name, first.AppId, first.Program,
            heard.Max(s => s.Level), heard.All(s => s.Muted), g.Any(s => s.Playing));
    }).OrderBy(a => a.IsSystem).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Key, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The programs listed when only the device in use is: its own, and those sent to another one,
    /// so they can be brought back. A program's line on the device it left is dropped.
    /// </summary>
    internal static IReadOnlyList<(MixerDevice Device, MixerApp App)> Listed(IReadOnlyList<MixerDevice> devices)
    {
        var all = devices.SelectMany(d => d.Apps.Select(a => (Device: d, App: a))).ToList();
        return all.Where(x =>
        {
            if (x.App.IsSystem) return x.Device.Device.IsDefault;
            if (x.App.Playing) return true;
            var others = all.Where(o => o.Device != x.Device && o.App.Key.Equals(x.App.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Any(o => o.App.Playing)) return false;
            return x.Device.Device.IsDefault || !others.Any(o => o.Device.Device.IsDefault) && others.All(o => all.IndexOf(o) > all.IndexOf(x));
        }).OrderBy(x => x.App.IsSystem).ThenBy(x => x.App.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ------------------------------------------------------------ whose sound it is

    private static readonly Dictionary<(int, string), (string Key, string Name, string? AppId)> Known = new();

    /// <summary>The program a stream's process is: a packaged app, or its file; else only its number.</summary>
    internal static (string Key, string Name, string? AppId, string? Program) Who(int process, string? shown)
    {
        var program = OpenWindows.ProgramOf(process);
        var own = string.IsNullOrWhiteSpace(shown) || shown.StartsWith('@') ? null : shown.Trim();
        if (program is null) return ("process:" + process, own ?? process.ToString(), null, null); // gone, or not ours to read
        if (!Known.TryGetValue((process, program), out var known))
        {
            if (Known.Count > 500) Known.Clear();
            var appId = WindowApps.PackageAppId(process);
            Known[(process, program)] = known = (appId ?? program, WindowApps.Name(appId, program), appId);
        }
        return (known.Key, own ?? known.Name, known.AppId, program);
    }
}

public static partial class Audio
{
    private static Guid _noContext = Guid.Empty;

    /// <summary>A device's or a stream's level, mute and meter.</summary>
    internal sealed class Control : IDisposable
    {
        private readonly object[] _held; // released with it
        private readonly IAudioEndpointVolume? _device;
        private readonly ISimpleAudioVolume? _stream;
        private readonly IAudioMeterInformation? _meter;

        public Control(object level, object? meter)
        {
            _device = level as IAudioEndpointVolume;
            _stream = _device is null ? level as ISimpleAudioVolume : null;
            _meter = meter as IAudioMeterInformation;
            _held = meter is null || ReferenceEquals(meter, level) ? new[] { level } : new[] { level, meter };
        }

        public void SetLevel(float level)
        {
            _device?.SetMasterVolumeLevelScalar(level, ref _noContext);
            _stream?.SetMasterVolume(level, ref _noContext);
            if (level > 0) SetMuted(false); // turning it up brings the sound back, as on the taskbar
        }

        public void SetMuted(bool muted)
        {
            _device?.SetMute(muted, ref _noContext);
            _stream?.SetMute(muted, ref _noContext);
        }

        public float Peak() => _meter is not null && _meter.GetPeakValue(out var peak) == 0 ? Math.Clamp(peak, 0, 1) : 0;

        public void Dispose()
        {
            foreach (var held in _held) Marshal.ReleaseComObject(held);
        }
    }

    /// <summary>A device's level and programs; what sets and measures them is added to <paramref name="controls"/>. Null: it failed (just unplugged).</summary>
    internal static MixerDevice? ReadDevice(AudioDevice which, Dictionary<(string, string?), List<Control>> controls)
    {
        try
        {
            if (Enumerator.GetDevice(which.Id, out var device) != 0 || device is null) return null;
            try
            {
                if (Part<IAudioEndpointVolume>(device) is not { } volume) return null;
                controls[(which.Id, null)] = new() { new Control(volume, Part<IAudioMeterInformation>(device)) };
                volume.GetMasterVolumeLevelScalar(out var level);
                volume.GetMute(out var muted);
                return new MixerDevice(which, level, muted, AudioMixer.Group(Streams(device, which.Id, controls)));
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch (Exception ex)
        {
            Fail("reading a sound device", ex);
            return null;
        }
    }

    private static T? Part<T>(IMMDevice device) where T : class
    {
        var iid = typeof(T).GUID;
        return device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var part) == 0 ? (T)part : null;
    }

    private static List<AudioMixer.Stream> Streams(IMMDevice device, string id, Dictionary<(string, string?), List<Control>> controls)
    {
        var streams = new List<AudioMixer.Stream>();
        if (Part<IAudioSessionManager2>(device) is not { } manager) return streams;
        try
        {
            if (manager.GetSessionEnumerator(out var sessions) != 0) return streams;
            try
            {
                sessions.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) != 0 || session is null) continue;
                    var kept = false;
                    try
                    {
                        var control = (IAudioSessionControl2)session;
                        var volume = (ISimpleAudioVolume)session;
                        if (control.GetState(out var state) != 0 || state == 2) continue; // 2: its program went
                        control.GetProcessId(out var pid);
                        control.GetDisplayName(out var shown);
                        volume.GetMasterVolume(out var level);
                        volume.GetMute(out var muted);
                        var (key, name, appId, program) = control.IsSystemSoundsSession() == 0
                            ? (AudioMixer.SystemKey, Loc.Get("WidgetSystemSounds"), null, null)
                            : AudioMixer.Who((int)pid, shown);
                        streams.Add(new AudioMixer.Stream(key, (int)pid, name, appId, program, level, muted, state == 1));
                        if (!controls.TryGetValue((id, key), out var list)) controls[(id, key)] = list = new();
                        list.Add(new Control(session, session));
                        kept = true;
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException) { /* closed meanwhile */ }
                    finally
                    {
                        if (!kept) Marshal.ReleaseComObject(session);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(sessions);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(manager);
        }
        return streams;
    }
}
