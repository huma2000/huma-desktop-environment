using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Huma.Core.Widgets;

/// <summary>The processor's times since Windows started (100 ns units), to tell how busy it was between two readings.</summary>
public readonly record struct CpuTimes(long Idle, long Kernel, long User);

public sealed record MemoryReading(int LoadPercent, ulong Total, ulong Available, ulong CommitTotal, ulong CommitLimit)
{
    public ulong Used => Total - Available;
}

public sealed record DriveReading(string Name, string Label, ulong Total, ulong Free)
{
    public double UsedShare => Total == 0 ? 0 : 1 - (double)Free / Total;
}

/// <summary>The disks: how busy (0 to 1, as Task Manager's "active time") and bytes a second; null where Windows can't tell.</summary>
public sealed record DiskReading(double? Busy, double? ReadPerSecond, double? WritePerSecond, IReadOnlyList<DriveReading> Drives);

public sealed record AdapterReading(string Id, string Name, string Description, NetworkInterfaceType Type, long SpeedBitsPerSecond,
    string? Address, double ReceivedPerSecond, double SentPerSecond, long Received, long Sent, bool Gateway);

public sealed record NetworkReading(bool Connected, bool Internet, IReadOnlyList<AdapterReading> Adapters)
{
    /// <summary>The adapter the widget shows: the one with the way out (a gateway), wired or wireless.</summary>
    public AdapterReading? Main => Adapters.FirstOrDefault(a => a.Gateway) ?? Adapters.FirstOrDefault();
    public bool Wireless => Main?.Type == NetworkInterfaceType.Wireless80211;
}

/// <summary>The battery; <see cref="Present"/> false on a computer without one.</summary>
public sealed record BatteryReading(bool Present, int Percent, bool PluggedIn, bool Charging, TimeSpan? Remaining, bool Saver);

