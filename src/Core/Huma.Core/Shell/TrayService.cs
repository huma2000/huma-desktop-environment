using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>An icon a program put in the notification area, as HUMA last heard of it.</summary>
public sealed record NotificationIcon
{
    /// <summary>What tells it apart now: its GUID, or its window and number.</summary>
    public required string Key { get; init; }
    /// <summary>What tells it apart across restarts (for pinning): its GUID, or its program and number.</summary>
    public required string Identity { get; init; }
    public IntPtr Window { get; init; }
    public uint Id { get; init; }
    public Guid Guid { get; init; }
    /// <summary>The message the program wants its icon's clicks in (0: none).</summary>
    public uint CallbackMessage { get; init; }
    /// <summary>NOTIFYICON_VERSION: 0 (oldest), 3 or 4; how clicks are told.</summary>
    public uint Version { get; init; }
    public ImageSource? Image { get; init; }
    public string Tip { get; init; } = "";
    /// <summary>Version 4: whether the program wants the standard tooltip (else it shows its own popup).</summary>
    public bool ShowTip { get; init; }
    /// <summary>Hidden by the program itself (NIS_HIDDEN).</summary>
    public bool Hidden { get; init; }
    public string? Program { get; init; }
    /// <summary>The order icons came in.</summary>
    public long Order { get; init; }
}

/// <summary>
/// HUMA's notification area: receives what programs tell the tray (<c>Shell_NotifyIcon</c>) and
/// tells them when their icons are clicked.
/// <para>
/// Programs send their icons to the first top-level window of class <c>Shell_TrayWnd</c> they find,
/// normally Explorer's taskbar. HUMA keeps a hidden window of that class in front of Explorer's
/// (checking ten times a second) and passes every message on to Explorer, so its taskbar stays
/// complete and nothing needs undoing when HUMA stops: Explorer's window is found again. Started, it
/// asks every program to add its icons again (the <c>TaskbarCreated</c> broadcast, as when Explorer
/// restarts). Without Explorer, HUMA's window is simply the tray.
/// </para>
/// <para>
/// The window lives on a thread of its own: programs wait for the tray's answer, and HUMA's busy
/// moments on screen never keep them waiting.
/// </para>
/// </summary>
public sealed partial class TrayService : IDisposable
{
    private const string TrayClass = "Shell_TrayWnd", NotifyClass = "TrayNotifyWnd";
    private const uint WM_COPYDATA = 0x4A, WM_COMMAND = 0x111, WM_ACTIVATEAPP = 0x1C, WM_TIMER = 0x113, WM_CLOSE = 0x10,
        WM_DESTROY = 0x2, WM_USER = 0x400, WM_WINDOWPOSCHANGING = 0x46;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETFOCUS = 3, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_STATE = 0x8, NIF_INFO = 0x10, NIF_GUID = 0x20, NIF_SHOWTIP = 0x80;
    private const uint NIS_HIDDEN = 0x1;
    private const uint SMTO_ABORTIFHUNG = 0x2;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;
    private const int TopTimer = 1, CheckTimer = 2, AgainTimer = 3;
    /// <summary>"Is this the tray's data": the first value of what Shell_NotifyIcon sends.</summary>
    public const int Signature = 0x34753423;

    private readonly Dispatcher _ui;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly object _lock = new();
    private readonly Dictionary<string, NotificationIcon> _icons = new();
    private WndProcDelegate? _proc; // kept alive while the window is
    private IntPtr _window, _notify, _explorer;
    /// <summary>Explorer's taskbar when programs were last asked for their icons.</summary>
    private IntPtr _askedOf;
    /// <summary>More than any desktop has: a program adding icons without end is turned down.</summary>
    private const int MostIcons = 512, MostIconsPerWindow = 64;
    /// <summary>The largest Shell_NotifyIcon call read: the signature, the call and NOTIFYICONDATA (956 bytes).</summary>
    private const int MostData = 4096;
    private uint _threadId, _taskbarCreated;
    private bool _broadcasting, _changePending;
    private long _order;

