using System.IO;
using Microsoft.Win32;

namespace QuickSettings.Services;

/// <summary>
/// Windows' Night light switched on and off (v0.36). Windows has no public way to do it: Settings
/// writes its state into the CloudStore value below, and Windows follows that value as soon as it
/// changes. The value is a small "CB" record: a header, the time it was written (seconds since
/// 1970, as a LEB128 number after <c>2A 06</c>), then the state as a record of its own after
/// <c>2A 2B 0E</c> and its length. That inner record holds <c>02 01</c> right after its header
/// while Night light is on, and lacks it while off. Only that field and the time are changed.
/// </summary>
internal static class NightLight
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";
    private static readonly byte[] Header = [0x43, 0x42, 0x01, 0x00];
    private static readonly byte[] On = [0x02, 0x01];

    /// <summary>Night light can be switched here: Windows keeps its state where HDE can read it.</summary>
    public static bool Available => Read() is { } data && IsOn(data) is not null;

    /// <summary>Whether it's on now; null if the state can't be read.</summary>
    public static bool? Current => Read() is { } data ? IsOn(data) : null;

    /// <summary>Switches it; false if Windows' state wasn't in the shape HDE knows (nothing is written then).</summary>
    public static bool Set(bool on)
    {
        if (Read() is not { } data || With(data, on, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) is not { } changed) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (key is null) return false;
            key.SetValue("Data", changed, RegistryValueKind.Binary);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error("Switching Night light failed", ex);
            return false;
        }
    }

    private static byte[]? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Data") as byte[];
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }

    /// <summary>Where the parts are: the time's first byte and length, the inner record's length byte, and where its body starts.</summary>
    private static (int Time, int TimeLength, int Size, int Body)? Parse(byte[] data)
    {
        // 43 42 01 00 | 0A 02 01 00 | 2A 06 <time> | 2A 2B 0E <size> | 43 42 01 00 <body…>
        if (data.Length < 22 || !data.AsSpan(0, 4).SequenceEqual(Header) || data[8] != 0x2A || data[9] != 0x06) return null;
        var time = 10;
        var end = time;
        while (end < data.Length && (data[end] & 0x80) != 0) end++;
        if (end + 4 >= data.Length) return null;
        var timeLength = end - time + 1;
        var marker = end + 1;
        if (data[marker] != 0x2A || data[marker + 1] != 0x2B || data[marker + 2] != 0x0E) return null;
        var size = marker + 3;
        var inner = size + 1;
        if (inner + 4 > data.Length || !data.AsSpan(inner, 4).SequenceEqual(Header) || inner + data[size] > data.Length) return null;
        return (time, timeLength, size, inner + 4);
    }

    /// <summary>Whether this state says on; null if it isn't in the shape HDE knows.</summary>
    public static bool? IsOn(byte[] data) =>
        Parse(data) is { } p ? p.Body + 2 <= data.Length && data[p.Body] == On[0] && data[p.Body + 1] == On[1] : null;

    /// <summary>The state with Night light on or off, written at <paramref name="unixSeconds"/>; null if it isn't in the shape HDE knows.</summary>
    public static byte[]? With(byte[] data, bool on, long unixSeconds)
    {
        if (Parse(data) is not { } p || IsOn(data) is not { } now) return null;
        var bytes = new List<byte>(data);
        if (on != now)
        {
            if (on) bytes.InsertRange(p.Body, On);
            else bytes.RemoveRange(p.Body, 2);
            bytes[p.Size] = (byte)(bytes[p.Size] + (on ? 2 : -2));
        }
        var time = Leb128(unixSeconds);
        bytes.RemoveRange(p.Time, p.TimeLength);
        bytes.InsertRange(p.Time, time);
        return bytes.ToArray();
    }

    /// <summary>A number as LEB128: seven bits a byte, the lowest first, the top bit saying more follow.</summary>
    public static byte[] Leb128(long value)
    {
        var bytes = new List<byte>();
        var v = (ulong)value;
        do
        {
            var b = (byte)(v & 0x7F);
            v >>= 7;
            bytes.Add(v != 0 ? (byte)(b | 0x80) : b);
        } while (v != 0);
        return bytes.ToArray();
    }
}