/// <summary>
/// What the system widgets show, read from Windows when asked: at most once a second each, however
/// many widgets ask, and only while one shows it (see <see cref="WidgetTicker"/>).
/// </summary>
public static class SystemReadings
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(900);
    public const int HistoryLength = 60;

    // ------------------------------------------------------------ processor

    private static CpuTimes? _cpuBefore;
    private static (DateTime At, double Value)? _cpu;
    private static readonly Queue<double> CpuSamples = new();

    /// <summary>How busy the processor was since the last reading, 0 to 1.</summary>
    public static double Cpu()
    {
        if (_cpu is { } known && DateTime.UtcNow - known.At < Fresh) return known.Value;
        double value = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var now = new CpuTimes(idle, kernel, user);
            if (_cpuBefore is { } before) value = CpuUse(before, now);
            _cpuBefore = now;
        }
        _cpu = (DateTime.UtcNow, value);
        CpuSamples.Enqueue(value);
        while (CpuSamples.Count > HistoryLength) CpuSamples.Dequeue();
        return value;
    }

    /// <summary>The last minute of <see cref="Cpu"/>, oldest first (while a widget showed it).</summary>
    public static IReadOnlyList<double> CpuHistory => CpuSamples.ToList();

    private static CpuTimes[] _coresBefore = [];
    private static DateTime _coresAt;
    private static readonly List<Queue<double>> CoreSamples = new();

    /// <summary>The last minute of each core (each logical processor, as in Task Manager), oldest first, read again if it's time.</summary>
    public static IReadOnlyList<IReadOnlyList<double>> Cores()
    {
        if (DateTime.UtcNow - _coresAt >= Fresh)
        {
            // Not read for a while: the line starts again rather than joining two moments far apart.
            if (DateTime.UtcNow - _coresAt > TimeSpan.FromSeconds(90)) _coresBefore = [];
            _coresAt = DateTime.UtcNow;
            var now = ReadCores();
            if (now.Length != CoreSamples.Count || _coresBefore.Length == 0)
            {
                CoreSamples.Clear();
                foreach (var _ in now) CoreSamples.Add(new());
            }
            for (var i = 0; i < now.Length && _coresBefore.Length == now.Length; i++)
            {
                CoreSamples[i].Enqueue(CpuUse(_coresBefore[i], now[i]));
                while (CoreSamples[i].Count > HistoryLength) CoreSamples[i].Dequeue();
            }
            _coresBefore = now;
        }
        return CoreSamples.Select(s => (IReadOnlyList<double>)s.ToList()).ToList();
    }

    /// <summary>Each logical processor's times, in every group (Windows puts up to 64 in each).</summary>
    private static CpuTimes[] ReadCores()
    {
        var size = Marshal.SizeOf<PROCESSOR_TIMES>();
        var buffer = new PROCESSOR_TIMES[64];
        var all = new List<CpuTimes>();
        for (ushort group = 0; group < GetActiveProcessorGroupCount(); group++)
        {
            if (NtQuerySystemInformationEx(8 /* SystemProcessorPerformanceInformation */, ref group, sizeof(ushort), buffer, size * buffer.Length, out var written) != 0) return [];
            all.AddRange(buffer.Take(written / size).Select(p => new CpuTimes(p.Idle, p.Kernel, p.User)));
        }
        return all.ToArray();
    }

    /// <summary>Busy share between two readings: kernel time includes idle time.</summary>
    public static double CpuUse(CpuTimes before, CpuTimes now)
    {
        var idle = now.Idle - before.Idle;
        var total = now.Kernel - before.Kernel + (now.User - before.User);
        return total <= 0 ? 0 : Math.Clamp(1 - (double)idle / total, 0, 1);
    }

    // ------------------------------------------------------------ memory

    public static MemoryReading Memory()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status)) return new MemoryReading(0, 0, 0, 0, 0);
        return new MemoryReading((int)status.dwMemoryLoad, status.ullTotalPhys, status.ullAvailPhys,
            status.ullTotalPageFile - status.ullAvailPageFile, status.ullTotalPageFile);
    }

    // ------------------------------------------------------------ disks

    private static (DateTime At, DiskReading Value)? _disk;
    private static DiskCounters? _diskCounters;
    private static bool _noDiskCounters;

    public static DiskReading Disk()
    {
        if (_disk is { } known && DateTime.UtcNow - known.At < Fresh) return known.Value;
        double? busy = null, read = null, write = null;
        if (!_noDiskCounters)
        {
            try
            {
                _diskCounters ??= new DiskCounters();
                (busy, read, write) = _diskCounters.Read();
            }
            catch (Exception ex)
            {
                _noDiskCounters = true; // counters turned off on this computer: space only
                Log.Error("The disks' activity can't be read", ex);
            }
        }
        var value = new DiskReading(busy, read, write, Drives());
        _disk = (DateTime.UtcNow, value);
        return value;
    }

    private static volatile IReadOnlyList<DriveReading>? _drives;
    private static DateTime _drivesAt;
    private static int _readingDrives;

    /// <summary>
    /// The drives on this computer that are ready (fixed, removable, and discs), and how full they are.
    /// Asked on another thread and at most every two seconds, since one that sleeps takes seconds to
    /// answer: this is the last answer. Network drives aren't asked: that would contact other computers.
    /// </summary>
    public static IReadOnlyList<DriveReading> Drives()
    {
        // The first time, the fixed ones at once: nothing to show otherwise.
        var known = _drives ??= ReadDrives(DriveType.Fixed);
        if (DateTime.UtcNow - _drivesAt >= TimeSpan.FromSeconds(2) && Interlocked.Exchange(ref _readingDrives, 1) == 0)
        {
            Task.Run(() =>
            {
                try { _drives = ReadDrives(DriveType.Fixed, DriveType.Removable, DriveType.CDRom); }
                finally
                {
                    _drivesAt = DateTime.UtcNow;
                    Volatile.Write(ref _readingDrives, 0);
                }
            });
        }
        return known;
    }

    private static List<DriveReading> ReadDrives(params DriveType[] kinds)
    {
        var drives = new List<DriveReading>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!kinds.Contains(drive.DriveType) || !drive.IsReady) continue;
                drives.Add(new DriveReading(drive.Name, drive.VolumeLabel, (ulong)drive.TotalSize, (ulong)drive.TotalFreeSpace));
            }
            catch (Exception)
            {
                // went away meanwhile
            }
        }
        return drives;
    }

    /// <summary>Windows' drive ("C:\").</summary>
    public static string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";

    /// <summary>The disks' performance counters (as Task Manager reads them).</summary>
    private sealed class DiskCounters
    {
        private readonly IntPtr _query, _idle, _read, _write;

        public DiskCounters()
        {
            Check(PdhOpenQuery(null, IntPtr.Zero, out _query));
            Check(PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out _idle));
            Check(PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out _read));
            Check(PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out _write));
            Check(PdhCollectQueryData(_query));
        }

        public (double? Busy, double? Read, double? Write) Read()
        {
            Check(PdhCollectQueryData(_query)); // rates need two readings: the first was taken when the counters were made
            var idle = Value(_idle);
            return (idle is { } i ? Math.Clamp(1 - i / 100, 0, 1) : null, Value(_read), Value(_write));
        }

        private static double? Value(IntPtr counter) =>
            PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, IntPtr.Zero, out var value) == 0 && value.CStatus == 0 ? value.doubleValue : null;

        private static void Check(uint status)
        {
            if (status != 0) throw new InvalidOperationException($"PDH error 0x{status:X8}");
        }
    }

    // ------------------------------------------------------------ network

    private static (DateTime At, NetworkReading Value)? _network;
    private static readonly Dictionary<string, (long Received, long Sent, long Ticks)> NetworkBefore = new();

    /// <summary>An adapter worth showing, as last listed: what doesn't change from one second to the next.</summary>
    private sealed record KnownAdapter(NetworkInterface Adapter, string? Address, bool Gateway);

    private static volatile List<KnownAdapter>? _adapters; // cleared from the network-change events' thread
    private static long _adaptersAt;
    private static bool _followingChanges;

    /// <summary>
    /// The adapters with an address, listed again only when Windows says the network changed (or after
    /// a minute, in case it didn't): listing them with their addresses is far heavier than reading
    /// their byte counts, which is all a second's reading needs.
    /// </summary>
    private static List<KnownAdapter> Adapters()
    {
        if (!_followingChanges)
        {
            _followingChanges = true;
            try
            {
                NetworkChange.NetworkAddressChanged += (_, _) => _adapters = null;
                NetworkChange.NetworkAvailabilityChanged += (_, _) => _adapters = null;
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
            {
                Log.Error("Network changes can't be followed; the adapters are listed again every minute", ex);
            }
        }
        if (_adapters is { } known && Stopwatch.GetElapsedTime(_adaptersAt) < TimeSpan.FromMinutes(1)) return known;
        var list = new List<KnownAdapter>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up
                || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            // Only adapters with an address: Windows keeps many more up (Wi-Fi Direct, virtual switches' ports).
            var properties = adapter.GetIPProperties();
            var address = properties.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
            var gateway = properties.GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));
            if (address is null && !gateway) continue;
            list.Add(new KnownAdapter(adapter, address, gateway));
        }
        _adapters = list;
        _adaptersAt = Stopwatch.GetTimestamp();
        return list;
    }

    public static NetworkReading Network()
    {
        if (_network is { } known && DateTime.UtcNow - known.At < Fresh) return known.Value;
        var adapters = new List<AdapterReading>();
        var now = Stopwatch.GetTimestamp();
        try
        {
            foreach (var (adapter, address, gateway) in Adapters())
            {
                IPInterfaceStatistics stats;
                try { stats = adapter.GetIPStatistics(); } // read now (the adapter object only holds its index)
                catch (NetworkInformationException)
                {
                    _adapters = null; // gone since it was listed
                    continue;
                }
                double down = 0, up = 0;
                if (NetworkBefore.TryGetValue(adapter.Id, out var before))
                {
                    var seconds = (double)(now - before.Ticks) / Stopwatch.Frequency;
                    down = Rate(before.Received, stats.BytesReceived, seconds);
                    up = Rate(before.Sent, stats.BytesSent, seconds);
                }
                NetworkBefore[adapter.Id] = (stats.BytesReceived, stats.BytesSent, now);
                adapters.Add(new AdapterReading(adapter.Id, adapter.Name, adapter.Description, adapter.NetworkInterfaceType,
                    adapter.Speed, address, down, up, stats.BytesReceived, stats.BytesSent, gateway));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the network adapters failed", ex);
        }
        // The way out first, then wired and wireless adapters (virtual ones, a VPN's or a virtual machine's, after them).
        adapters = adapters.OrderBy(a => a.Gateway ? 0 : 1)
            .ThenBy(a => a.Type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 && !Virtual(a) ? 0 : 1)
            .ThenByDescending(a => a.Received + a.Sent).ToList();
        var connected = adapters.Any(a => a.Gateway);
        var internet = connected && InternetNow();
        var value = new NetworkReading(connected, internet, adapters);
        _network = (DateTime.UtcNow, value);
        return value;
    }

    private static bool Virtual(AdapterReading a) =>
        a.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || a.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
        || a.Description.Contains("VPN", StringComparison.OrdinalIgnoreCase) || a.Description.Contains("TAP-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Bytes a second between two counter readings; a counter that went back (reset) gives 0.</summary>
    public static double Rate(long before, long now, double seconds) => seconds <= 0 || now < before ? 0 : (now - before) / seconds;

    /// <summary>Windows' own answer to "is there internet" (what the taskbar's icon shows).</summary>
    private static bool InternetNow() => InternetGetConnectedState(out _, 0);

    // ------------------------------------------------------------ battery

    public static BatteryReading Battery()
    {
        if (!WidgetTicker.GetSystemPowerStatus(out var s)) return new BatteryReading(false, 0, true, false, null, false);
        var present = (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255 && s.BatteryLifePercent <= 100;
        return new BatteryReading(present, present ? s.BatteryLifePercent : 0, s.ACLineStatus == 1, (s.BatteryFlag & 8) != 0,
            s.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(s.BatteryLifeTime) : null, s.SystemStatusFlag == 1);
    }

    // ------------------------------------------------------------ words

    /// <summary>"12.5 GB", "800 MB": a size the way Explorer writes it.</summary>
    public static string Size(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        var unit = 0;
        while (bytes >= 1000 && unit < units.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }
        return (unit == 0 ? bytes.ToString("0", Loc.Culture) : bytes.ToString(bytes < 10 ? "0.0" : "0", Loc.Culture)) + " " + units[unit];
    }

    /// <summary>"1.2 MB/s".</summary>
    public static string Speed(double bytesPerSecond) => Size(bytesPerSecond) + "/s";

    /// <summary>"1 Gbps", "866.7 Mbps": a link's speed.</summary>
    public static string LinkSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0) return "";
        return bitsPerSecond >= 1_000_000_000 ? (bitsPerSecond / 1e9).ToString("0.#", Loc.Culture) + " Gbps"
            : (bitsPerSecond / 1e6).ToString("0.#", Loc.Culture) + " Mbps";
    }

    public static string Percent(double share) => (share * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    // ------------------------------------------------------------ Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_TIMES
    {
        public long Idle, Kernel, User, Dpc, Interrupt;
        public uint Interrupts;
    }

    [DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformationEx(int what, ref ushort group, int groupSize, [Out] PROCESSOR_TIMES[] times, int size, out int written);

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [DllImport("wininet.dll")] private static extern bool InternetGetConnectedState(out int flags, int reserved);

    private const uint PDH_FMT_DOUBLE = 0x200, PDH_FMT_NOCAP100 = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE
    {
        public uint CStatus;
        public double doubleValue; // the union's double (8-aligned after the status)
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PDH_FMT_COUNTERVALUE value);
}
