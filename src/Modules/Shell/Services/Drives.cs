using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Shell.Services;

/// <summary>
/// Drives plugged in and ejected without Explorer (v0.34): AutoPlay is Explorer's, so with no
/// Explorer nothing happens when a USB drive or a disc arrives. HDE watches for new volumes
/// (Windows broadcasts them to every top-level window) and does what the user chose in
/// Settings → Bluetooth &amp; devices → AutoPlay for removable drives: opens the folder, does
/// nothing, or asks with a pop-up offering to open or eject it. Ejecting asks Windows to eject the
/// drive's device, which first asks every program to let go (as *Safely remove hardware* does).
/// </summary>
public static class Drives
{
    public enum Choice { Ask, OpenFolder, Nothing }

    private static HwndSource? _window;
    private static Dispatcher? _ui;

    public static void Start(Dispatcher ui)
    {
        if (_window is not null) return;
        _ui = ui;
        // A top-level window (hidden, never shown): the volume broadcast skips message-only windows.
        _window = new HwndSource(new HwndSourceParameters("HUMA drives") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */ });
        _window.AddHook(Hook);
    }

    public static void Stop()
    {
        _window?.Dispose();
        _window = null;
        DrivePopup.CloseAll();
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DEVICECHANGE = 0x0219, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004, DBT_DEVTYP_VOLUME = 2, DBTF_NET = 2;
        if (msg != WM_DEVICECHANGE || lParam == IntPtr.Zero) return IntPtr.Zero;
        var arrived = wParam.ToInt64() == DBT_DEVICEARRIVAL;
        if (!arrived && wParam.ToInt64() != DBT_DEVICEREMOVECOMPLETE) return IntPtr.Zero;
        if (Marshal.ReadInt32(lParam, 4) != DBT_DEVTYP_VOLUME) return IntPtr.Zero;
        var units = (uint)Marshal.ReadInt32(lParam, 12);
        var flags = (ushort)Marshal.ReadInt16(lParam, 16);
        if ((flags & DBTF_NET) != 0) return IntPtr.Zero; // network drives aren't plugged in
        foreach (var letter in Letters(units))
        {
            if (arrived) _ui?.BeginInvoke(() => Arrived(letter));
            else _ui?.BeginInvoke(() => DrivePopup.Close(letter));
        }
        return IntPtr.Zero;
    }

    /// <summary>The drive letters in a volume broadcast's mask (bit 0 is A).</summary>
    public static IEnumerable<char> Letters(uint units)
    {
        for (var i = 0; i < 26; i++)
            if ((units & (1u << i)) != 0) yield return (char)('A' + i);
    }

    private static void Arrived(char letter)
    {
        var root = $"{letter}:\\";
        DriveInfo drive;
        try
        {
            drive = new DriveInfo(root);
            if (drive.DriveType is not (DriveType.Removable or DriveType.CDRom or DriveType.Fixed)) return;
            // A fixed disk counts only when it's plugged in (a USB hard disk), not a partition appearing.
            if (drive.DriveType == DriveType.Fixed && !Removable(letter)) return;
        }
        catch (ArgumentException)
        {
            return;
        }
        switch (ChoiceFor(Read("DisableAutoplay") is 1, Read(@"UserChosenExecuteHandlers\StorageOnArrival") as string))
        {
            case Choice.OpenFolder:
                Launch.Explorer(root);
                break;
            case Choice.Ask:
                DrivePopup.Show(letter, NameOf(drive));
                break;
        }
    }

    /// <summary>What to do with a new drive, from Windows' AutoPlay settings. Handlers of other programs can't be run without Explorer: HDE asks instead.</summary>
    public static Choice ChoiceFor(bool autoplayOff, string? handler) => autoplayOff ? Choice.Nothing : handler switch
    {
        "MSOpenFolder" => Choice.OpenFolder,
        "MSTakeNoAction" => Choice.Nothing,
        _ => Choice.Ask,
    };

    private static object? Read(string value)
    {
        var at = value.LastIndexOf('\\');
        var path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers" + (at < 0 ? "" : "\\" + value[..at]);
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(at < 0 ? value : value[(at + 1)..]);
    }

    /// <summary>"Label (E:)", or "USB drive (E:)" / "Disc (E:)" for one with no label.</summary>
    public static string NameOf(DriveInfo drive)
    {
        var letter = drive.Name[0];
        string label;
        try { label = drive.IsReady ? drive.VolumeLabel : ""; }
        catch (IOException) { label = ""; }
        if (label.Length == 0) label = Loc.Get(drive.DriveType == DriveType.CDRom ? "ShellDriveDisc" : "ShellDriveUsb");
        return $"{label} ({letter}:)";
    }

    /// <summary>The drive is on a bus it can be unplugged from (USB, FireWire, SD), or its media can be taken out.</summary>
    private static bool Removable(char letter)
    {
        using var volume = Open(letter);
        if (volume is null) return false;
        // IOCTL_STORAGE_QUERY_PROPERTY, StorageDeviceProperty: STORAGE_DEVICE_DESCRIPTOR's RemovableMedia@10 and BusType@28.
        var query = new byte[12];
        var answer = new byte[1024];
        if (!DeviceIoControl(volume, 0x2D1400, query, query.Length, answer, answer.Length, out _, IntPtr.Zero)) return false;
        var bus = BitConverter.ToInt32(answer, 28);
        return answer[10] != 0 || bus is 7 /* USB */ or 4 /* 1394 */ or 12 /* SD */ or 13 /* MMC */;
    }

    /// <summary>
    /// Asks Windows to eject the drive: a disc's tray opens; a USB drive's device is ejected, once
    /// every program has let go of it. Null when it can be removed, else what's using it (or "").
    /// </summary>
    public static string? Eject(char letter)
    {
        using var volume = Open(letter);
        if (volume is null) return "";
        var number = new byte[12]; // STORAGE_DEVICE_NUMBER: DeviceType, DeviceNumber, PartitionNumber
        if (!DeviceIoControl(volume, 0x2D1080 /* IOCTL_STORAGE_GET_DEVICE_NUMBER */, null, 0, number, number.Length, out _, IntPtr.Zero)) return "";
        var type = BitConverter.ToInt32(number, 0);
        var device = BitConverter.ToInt32(number, 4);
        var instance = DeviceOf(type == 2 /* FILE_DEVICE_CD_ROM */ ? CdRomInterface : DiskInterface, device);
        if (instance == 0) return "";
        // The disk's parent is what's plugged in (the USB storage device); a disc drive ejects its own tray.
        var target = type != 2 && CM_Get_Parent(out var parent, instance, 0) == 0 ? parent : instance;
        var veto = new char[260];
        var result = CM_Request_Device_EjectW(target, out var vetoType, veto, veto.Length, 0);
        if (result == 0 && vetoType == 0) return null;
        var by = new string(veto).TrimEnd('\0');
        return by;
    }

    private static readonly Guid DiskInterface = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");
    private static readonly Guid CdRomInterface = new("53f56308-b6bf-11d0-94f2-00a0c91efb8b");

    /// <summary>The device instance of the disk (or disc drive) with this storage number.</summary>
    private static uint DeviceOf(Guid kind, int number)
    {
        var set = SetupDiGetClassDevsW(ref kind, null, IntPtr.Zero, 0x12 /* DIGCF_PRESENT | DIGCF_DEVICEINTERFACE */);
        if (set == new IntPtr(-1)) return 0;
        try
        {
            for (uint i = 0; ; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref kind, i, ref data)) return 0;
                var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var size, ref info);
                if (size == 0) continue;
                var detail = Marshal.AllocHGlobal((int)size);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6); // SP_DEVICE_INTERFACE_DETAIL_DATA_W's cbSize
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out _, ref info)) continue;
                    var path = Marshal.PtrToStringUni(detail + 4);
                    if (path is null) continue;
                    using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
                    if (handle.IsInvalid) continue;
                    var found = new byte[12];
                    if (DeviceIoControl(handle, 0x2D1080, null, 0, found, found.Length, out _, IntPtr.Zero) && BitConverter.ToInt32(found, 4) == number)
                        return info.DevInst;
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    /// <summary>The volume opened for questions only (no reading, so a busy drive opens too).</summary>
    private static Microsoft.Win32.SafeHandles.SafeFileHandle? Open(char letter)
    {
        var handle = CreateFileW($"\\\\.\\{letter}:", 0, 3 /* FILE_SHARE_READ | FILE_SHARE_WRITE */, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid kind, string? enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid kind, uint index, ref SP_DEVICE_INTERFACE_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint size, out uint required, ref SP_DEVINFO_DATA info);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint instance, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Request_Device_EjectW(uint instance, out int vetoType, char[] vetoName, int vetoLength, uint flags);
}

