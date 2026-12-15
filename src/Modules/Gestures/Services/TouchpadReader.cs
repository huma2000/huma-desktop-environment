using System.Runtime.InteropServices;
using System.Windows.Interop;
using Gestures.Models;

namespace Gestures.Services;

/// <summary>
/// Reads precision touchpads' contacts as Windows reports them to programs (raw input of the
/// touchpad's HID collection, digitizer page 0x0D usage 0x05, received in the background too), and
/// hands each finished frame to a <see cref="TouchpadRecognizer"/>. Nothing is kept from Windows:
/// the pointer, scrolling and Windows' own gestures go on as always. A touchpad reports in frames
/// that may span several reports ("hybrid" mode: the first carries the contact count, the rest 0);
/// each finger is a link collection with its tip switch, contact id, X and Y. Only the contacts'
/// positions are read, and none is kept after the frame.
/// </summary>
internal sealed class TouchpadReader : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003, RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICEINFO = 0x2000000B, RIM_TYPEHID = 2;
    private const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100;
    private const ushort PageDigitizer = 0x0D, PageDesktop = 0x01;
    private const ushort UsageTouchpad = 0x05, UsageTip = 0x42, UsageContactId = 0x51, UsageContactCount = 0x54, UsageX = 0x30, UsageY = 0x31;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    private readonly HwndSource _source;
    private readonly Action<int, TouchMotion> _gesture;
    private readonly TouchpadRecognizer _recognizer = new();
    private readonly Dictionary<IntPtr, Device?> _devices = new();
    private byte[] _buffer = new byte[256];

    /// <summary>Whether Windows took the registration (false: no touchpad gestures from HDE).</summary>
    public bool Working { get; }

    /// <param name="gesture">On the UI thread: fingers and motion of each gesture.</param>
    public TouchpadReader(Action<int, TouchMotion> gesture)
    {
        _gesture = gesture;
        _source = new HwndSource(new HwndSourceParameters("HUMA touchpad gestures") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, WindowStyle = 0 });
        _source.AddHook(OnMessage);
        var device = new RAWINPUTDEVICE { UsagePage = PageDigitizer, Usage = UsageTouchpad, Flags = RIDEV_INPUTSINK, Target = _source.Handle };
        Working = RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        if (!Working) Log.Error($"The touchpad's gestures can't be read (error {Marshal.GetLastWin32Error()})");
    }

    /// <summary>How many precision touchpads Windows knows now (their HID collections).</summary>
    public static int Count()
    {
        uint count = 0;
        var entry = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        if (GetRawInputDeviceList(null, ref count, entry) != 0 || count == 0) return 0;
        var list = new RAWINPUTDEVICELIST[count];
        var got = GetRawInputDeviceList(list, ref count, entry);
        if (got == unchecked((uint)-1)) return 0;
        var touchpads = 0;
        var info = new byte[32];
        foreach (var device in list.Take((int)got))
        {
            if (device.Type != RIM_TYPEHID) continue;
            BitConverter.TryWriteBytes(info, info.Length); // cbSize
            uint size = (uint)info.Length;
            if (GetRawInputDeviceInfo(device.Device, RIDI_DEVICEINFO, info, ref size) == unchecked((uint)-1)) continue;
            if (BitConverter.ToUInt16(info, 20) == PageDigitizer && BitConverter.ToUInt16(info, 22) == UsageTouchpad) touchpads++;
        }
        return touchpads;
    }

    public void Dispose()
    {
        if (Working)
        {
            var device = new RAWINPUTDEVICE { UsagePage = PageDigitizer, Usage = UsageTouchpad, Flags = RIDEV_REMOVE, Target = IntPtr.Zero };
            RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        }
        _source.RemoveHook(OnMessage);
        _source.Dispose();
        foreach (var device in _devices.Values)
            if (device is not null) Marshal.FreeHGlobal(device.Preparsed);
        _devices.Clear();
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return IntPtr.Zero;
        try { Read(lParam); }
        catch (Exception ex)
        {
            Log.Error("Reading the touchpad failed", ex);
            _recognizer.Reset();
        }
        return IntPtr.Zero; // DefWindowProc still cleans up after WM_INPUT
    }

    private void Read(IntPtr handle)
    {
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(handle, RID_INPUT, null, ref size, headerSize) != 0 || size == 0) return;
        if (_buffer.Length < size) _buffer = new byte[Math.Max(size, _buffer.Length * 2)];
        if (GetRawInputData(handle, RID_INPUT, _buffer, ref size, headerSize) != size) return;
        var header = MemoryMarshal.Read<RAWINPUTHEADER>(_buffer);
        if (header.Type != RIM_TYPEHID || Find(header.Device) is not { } device) return;
        var reportSize = BitConverter.ToInt32(_buffer, (int)headerSize);
        var count = BitConverter.ToInt32(_buffer, (int)headerSize + 4);
        if (reportSize <= 0 || count <= 0 || headerSize + 8 + (long)reportSize * count > size) return;
        var report = new byte[reportSize];
        for (var i = 0; i < count; i++)
        {
            Buffer.BlockCopy(_buffer, (int)headerSize + 8 + i * reportSize, report, 0, reportSize);
            if (device.Add(report) is { } frame && _recognizer.Frame(frame, Environment.TickCount64) is { } gesture)
                _gesture(gesture.Fingers, gesture.Motion);
        }
    }

    /// <summary>The touchpad's layout, read once per device; null if it isn't one HDE can read.</summary>
    private Device? Find(IntPtr handle)
    {
        if (_devices.TryGetValue(handle, out var known)) return known;
        var device = Device.Open(handle);
        _devices[handle] = device;
        return device;
    }

    /// <summary>One touchpad: where its fingers are in its reports, and the frame being put together.</summary>
    private sealed class Device
    {
        public IntPtr Preparsed { get; private init; }
        private ushort _countLink;
        private bool _hasCount;
        private readonly List<Finger> _fingers = new();
        private readonly List<TouchpadRecognizer.Contact> _frame = new();
        private int _expected, _received;
        private readonly ushort[] _usages = new ushort[16];

        private sealed record Finger(ushort Link, double MinX, double SpanX, double MinY, double SpanY, double ScaleX, double ScaleY);

        public static Device? Open(IntPtr handle)
        {
            uint size = 0;
            GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
            if (size == 0) return null;
            var data = Marshal.AllocHGlobal((int)size);
            var device = new Device { Preparsed = data };
            if (GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, data, ref size) == unchecked((uint)-1) || !device.Layout())
            {
                Marshal.FreeHGlobal(data);
                return null;
            }
            return device;
        }

        private bool Layout()
        {
            if (HidP_GetCaps(Preparsed, out var caps) != HIDP_STATUS_SUCCESS || caps.NumberInputValueCaps == 0) return false;
            var length = caps.NumberInputValueCaps;
            var values = new HIDP_VALUE_CAPS[length];
            if (HidP_GetValueCaps(0 /* HidP_Input */, values, ref length, Preparsed) != HIDP_STATUS_SUCCESS) return false;
            var xs = new Dictionary<ushort, HIDP_VALUE_CAPS>();
            var ys = new Dictionary<ushort, HIDP_VALUE_CAPS>();
            foreach (var cap in values.Take(length))
            {
                if (cap.UsagePage == PageDesktop && cap.Has(UsageX)) xs[cap.LinkCollection] = cap;
                else if (cap.UsagePage == PageDesktop && cap.Has(UsageY)) ys[cap.LinkCollection] = cap;
                else if (cap.UsagePage == PageDigitizer && cap.Has(UsageContactCount))
                {
                    _countLink = cap.LinkCollection;
                    _hasCount = true;
                }
            }
            foreach (var (link, x) in xs.OrderBy(p => p.Key))
            {
                if (!ys.TryGetValue(link, out var y) || x.LogicalMax <= x.LogicalMin || y.LogicalMax <= y.LogicalMin) continue;
                // The pad's size, if it says: positions become shares of its longer side.
                double width = x.PhysicalMax - x.PhysicalMin, height = y.PhysicalMax - y.PhysicalMin;
                if (width <= 0 || height <= 0) width = height = 1;
                var longer = Math.Max(width, height);
                _fingers.Add(new Finger(link, x.LogicalMin, x.LogicalMax - x.LogicalMin, y.LogicalMin, y.LogicalMax - y.LogicalMin, width / longer, height / longer));
            }
            return _fingers.Count > 0;
        }

        /// <summary>One report; the fingers touching when it finishes a frame.</summary>
        public IReadOnlyList<TouchpadRecognizer.Contact>? Add(byte[] report)
        {
            var length = (uint)report.Length;
            var count = 0;
            if (_hasCount && HidP_GetUsageValue(0, PageDigitizer, _countLink, UsageContactCount, out var value, Preparsed, report, length) == HIDP_STATUS_SUCCESS)
                count = (int)value;
            else if (!_hasCount) count = _fingers.Count; // every report a whole frame
            if (count > 0)
            {
                _expected = count;
                _received = 0;
                _frame.Clear();
            }
            else if (_received >= _expected) return null; // a report outside any frame
            foreach (var finger in _fingers)
            {
                if (_received >= _expected) break;
                _received++;
                if (!Touching(finger.Link, report)) continue;
                if (HidP_GetUsageValue(0, PageDigitizer, finger.Link, UsageContactId, out var id, Preparsed, report, length) != HIDP_STATUS_SUCCESS) id = finger.Link;
                if (HidP_GetUsageValue(0, PageDesktop, finger.Link, UsageX, out var x, Preparsed, report, length) != HIDP_STATUS_SUCCESS
                    || HidP_GetUsageValue(0, PageDesktop, finger.Link, UsageY, out var y, Preparsed, report, length) != HIDP_STATUS_SUCCESS) continue;
                _frame.Add(new TouchpadRecognizer.Contact((int)id,
                    (x - finger.MinX) / finger.SpanX * finger.ScaleX,
                    (y - finger.MinY) / finger.SpanY * finger.ScaleY));
            }
            return _received >= _expected ? _frame : null;
        }

        private bool Touching(ushort link, byte[] report)
        {
            uint length = (uint)_usages.Length;
            if (HidP_GetUsages(0, PageDigitizer, link, _usages, ref length, Preparsed, report, (uint)report.Length) != HIDP_STATUS_SUCCESS) return false;
            for (var i = 0; i < length; i++)
                if (_usages[i] == UsageTip) return true;
            return false;
        }
    }

    // ------------------------------------------------------------ Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr Device;
        public uint Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct HIDP_VALUE_CAPS
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(40)] public int LogicalMin;
        [FieldOffset(44)] public int LogicalMax;
        [FieldOffset(48)] public int PhysicalMin;
        [FieldOffset(52)] public int PhysicalMax;
        [FieldOffset(56)] public ushort UsageMin; // NotRange.Usage when not a range
        [FieldOffset(58)] public ushort UsageMax;

        public readonly bool Has(ushort usage) => IsRange != 0 ? usage >= UsageMin && usage <= UsageMax : usage == UsageMin;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, byte[]? data, ref uint size, uint headerSize);

    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[]? list, ref uint count, uint size);

    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, byte[] data, ref uint size);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);

    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(int reportType, [Out] HIDP_VALUE_CAPS[] caps, ref ushort length, IntPtr preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort link, ushort usage, out uint value, IntPtr preparsed, byte[] report, uint length);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort link, [Out] ushort[] usages, ref uint length, IntPtr preparsed, byte[] report, uint length2);
}
