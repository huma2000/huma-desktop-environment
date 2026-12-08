using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Huma.Core.Widgets;

public sealed record AudioDevice(string Id, string Name, bool IsDefault);

/// <summary>A program playing sound (or able to): its level and mute, as Windows' volume mixer shows it.</summary>
public sealed record AudioApp(string Key, int ProcessId, string Name, float Level, bool Muted, bool Playing);

/// <summary>
/// The sound, through Windows' Core Audio: the output devices and which one is used, its level and
/// mute, and each program's level. Every call reads Windows afresh (widgets ask once a second at
/// most); failures give nothing rather than throw.
/// </summary>
public static class Audio
{
    private const int eRender = 0, eConsole = 0, eMultimedia = 1, eCommunications = 2, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;
    private static readonly Guid NoContext = Guid.Empty;
    private static IMMDeviceEnumerator? _enumerator;

    private static IMMDeviceEnumerator Enumerator => _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();

    /// <summary>The output devices that are connected, the one in use first.</summary>
    public static IReadOnlyList<AudioDevice> Devices()
    {
        var devices = new List<AudioDevice>();
        try
        {
            var current = DefaultId();
            Enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out var collection);
            try
            {
                collection.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    collection.Item(i, out var device);
                    try
                    {
                        device.GetId(out var id);
                        devices.Add(new AudioDevice(id, FriendlyName(device) ?? id, id == current));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }
        catch (Exception ex)
        {
            Fail("listing the sound devices", ex);
        }
        return devices.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string? DefaultId()
    {
        if (Enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var device) != 0 || device is null) return null;
        try
        {
            device.GetId(out var id);
            return id;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    /// <summary>The device in use: its name, level (0 to 1) and mute; null if there's none.</summary>
    public static (string Name, float Level, bool Muted)? Master()
    {
        try
        {
            return WithDefault((device, volume) =>
            {
                volume.GetMasterVolumeLevelScalar(out var level);
                volume.GetMute(out var muted);
                return (FriendlyName(device) ?? "", level, muted);
            });
        }
        catch (Exception ex)
        {
            Fail("reading the volume", ex);
            return null;
        }
    }

    public static void SetLevel(float level) => Try("setting the volume", () => WithDefault((_, volume) =>
    {
        var context = NoContext;
        volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), ref context);
        if (level > 0) volume.SetMute(false, ref context); // turning it up brings the sound back, as on the taskbar
        return true;
    }));

    public static void SetMuted(bool muted) => Try("muting", () => WithDefault((_, volume) =>
    {
        var context = NoContext;
        volume.SetMute(muted, ref context);
        return true;
    }));

    private static T? WithDefault<T>(Func<IMMDevice, IAudioEndpointVolume, T> use)
    {
        if (Enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var device) != 0 || device is null) return default;
        try
        {
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var activated);
            var volume = (IAudioEndpointVolume)activated;
            try
            {
                return use(device, volume);
            }
            finally
            {
                Marshal.ReleaseComObject(volume);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    /// <summary>Sound goes to this device from now on (for programs, media and calls), as choosing it in Windows' settings does.</summary>
    public static void SetDefault(string id) => Try("choosing the sound device", () =>
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            foreach (var role in new[] { eConsole, eMultimedia, eCommunications }) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
        return true;
    });

    // ------------------------------------------------------------ programs

    /// <summary>The programs with sound on the device in use, as the volume mixer lists them.</summary>
    public static IReadOnlyList<AudioApp> Apps()
    {
        var apps = new List<AudioApp>();
        try
        {
            ForEachSession((control, volume) =>
            {
                control.GetState(out var state);
                if (state == 2) return; // expired
                control.GetProcessId(out var pid);
                control.GetSessionInstanceIdentifier(out var key);
                volume.GetMasterVolume(out var level);
                volume.GetMute(out var muted);
                var system = control.IsSystemSoundsSession() == 0;
                apps.Add(new AudioApp(key, (int)pid, system ? Loc.Get("WidgetSystemSounds") : AppName(control, (int)pid), level, muted, state == 1));
                return;
            });
        }
        catch (Exception ex)
        {
            Fail("listing programs' sound", ex);
        }
        return apps.OrderByDescending(a => a.Playing).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void SetAppLevel(string key, float level) => Try("setting a program's volume", () =>
    {
        ForEachSession((control, volume) =>
        {
            control.GetSessionInstanceIdentifier(out var id);
            if (id != key) return;
            var context = NoContext;
            volume.SetMasterVolume(Math.Clamp(level, 0, 1), ref context);
            if (level > 0) volume.SetMute(false, ref context);
        });
        return true;
    });

    public static void SetAppMuted(string key, bool muted) => Try("muting a program", () =>
    {
        ForEachSession((control, volume) =>
        {
            control.GetSessionInstanceIdentifier(out var id);
            if (id != key) return;
            var context = NoContext;
            volume.SetMute(muted, ref context);
        });
        return true;
    });

    private static void ForEachSession(Action<IAudioSessionControl2, ISimpleAudioVolume> use)
    {
        if (Enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var device) != 0 || device is null) return;
        try
        {
            var iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var activated);
            var manager = (IAudioSessionManager2)activated;
            try
            {
                manager.GetSessionEnumerator(out var sessions);
                try
                {
                    sessions.GetCount(out var count);
                    for (var i = 0; i < count; i++)
                    {
                        sessions.GetSession(i, out var session);
                        try
                        {
                            use((IAudioSessionControl2)session, (ISimpleAudioVolume)session);
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(session);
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
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    private static readonly Dictionary<int, (DateTime Started, string Name)> Names = new();

    /// <summary>The program's name as the mixer shows it: the session's own, or its file's description.</summary>
    private static string AppName(IAudioSessionControl2 control, int pid)
    {
        if (control.GetDisplayName(out var shown) == 0 && !string.IsNullOrWhiteSpace(shown) && !shown.StartsWith('@')) return shown;
        try
        {
            using var process = Process.GetProcessById(pid);
            var started = process.StartTime;
            if (Names.TryGetValue(pid, out var known) && known.Started == started) return known.Name; // the same process (numbers are reused)
            var name = process.MainModule?.FileVersionInfo.FileDescription;
            if (string.IsNullOrWhiteSpace(name)) name = process.ProcessName;
            Names[pid] = (started, name);
            return name;
        }
        catch (Exception)
        {
            return pid.ToString(); // gone, or not ours to read
        }
    }

    // ------------------------------------------------------------ names and errors

    private static readonly PROPERTYKEY FriendlyNameKey = new() { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

    private static string? FriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0 || store is null) return null;
        try
        {
            var key = FriendlyNameKey;
            if (store.GetValue(ref key, out var value) != 0) return null;
            try
            {
                return value.vt == 31 ? Marshal.PtrToStringUni(value.p) : null; // VT_LPWSTR
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static long _lastError = -60_000;

    private static void Fail(string what, Exception ex)
    {
        if (Environment.TickCount64 - _lastError < 60_000) return; // once a minute: widgets ask every second
        _lastError = Environment.TickCount64;
        Log.Error($"Sound: {what} failed", ex);
    }

    private static void Try(string what, Func<bool> act)
    {
        try
        {
            act();
        }
        catch (Exception ex)
        {
            Fail(what, ex);
        }
    }

    // ------------------------------------------------------------ Core Audio

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] private class PolicyConfigClient { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt, r1, r2, r3;
        public IntPtr p, p2;
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr group, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr group, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(ref Guid group, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    /// <summary>Windows' own way to choose the sound device (what its settings use; not documented, the same since Windows 7).</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