    /// <summary>Icons were added, changed or removed (raised on the UI thread, once per burst).</summary>
    public event Action? Changed;

    /// <summary>A program's balloon (its icon, title, text) while no Explorer shows it (raised on the UI thread).</summary>
    public event Action<NotificationIcon, string, string>? Balloon;

    /// <summary>
    /// Where HUMA shows an icon now, in screen pixels, if it does: programs ask (to place their
    /// popups next to it). Called on the tray's thread; null: Explorer answers.
    /// </summary>
    public Func<string, RECT?>? IconRect { get; set; }

    public TrayService()
    {
        _ui = Dispatcher.CurrentDispatcher;
        _thread = new Thread(Run) { IsBackground = true, Name = "HUMA tray" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Whether HUMA's tray window is there (programs' icons come to it).</summary>
    public bool Running => _window != IntPtr.Zero;

    /// <summary>The icons now, in the order they came.</summary>
    public IReadOnlyList<NotificationIcon> Icons
    {
        get
        {
            lock (_lock) return _icons.Values.OrderBy(i => i.Order).ToList();
        }
    }

    /// <summary>Explorer's taskbar window, if it's there (not HUMA's of the same class).</summary>
    public static IntPtr ExplorerTray()
    {
        for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, TrayClass, null); window != IntPtr.Zero;
             window = FindWindowEx(IntPtr.Zero, window, TrayClass, null))
        {
            GetWindowThreadProcessId(window, out var pid);
            if (pid != Environment.ProcessId) return window;
        }
        return IntPtr.Zero;
    }

    // ------------------------------------------------------------ the window and its thread

    private void Run()
    {
        try
        {
            _threadId = GetCurrentThreadId();
            _proc = WindowProc;
            var instance = Marshal.GetHINSTANCE(typeof(TrayService).Module);
            foreach (var cls in new[] { TrayClass, NotifyClass })
            {
                var wc = new WNDCLASSEX
                {
                    cbSize = Marshal.SizeOf<WNDCLASSEX>(), style = 0x8, lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                    hInstance = instance, lpszClassName = cls,
                };
                if (RegisterClassEx(ref wc) == 0) throw new InvalidOperationException($"Registering {cls} failed ({Marshal.GetLastWin32Error()})");
            }
            _explorer = ExplorerTray();
            const uint WS_POPUP = 0x80000000, WS_CHILD = 0x40000000, WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80;
            _window = CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW, TrayClass, "", WS_POPUP, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (_window == IntPtr.Zero) throw new InvalidOperationException($"Creating the tray window failed ({Marshal.GetLastWin32Error()})");
            // Some programs look for the notification area inside the tray, to place themselves next to it.
            _notify = CreateWindowEx(0, NotifyClass, "", WS_CHILD, 0, 0, 0, 0, _window, IntPtr.Zero, instance, IntPtr.Zero);
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            // Windows keeps messages from programs with fewer rights out, and they stay out: HDE runs with
            // the user's ordinary rights, so only sandboxed programs have fewer.
            _askedOf = _explorer;
            KeepInFront();
            SetTimer(_window, (IntPtr)TopTimer, 100, IntPtr.Zero);
            SetTimer(_window, (IntPtr)CheckTimer, 3000, IntPtr.Zero);
            WatchForeground();
            _ready.Set();
            AskForIcons();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            Log.Error("HUMA's notification area couldn't start", ex);
            _window = IntPtr.Zero;
        }
        finally
        {
            StopWatchingForeground();
            _ready.Set();
            var instance = Marshal.GetHINSTANCE(typeof(TrayService).Module);
            UnregisterClass(NotifyClass, instance);
            UnregisterClass(TrayClass, instance);
        }
    }

    /// <summary>Every program adds its icons again (to HUMA's window, which they find first now).</summary>
    private void AskForIcons()
    {
        if (_taskbarCreated == 0) return;
        _broadcasting = true;
        try
        {
            SendNotifyMessage((IntPtr)0xFFFF, _taskbarCreated, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            _broadcasting = false;
        }
    }

    /// <summary>HUMA's window in front of Explorer's (where programs look first), the same size and place.</summary>
    private void KeepInFront()
    {
        if (FindWindow(TrayClass, null) != _window)
            SetWindowPos(_window, (IntPtr)(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        if (_explorer == IntPtr.Zero || !IsWindow(_explorer)) _explorer = ExplorerTray();
        // Programs find the taskbar's tasks (progress, badges, thumbnail buttons) by a property of the
        // first taskbar window, which is this one: it says what Explorer's says (HDE's reports, when
        // they've taken it, else Explorer's own).
        if (_explorer != IntPtr.Zero && GetProp(_explorer, TaskbandProperty) is var band && band != IntPtr.Zero && GetProp(_window, TaskbandProperty) != band)
            SetProp(_window, TaskbandProperty, band);
        // Programs that read the taskbar's place from its window read the right one.
        if (_explorer != IntPtr.Zero && GetWindowRect(_explorer, out var bar) && GetWindowRect(_window, out var mine)
            && (bar.Left, bar.Top, bar.Right, bar.Bottom) != (mine.Left, mine.Top, mine.Right, mine.Bottom))
        {
            SetWindowPos(_window, IntPtr.Zero, bar.Left, bar.Top, bar.Width, bar.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            var area = FindChild(_explorer, NotifyClass);
            if (area != IntPtr.Zero && GetWindowRect(area, out var r))
                SetWindowPos(_notify, IntPtr.Zero, r.Left - bar.Left, r.Top - bar.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    private const string TaskbandProperty = "TaskbandHWND";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr hwnd, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr hwnd, string name, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr hwnd, string name);

    private static IntPtr FindChild(IntPtr parent, string cls) => FindWindowEx(parent, IntPtr.Zero, cls, null);

    private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case WM_TIMER:
                    switch ((int)wParam)
                    {
                        case TopTimer:
                            KeepInFront();
                            break;
                        case CheckTimer:
                            DropClosed();
                            FollowAppBars();
                            break;
                        case AgainTimer:
                            KillTimer(hwnd, (IntPtr)AgainTimer);
                            AskForIcons();
                            break;
                    }
                    return IntPtr.Zero;
                case WM_WINDOWPOSCHANGING when hwnd == _window:
                    // Shown or hidden by a program that means the taskbar: Explorer's is, HUMA's stays hidden.
                    var flags = (uint)Marshal.ReadInt32(lParam, IntPtr.Size * 2 + 16);
                    if ((flags & (SWP_SHOWWINDOW | SWP_HIDEWINDOW)) != 0)
                    {
                        if (_explorer != IntPtr.Zero) ShowWindowAsync(_explorer, (flags & SWP_SHOWWINDOW) != 0 ? 8 : 0);
                        Marshal.WriteInt32(lParam, IntPtr.Size * 2 + 16, (int)(flags & ~SWP_SHOWWINDOW));
                    }
                    return IntPtr.Zero;
                case WM_CLOSE when hwnd == _window && !_stopping:
                    // Another program's, meant for the taskbar (this window is the first of its class): Explorer's,
                    // not a reason for HDE's notification area to end.
                    if (_explorer != IntPtr.Zero && IsWindow(_explorer)) PostMessage(_explorer, (int)WM_CLOSE, wParam, lParam);
                    return IntPtr.Zero;
                case WM_CLOSE when hwnd == _window:
                    RemoveProp(_window, TaskbandProperty);
                    DestroyWindow(_window);
                    return IntPtr.Zero;
                case WM_DESTROY when hwnd == _window:
                    _window = IntPtr.Zero;
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                case WM_COPYDATA when hwnd == _window:
                    return CopyData(wParam, lParam);
            }
            if (hwnd == _window && msg == _taskbarCreated && _taskbarCreated != 0)
            {
                // Explorer started again: its new taskbar may be in front, and programs added their
                // icons to it. HUMA's goes back in front and asks them again. Only when Explorer's
                // window is a new one: anyone can send this message, and each one asked again
                // would have every program add its icons again.
                if (!_broadcasting && ExplorerTray() is var now && now != IntPtr.Zero && now != _askedOf)
                {
                    _explorer = _askedOf = now;
                    KeepInFront();
                    SetTimer(hwnd, (IntPtr)AgainTimer, 1500, IntPtr.Zero);
                }
                return IntPtr.Zero;
            }
            if (hwnd == _window && (msg >= WM_USER || msg == WM_COMMAND || msg == WM_ACTIVATEAPP)) return Forward(msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            Log.Error($"HUMA's notification area failed handling message 0x{msg:X}", ex);
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>To Explorer's taskbar as it was sent, with Explorer's answer; nothing without it.</summary>
    private IntPtr Forward(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_explorer == IntPtr.Zero || !IsWindow(_explorer)) _explorer = ExplorerTray();
        if (_explorer == IntPtr.Zero) return IntPtr.Zero;
        if (msg == WM_USER + 372)
        {
            // Explorer answers this one by calling back: waiting for it would hang both.
            PostMessage(_explorer, (int)msg, wParam, lParam);
            return IntPtr.Zero;
        }
        return SendMessageTimeout(_explorer, msg, wParam, lParam, SMTO_ABORTIFHUNG, 5000, out var result) != IntPtr.Zero ? result : IntPtr.Zero;
    }

    private IntPtr CopyData(IntPtr wParam, IntPtr lParam)
    {
        var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
        switch ((long)data.dwData)
        {
            case 1 when data.cbData >= 8 && data.lpData != IntPtr.Zero:
            {
                // Only what a call holds is read: the size comes from the sender.
                var bytes = new byte[Math.Min(data.cbData, MostData)];
                Marshal.Copy(data.lpData, bytes, 0, bytes.Length);
                var call = ReadNotify(bytes);
                var mine = call is not null && Apply(call);
                // Explorer's taskbar keeps every icon too. Either keeping it is success for the program.
                var explorers = Forward(WM_COPYDATA, wParam, lParam);
                // A balloon: Explorer shows it while it runs; without Explorer (HDE as the shell) HDE does.
                if (mine && call is { Message: NIM_ADD or NIM_MODIFY, Info.Length: > 0 } && (call.Flags & NIF_INFO) != 0 && _explorer == IntPtr.Zero
                    && FindKey(call.Window, call.Id, (call.Flags & NIF_GUID) != 0 ? call.Guid : Guid.Empty) is { } key)
                {
                    NotificationIcon? icon;
                    lock (_lock) _icons.TryGetValue(key, out icon);
                    if (icon is not null) _ui.BeginInvoke(() => Balloon?.Invoke(icon, call.InfoTitle, call.Info));
                }
                return mine || explorers != IntPtr.Zero ? (IntPtr)1 : IntPtr.Zero;
            }
            case 3 when data.cbData >= 32 && data.lpData != IntPtr.Zero && IconRect is { } where:
            {
                // Shell_NotifyIconGetRect: where an icon is, asked in two halves (1: its top-left corner, 2: its size).
                var bytes = new byte[Math.Min(data.cbData, 64)];
                Marshal.Copy(data.lpData, bytes, 0, bytes.Length);
                if (ReadIdentifier(bytes) is { } asked && FindKey(asked.Window, asked.Id, asked.Guid) is { } key && where(key) is { } r)
                    return asked.Message == 1 ? MakeLong(r.Left, r.Top) : MakeLong(r.Width, r.Height);
                return Forward(WM_COPYDATA, wParam, lParam);
            }
            case 0 when data.cbData >= 52 && data.lpData != IntPtr.Zero:
            {
                // SHAppBarMessage: Explorer's while it runs; without it (HDE as the shell) HDE keeps the app bars.
                if (_explorer == IntPtr.Zero || !IsWindow(_explorer)) _explorer = ExplorerTray();
                if (_explorer != IntPtr.Zero) return Forward(WM_COPYDATA, wParam, lParam);
                var bytes = new byte[Math.Min(data.cbData, 64)];
                Marshal.Copy(data.lpData, bytes, 0, bytes.Length);
                return AppBar(bytes);
            }
            default:
                return Forward(WM_COPYDATA, wParam, lParam);
        }
    }

    private static IntPtr MakeLong(int low, int high) => (IntPtr)(int)(((ushort)(short)high << 16) | (ushort)(short)low);

    // ------------------------------------------------------------ what programs send

    /// <summary>One Shell_NotifyIcon call as it arrives.</summary>
    public sealed record NotifyData(uint Message, IntPtr Window, uint Id, uint Flags, uint CallbackMessage, IntPtr Icon,
        string Tip, uint State, uint StateMask, uint Version, Guid Guid, string Info = "", string InfoTitle = "", uint InfoFlags = 0);

    /// <summary>A Shell_NotifyIcon call (the data of WM_COPYDATA 1); null if it isn't one.</summary>
    public static NotifyData? ReadNotify(byte[] data)
    {
        // The signature, the call (NIM_*), then NOTIFYICONDATA with handles in 32 bits (the same for 32- and 64-bit programs).
        if (data.Length < 8 + 24 || BinaryPrimitives.ReadInt32LittleEndian(data) != Signature) return null;
        const int n = 8; // where NOTIFYICONDATA starts
        var guid = n + 936 + 16 <= data.Length ? new Guid(data.AsSpan(n + 936, 16)) : Guid.Empty;
        return new NotifyData(
            Message: U(data, 4), Window: (IntPtr)(int)U(data, n + 4), Id: U(data, n + 8), Flags: U(data, n + 12),
            CallbackMessage: U(data, n + 16), Icon: (IntPtr)(int)U(data, n + 20), Tip: Text(data, n + 24, 128),
            State: U(data, n + 280), StateMask: U(data, n + 284), Version: U(data, n + 800), Guid: guid,
            Info: Text(data, n + 288, 256), InfoTitle: Text(data, n + 804, 64), InfoFlags: U(data, n + 932));
    }

    private static uint U(byte[] data, int at) => at >= 0 && at + 4 <= data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)) : 0;

    private static string Text(byte[] data, int at, int chars)
    {
        if (at >= data.Length) return "";
        var text = Encoding.Unicode.GetString(data, at, Math.Min(chars * 2, data.Length - at) & ~1);
        var end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }

    /// <summary>Shell_NotifyIconGetRect's question (the data of WM_COPYDATA 3).</summary>
    public sealed record IconQuestion(uint Message, IntPtr Window, uint Id, Guid Guid);

    public static IconQuestion? ReadIdentifier(byte[] data)
    {
        // The signature, which half (1, 2), NOTIFYICONIDENTIFIER's size, padding, then window, number and GUID.
        if (data.Length < 32 || BinaryPrimitives.ReadInt32LittleEndian(data) != Signature) return null;
        return new IconQuestion(U(data, 4), (IntPtr)(int)U(data, 16), U(data, 20), data.Length >= 40 ? new Guid(data.AsSpan(24, 16)) : Guid.Empty);
    }

    private static string KeyOf(IntPtr window, uint id, Guid guid) => guid != Guid.Empty ? guid.ToString("B") : $"{(long)window:X}:{id}";

    private string? FindKey(IntPtr window, uint id, Guid guid)
    {
        var key = KeyOf(window, id, guid);
        lock (_lock) return _icons.ContainsKey(key) ? key : null;
    }

    /// <summary>The call applied to HUMA's icons; whether it worked (as Explorer would answer).</summary>
    private bool Apply(NotifyData call)
    {
        var guid = (call.Flags & NIF_GUID) != 0 ? call.Guid : Guid.Empty;
        var key = KeyOf(call.Window, call.Id, guid);
        bool done;
        lock (_lock)
        {
            _icons.TryGetValue(key, out var icon);
            switch (call.Message)
            {
                case NIM_ADD:
                    if (icon is not null || call.Window == IntPtr.Zero || !IsWindow(call.Window)) return false;
                    if (_icons.Count >= MostIcons || _icons.Values.Count(i => i.Window == call.Window) >= MostIconsPerWindow) return false;
                    var program = ProgramOf(call.Window);
                    icon = new NotificationIcon
                    {
                        Key = key, Window = call.Window, Id = call.Id, Guid = guid, Program = program, Order = ++_order,
                        Identity = guid != Guid.Empty ? guid.ToString("B") : $"{program?.ToLowerInvariant() ?? "?"}|{call.Id}",
                    };
                    _icons[key] = Update(icon, call);
                    done = true;
                    break;
                case NIM_MODIFY:
                    if (icon is null) return false;
                    var changed = Update(icon, call);
                    _icons[key] = changed;
                    // Programs send the same icon and tip again and again (every few seconds, some of them):
                    // nothing to draw again then.
                    if (changed == icon) return true;
                    done = true;
                    break;
                case NIM_DELETE:
                    done = _icons.Remove(key);
                    break;
                case NIM_SETVERSION:
                    if (icon is null || call.Version > 4) return false;
                    _icons[key] = icon with { Version = call.Version };
                    done = true;
                    break;
                case NIM_SETFOCUS:
                    return icon is not null;
                default:
                    return false;
            }
        }
        if (done) Notify();
        return done;
    }

    private static NotificationIcon Update(NotificationIcon icon, NotifyData call)
    {
        if ((call.Flags & NIF_MESSAGE) != 0) icon = icon with { CallbackMessage = call.CallbackMessage };
        if ((call.Flags & NIF_ICON) != 0 && Picture(call.Icon) is var picture && !SamePixels(picture, icon.Image)) icon = icon with { Image = picture };
        if ((call.Flags & NIF_TIP) != 0) icon = icon with { Tip = call.Tip };
        if ((call.Flags & NIF_STATE) != 0 && (call.StateMask & NIS_HIDDEN) != 0) icon = icon with { Hidden = (call.State & NIS_HIDDEN) != 0 };
        return icon with { ShowTip = (call.Flags & NIF_SHOWTIP) != 0 || (icon.ShowTip && (call.Flags & NIF_TIP) == 0) };
    }

    /// <summary>
    /// The program's icon, copied now (it may destroy it once the call returns), frozen to be drawn
    /// on HUMA's UI thread. Tray icons are drawn small: 64 pixels is plenty at any scale.
    /// </summary>
    private static ImageSource? Picture(IntPtr icon) => IconImages.FromHandle(icon, 64);

    /// <summary>Whether two of these pictures show the same pixels (a program sent its icon again).</summary>
    private static bool SamePixels(ImageSource? a, ImageSource? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is not BitmapSource x || b is not BitmapSource y || x.PixelWidth != y.PixelWidth || x.PixelHeight != y.PixelHeight || x.Format != y.Format) return false;
        var stride = (x.PixelWidth * x.Format.BitsPerPixel + 7) / 8;
        var first = new byte[stride * x.PixelHeight];
        var second = new byte[first.Length];
        x.CopyPixels(first, stride, 0);
        y.CopyPixels(second, stride, 0);
        return first.AsSpan().SequenceEqual(second);
    }

    /// <summary>The window's program, asked when its icon is added (a process number alone may be reused).</summary>
    private static string? ProgramOf(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        string? path = null;
        var process = OpenProcess(0x1000, false, pid);
        if (process != IntPtr.Zero)
        {
            var text = new StringBuilder(1024);
            var size = text.Capacity;
            if (QueryFullProcessImageName(process, 0, text, ref size)) path = text.ToString();
            CloseHandle(process);
        }
        return path;
    }

    /// <summary>Icons of programs that closed without removing them go.</summary>
    private void DropClosed()
    {
        bool any;
        lock (_lock)
        {
            var gone = _icons.Where(i => !IsWindow(i.Value.Window)).Select(i => i.Key).ToList();
            foreach (var key in gone) _icons.Remove(key);
            any = gone.Count > 0;        }
        if (any) Notify();
    }

    private void Notify()
    {
        lock (_lock)
        {
            if (_changePending) return;
            _changePending = true;
        }
        _ui.BeginInvoke(DispatcherPriority.Background, () =>
        {
            lock (_lock) _changePending = false;
            Changed?.Invoke();
        });
    }

    // ------------------------------------------------------------ telling programs

    private const uint WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203,
        WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208, WM_CONTEXTMENU = 0x7B;
    private const uint NIN_SELECT = WM_USER, NIN_POPUPOPEN = WM_USER + 6, NIN_POPUPCLOSE = WM_USER + 7;
    private const uint NIN_BALLOONSHOW = WM_USER + 2, NIN_BALLOONHIDE = WM_USER + 3, NIN_BALLOONTIMEOUT = WM_USER + 4, NIN_BALLOONUSERCLICK = WM_USER + 5;

    /// <summary>What happened to an icon on screen (or to its balloon).</summary>
    public enum Click { Left, Right, Middle, Double, Hover, PopupOpen, PopupClose, BalloonShown, BalloonClicked, BalloonTimedOut, BalloonClosed }

    /// <summary>
    /// Tells the program its icon was clicked (at <paramref name="x"/>, <paramref name="y"/>, screen
    /// pixels), the way Explorer tells it, for its version; and lets it come forward to show its window or menu.
    /// </summary>
    public static void Send(NotificationIcon icon, Click click, int x, int y)
    {
        if (icon.CallbackMessage == 0 || !IsWindow(icon.Window)) return;
        GetWindowThreadProcessId(icon.Window, out var pid);
        if (click is Click.Left or Click.Right or Click.Middle or Click.Double or Click.BalloonClicked) AllowSetForegroundWindow(pid);
        var messages = click switch
        {
            Click.Left => icon.Version >= 3 ? new[] { WM_LBUTTONDOWN, WM_LBUTTONUP, NIN_SELECT } : new[] { WM_LBUTTONDOWN, WM_LBUTTONUP },
            Click.Right => icon.Version >= 3 ? new[] { WM_RBUTTONDOWN, WM_RBUTTONUP, WM_CONTEXTMENU } : new[] { WM_RBUTTONDOWN, WM_RBUTTONUP },
            Click.Middle => new[] { WM_MBUTTONDOWN, WM_MBUTTONUP },
            Click.Double => new[] { WM_LBUTTONDBLCLK, WM_LBUTTONUP },
            Click.Hover => new[] { WM_MOUSEMOVE },
            Click.PopupOpen => icon.Version >= 4 ? new[] { NIN_POPUPOPEN } : Array.Empty<uint>(),
            Click.BalloonShown => new[] { NIN_BALLOONSHOW },
            Click.BalloonClicked => new[] { NIN_BALLOONUSERCLICK },
            Click.BalloonTimedOut => new[] { NIN_BALLOONTIMEOUT },
            Click.BalloonClosed => new[] { NIN_BALLOONHIDE },
            _ => icon.Version >= 4 ? new[] { NIN_POPUPCLOSE } : Array.Empty<uint>(),
        };
        foreach (var message in messages)
        {
            var (w, l) = Packed(icon, message, x, y);
            SendNotifyMessage(icon.Window, icon.CallbackMessage, w, l);
        }
    }

    /// <summary>
    /// The callback's parameters: version 4 has the place in wParam and the event and icon number
    /// in lParam; older ones the icon number in wParam and the event in lParam.
    /// </summary>
    public static (IntPtr W, IntPtr L) Packed(NotificationIcon icon, uint message, int x, int y) => icon.Version >= 4
        ? ((IntPtr)(int)(((ushort)(short)y << 16) | (ushort)(short)x), (IntPtr)(int)((icon.Id << 16) | (message & 0xFFFF)))
        : ((IntPtr)(int)icon.Id, (IntPtr)(int)message);

    /// <summary>Set by <see cref="Dispose"/>: the close that follows is HDE's own.</summary>
    private volatile bool _stopping;

    public void Dispose()
    {
        _stopping = true;
        if (_window != IntPtr.Zero) PostMessage(_window, (int)WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        else if (_threadId != 0) PostThreadMessage(_threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    // ------------------------------------------------------------ Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClass(string cls, IntPtr instance);
    [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hwnd, IntPtr id);
    [DllImport("user32.dll")] private static extern bool SendNotifyMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
}