/// <summary>A drive just plugged in, in the main screen's corner: open its folder, or eject it. Goes after a while, or when the drive does.</summary>
public sealed class DrivePopup : Window
{
    private static readonly List<DrivePopup> Shown = new();
    private readonly char _letter;
    private readonly string _name;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly TextBlock _text;
    private readonly StackPanel _buttons;

    public static void Show(char letter, string name)
    {
        Close(letter);
        var popup = new DrivePopup(letter, name);
        Shown.Add(popup);
        popup.Show();
        Arrange();
    }

    public static void Close(char letter)
    {
        foreach (var popup in Shown.Where(p => p._letter == letter).ToList()) popup.End();
    }

    public static void CloseAll()
    {
        foreach (var popup in Shown.ToList()) popup.End();
    }

    private DrivePopup(char letter, string name)
    {
        _letter = letter;
        _name = name;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 340;
        SizeToContent = SizeToContent.Height;
        Title = name;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Huma.Core;component/Themes/Controls.xaml") }); // buttons, boxes and sliders in the theme's colors, not Windows' light ones

        var stack = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        _text = new TextBlock { Text = Loc.Format("ShellDriveConnected", name), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        head.Children.Add(_text);
        stack.Children.Add(head);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _buttons.Children.Add(Button("ShellDriveOpen", () =>
        {
            Launch.Explorer($"{letter}:\\");
            End();
        }));
        _buttons.Children.Add(Button("ShellDriveEject", EjectNow));
        _buttons.Children.Add(Button("ShellNoteClose", End));
        stack.Children.Add(_buttons);

        var card = new Border { Padding = new Thickness(14, 12, 12, 12), BorderThickness = new Thickness(1), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        card.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        card.SetResourceReference(TextElement.ForegroundProperty, "Huma.MenuForeground");
        Content = new Border { Margin = new Thickness(8), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.35 }, Child = card };

        _timer.Tick += (_, _) => End();
        _timer.Start();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
        SizeChanged += (_, _) => Arrange();
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = Loc.Get(text), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
        button.Click += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        return button;
    }

    private async void EjectNow()
    {
        _buttons.IsEnabled = false;
        _timer.Stop();
        var letter = _letter;
        // Windows asks each program to let go first, which can take a few seconds.
        var veto = await Task.Run(() => Drives.Eject(letter));
        _text.Text = veto is null ? Loc.Format("ShellDriveEjected", _name)
            : veto.Length > 0 ? Loc.Format("ShellDriveBusy", _name)
            : Loc.Format("ShellDriveEjectFailed", _name);
        _buttons.IsEnabled = true;
        if (veto is null) _buttons.Children.RemoveRange(0, 2); // only Close is left
        _timer.Start();
    }

    private void End()
    {
        _timer.Stop();
        if (!Shown.Remove(this)) return;
        Close();
        Arrange();
    }

    private static void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 4;
        for (var i = Shown.Count - 1; i >= 0; i--)
        {
            var popup = Shown[i];
            popup.Left = area.Right - popup.Width - 4;
            popup.Top = bottom - popup.ActualHeight;
            bottom = popup.Top;
        }
    }
}
