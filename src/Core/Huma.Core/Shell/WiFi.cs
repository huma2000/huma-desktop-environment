using System.Runtime.InteropServices;
using System.Text;

namespace Huma.Core.Native;

/// <summary>A Wi-Fi network in reach: its name, signal (0 to 100), whether it's secured, connected, and saved (a profile to connect with).</summary>
public sealed record WiFiNetwork(string Name, string Profile, int Signal, bool Secured, bool Connected, bool Saved);

/// <summary>
/// Wi-Fi for HDE's quick settings and network widget, through Windows' Native Wifi API (<c>wlanapi.dll</c>):
/// the networks in reach, looking for them again, connecting to a saved one, disconnecting. New
/// networks (a password to type, a company's sign-in) are left to Windows' own list (<see cref="OpenWindowsList"/>).
/// Windows may hide networks' names from programs without location access; then only saved ones show by name. Slow calls: off the UI thread.
/// </summary>
public static class WiFi
{
    private const int AvailableNetworkSize = 628, InterfaceSize = 532;

    /// <summary>Windows' answer when the last list was refused (5: no location access for programs); null if it was given.</summary>
    public static int? LastError { get; private set; }

    /// <summary>Whether this PC has a Wi-Fi adapter.</summary>
    public static bool Present() => WithClient((client, interfaces) => interfaces.Count > 0);

    /// <summary>The networks in reach, connected first, then by signal; one entry per name.</summary>
    public static List<WiFiNetwork> Networks() => WithClient((client, interfaces) =>
    {
        var found = new List<WiFiNetwork>();
        LastError = null;
        foreach (var adapter in interfaces)
        {
            var id = adapter;
            var error = WlanGetAvailableNetworkList(client, ref id, 0, IntPtr.Zero, out var list);
            if (error != 0)
            {
                LastError = error;
                continue;
            }
            try
            {
                var count = Marshal.ReadInt32(list);
                for (var i = 0; i < Math.Min(count, 256); i++) found.Add(ReadNetwork(list + 8 + i * AvailableNetworkSize));
            }
            finally
            {
                WlanFreeMemory(list);
            }
        }
        return Tidy(found);
    }, []);

    /// <summary>One entry per network name: the connected or saved one kept, the strongest signal shown; connected first, then by signal.</summary>
    public static List<WiFiNetwork> Tidy(IEnumerable<WiFiNetwork> networks) => networks
        .Where(n => n.Name.Length > 0 || n.Saved)
        .GroupBy(n => n.Name.Length > 0 ? n.Name : n.Profile)
        .Select(g => g.OrderByDescending(n => n.Connected).ThenByDescending(n => n.Saved).First() with { Signal = g.Max(n => n.Signal) })
        .OrderByDescending(n => n.Connected).ThenByDescending(n => n.Signal)
        .ToList();

    /// <summary>Asks the adapters to look for networks again; what they find is in <see cref="Networks"/> some seconds later.</summary>
    public static void Scan() => WithClient((client, interfaces) =>
    {
        foreach (var adapter in interfaces)
        {
            var id = adapter;
            WlanScan(client, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        return true;
    }, false);

    /// <summary>
    /// Windows' own list of networks, where a new one's password is typed: the taskbar's, which is
    /// Explorer's; without Explorer (HDE as the shell), the Settings page.
    /// </summary>
    public static void OpenWindowsList() =>
        Launch.Open(TrayService.ExplorerTray() != IntPtr.Zero ? "ms-availablenetworks:" : "ms-settings:network-wifi");

    /// <summary>The glyph for a signal of 0 to 100.</summary>
    public static string Glyph(int signal) => signal >= 75 ? "\uE701" : signal >= 50 ? "\uE874" : signal >= 25 ? "\uE873" : "\uE872";

    /// <summary>Connects with a saved profile; false if Windows refused.</summary>
    public static bool Connect(string profile) => WithClient((client, interfaces) =>
    {
        foreach (var adapter in interfaces)
        {
            var id = adapter;
            var parameters = new WLAN_CONNECTION_PARAMETERS { wlanConnectionMode = 0 /* profile */, strProfile = profile, dot11BssType = 1 /* infrastructure */ };
            if (WlanConnect(client, ref id, ref parameters, IntPtr.Zero) == 0) return true;
        }
        return false;
    }, false);

    public static bool Disconnect() => WithClient((client, interfaces) =>
    {
        var done = false;
        foreach (var adapter in interfaces)
        {
            var id = adapter;
            done |= WlanDisconnect(client, ref id, IntPtr.Zero) == 0;
        }
        return done;
    }, false);

    private static WiFiNetwork ReadNetwork(IntPtr at)
    {
        var profile = Marshal.PtrToStringUni(at) ?? "";
        var ssidLength = Math.Clamp(Marshal.ReadInt32(at, 512), 0, 32);
        var ssid = new byte[ssidLength];
        Marshal.Copy(at + 516, ssid, 0, ssidLength);
        var signal = Marshal.ReadInt32(at, 604);
        var secured = Marshal.ReadInt32(at, 608) != 0;
        var flags = Marshal.ReadInt32(at, 620);
        return new WiFiNetwork(Encoding.UTF8.GetString(ssid), profile, Math.Clamp(signal, 0, 100), secured, (flags & 1) != 0, (flags & 2) != 0 || profile.Length > 0);
    }

    private static T WithClient<T>(Func<IntPtr, List<Guid>, T> work, T failed = default!)
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var client) != 0) return failed;
            try
            {
                var interfaces = new List<Guid>();
                if (WlanEnumInterfaces(client, IntPtr.Zero, out var list) == 0)
                {
                    try
                    {
                        var count = Marshal.ReadInt32(list);
                        for (var i = 0; i < Math.Min(count, 16); i++) interfaces.Add(Marshal.PtrToStructure<Guid>(list + 8 + i * InterfaceSize));
                    }
                    finally
                    {
                        WlanFreeMemory(list);
                    }
                }
                return work(client, interfaces);
            }
            finally
            {
                WlanCloseHandle(client, IntPtr.Zero);
            }
        }
        catch (DllNotFoundException)
        {
            return failed; // no Wi-Fi service (Windows Server, some editions)
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_PARAMETERS
    {
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.LPWStr)] public string strProfile;
        public IntPtr pDot11Ssid, pDesiredBssidList;
        public int dot11BssType;
        public uint dwFlags;
    }

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr client);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr client, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern int WlanGetAvailableNetworkList(IntPtr client, ref Guid adapter, uint flags, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern int WlanConnect(IntPtr client, ref Guid adapter, ref WLAN_CONNECTION_PARAMETERS parameters, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanScan(IntPtr client, ref Guid adapter, IntPtr ssid, IntPtr data, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanDisconnect(IntPtr client, ref Guid adapter, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
}
