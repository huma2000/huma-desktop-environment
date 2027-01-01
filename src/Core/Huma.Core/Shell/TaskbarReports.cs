using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Huma.Core.Native.NativeMethods;

namespace Huma.Core.Native;

/// <summary>How a window's progress looks (the taskbar's TBPFLAG values).</summary>
public enum TaskbarProgressState { None = 0, Indeterminate = 1, Normal = 2, Error = 4, Paused = 8 }

/// <summary>A window's progress: how it looks and how far it is (0 to 1).</summary>
public sealed record TaskbarProgress(TaskbarProgressState State, double Value);

/// <summary>A button a program puts under its window's preview (ITaskbarList3::ThumbBarAddButtons): its number, icon, tip and THBF_* flags.</summary>
public sealed record TaskbarThumbButton(uint Id, ImageSource? Icon, string Tip, uint Flags)
{
    public bool Disabled => (Flags & 0x1) != 0;
    public bool DismissOnClick => (Flags & 0x2) != 0;
    public bool NoBackground => (Flags & 0x4) != 0;
    public bool Hidden => (Flags & 0x8) != 0;
    public bool NonInteractive => (Flags & 0x10) != 0;
}

/// <summary>
/// What programs tell the taskbar about their windows: progress (a download, a copy) and badges
/// (the small icon over a button). Programs send it to the window Explorer names in its taskbar's
/// "TaskbandHWND" property; HUMA puts its own window there, keeps what it reads and passes every
/// message on to Explorer, whose taskbar keeps working as before.
/// <para>
/// A program reads the property when it gets ready to talk to the taskbar and keeps the answer, so
/// only what it gets ready from now on comes here. When HUMA stops it puts Explorer's window back;
/// if HUMA was stopped abruptly, the next start finds Explorer's window again.
/// </para>
/// </summary>
public sealed class TaskbarReports : IDisposable
{
    private const int WM_USER = 0x400;
    private const int SetProgressValue = WM_USER + 64, SetProgressState = WM_USER + 65, SetOverlayIcon = WM_USER + 79;
    private const int ThumbBarAddButtons = WM_USER + 76, ThumbBarUpdateButtons = WM_USER + 77;
    /// <summary>Windows allows seven buttons; each is THUMBBUTTON with a 32-bit icon handle: mask, id, bitmap, icon, a 260-character tip, flags.</summary>
    public const int MostButtons = 7, ButtonSize = 16 + 520 + 4;
    /// <summary>The messages ITaskbarList sends (WM_USER+50 to +99): all passed on to Explorer.</summary>
    private const int FirstMessage = WM_USER + 50, LastMessage = WM_USER + 99;
    private const string Property = "TaskbandHWND";
    private const uint SMTO_ABORTIFHUNG = 0x2;

    private static TaskbarReports? _current;
    private HwndSource? _window;
    private IntPtr _tray, _explorer;
    private readonly uint _taskbarCreated;
    private readonly Dictionary<IntPtr, TaskbarProgress> _progress = new();
    private readonly Dictionary<IntPtr, ImageSource> _badges = new();
    private readonly Dictionary<IntPtr, List<TaskbarThumbButton>> _buttons = new();
    private System.Windows.Threading.DispatcherTimer? _retake;
    private long _lastError = -60_000;

    /// <summary>The one running (docks start it when asked to show programs' progress); null otherwise.</summary>
    public static TaskbarReports? Current => _current;

    /// <summary>A window's progress, badge or preview buttons changed (raised on the UI thread).</summary>
    public event Action<IntPtr>? Changed;

    public TaskbarReports()
    {
        _window = new HwndSource(new HwndSourceParameters("HUMA taskbar reports")
        {
            WindowStyle = unchecked((int)0x80000000), // a popup, never shown
            ExtendedWindowStyle = (int)WS_EX_TOOLWINDOW,
            Width = 0, Height = 0,
        });
        _window.AddHook(OnMessage);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        // Windows keeps messages from programs with fewer rights out, and they stay out: sandboxed ones
        // don't reach Explorer through HDE, which always runs with the user's ordinary rights.
        Take();
        if (_current is null)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => _current?.GiveBack();
            AppDomain.CurrentDomain.UnhandledException += (_, _) => _current?.GiveBack();
        }
        _current = this;
    }

    /// <summary>Whether programs' messages come here now (false: there's no Explorer taskbar to pass them on to).</summary>
    public bool Receiving => _window is not null && _tray != IntPtr.Zero && GetProp(_tray, Property) == _window.Handle;

    /// <summary>The window's progress; null if it shows none.</summary>
    public TaskbarProgress? Progress(IntPtr window) =>
        _progress.TryGetValue(window, out var progress) && progress.State != TaskbarProgressState.None ? progress : null;

    /// <summary>The window's badge; null if it has none.</summary>
    public ImageSource? Badge(IntPtr window) => _badges.GetValueOrDefault(window);

    /// <summary>The buttons the window's program put under its preview (hidden ones left out); empty if none.</summary>
    public IReadOnlyList<TaskbarThumbButton> Buttons(IntPtr window) =>
        _buttons.TryGetValue(window, out var buttons) ? buttons.Where(b => !b.Hidden).ToList() : [];

    /// <summary>A preview button clicked: the program is told as Explorer tells it (WM_COMMAND with THBN_CLICKED and the button's number).</summary>
    public static void Click(IntPtr window, uint id)
    {
        GetWindowThreadProcessId(window, out var pid);
        AllowSetForegroundWindow(pid);
        PostMessage(window, 0x111 /* WM_COMMAND */, (IntPtr)((0x1800 << 16) | (int)(id & 0xFFFF)), IntPtr.Zero);
    }

    /// <summary>One raw THUMBBUTTON (32-bit icon handle) as programs send it.</summary>
    public readonly record struct RawButton(uint Mask, uint Id, uint Bitmap, IntPtr Icon, string Tip, uint Flags);

    /// <summary>The buttons in a ThumbBarAddButtons/UpdateButtons block: their count, then each THUMBBUTTON. At most seven; null if it isn't one.</summary>
    public static List<RawButton>? ReadButtons(byte[] data)
    {
        if (data.Length < 4) return null;
        var count = BitConverter.ToInt32(data, 0);
        if (count is < 0 or > MostButtons || data.Length < 4 + count * ButtonSize) return null;
        var buttons = new List<RawButton>(count);
        for (var i = 0; i < count; i++)
        {
            var at = 4 + i * ButtonSize;
            var tip = System.Text.Encoding.Unicode.GetString(data, at + 16, 520);
            var end = tip.IndexOf('\0');
            buttons.Add(new RawButton(BitConverter.ToUInt32(data, at), BitConverter.ToUInt32(data, at + 4), BitConverter.ToUInt32(data, at + 8),
                (IntPtr)BitConverter.ToInt32(data, at + 12), end >= 0 ? tip[..end] : tip, BitConverter.ToUInt32(data, at + 16 + 520)));
        }
        return buttons;
    }

    /// <summary>What the buttons become: added ones replace the list; updated ones change only what their mask names (THB_ICON 2, THB_TOOLTIP 4, THB_FLAGS 8).</summary>
    public static List<TaskbarThumbButton> Merge(IReadOnlyList<TaskbarThumbButton> before, IReadOnlyList<RawButton> raw, bool adding, Func<IntPtr, ImageSource?> icon)
    {
        if (adding) return raw.Select(b => new TaskbarThumbButton(b.Id, (b.Mask & 2) != 0 && b.Icon != IntPtr.Zero ? icon(b.Icon) : null, (b.Mask & 4) != 0 ? b.Tip : "", (b.Mask & 8) != 0 ? b.Flags : 0)).ToList();
        var now = before.ToList();
        foreach (var b in raw)
        {
            var i = now.FindIndex(x => x.Id == b.Id);
            if (i < 0) continue;
            var x = now[i];
            now[i] = x with
            {
                Icon = (b.Mask & 2) != 0 ? (b.Icon != IntPtr.Zero ? icon(b.Icon) : null) : x.Icon,
                Tip = (b.Mask & 4) != 0 ? b.Tip : x.Tip,
                Flags = (b.Mask & 8) != 0 ? b.Flags : x.Flags,
            };
        }
        return now;
    }

    /// <summary>Puts HUMA's window in the taskbar's property, remembering Explorer's to pass messages on to.</summary>
    private void Take()
    {
        if (_window is null) return;
        _tray = TrayService.ExplorerTray(); // not HUMA's own window of that class
        if (_tray == IntPtr.Zero)
        {
            // No Explorer (HDE as the shell, v0.32): HDE's own tray window is the taskbar programs
            // find, so the property goes there and the reports stop here. Its window starts after
            // this one, and says so with TaskbarCreated, which brings this back.
            var own = FindWindow("Shell_TrayWnd", null);
            if (own == IntPtr.Zero || !Ours(own)) return;
            _tray = own;
            _explorer = IntPtr.Zero;
            if (GetProp(_tray, Property) != _window.Handle && !SetProp(_tray, Property, _window.Handle))
                Log.Error("Windows didn't let HUMA receive programs' progress and badges");
            return;
        }
        var current = GetProp(_tray, Property);
        if (current == _window.Handle) return;
        // A window gone (HUMA stopped abruptly before) isn't Explorer's: its own is found instead.
        _explorer = current != IntPtr.Zero && IsWindow(current) && !Ours(current) ? current : FindChild(_tray, "MSTaskSwWClass", 4);
        if (_explorer == IntPtr.Zero)
        {
            Log.Error("Explorer's taskbar wasn't found: programs' progress and badges can't be shown");
            return;
        }
        if (!SetProp(_tray, Property, _window.Handle)) Log.Error("Windows didn't let HUMA receive programs' progress and badges");
    }

    /// <summary>Explorer's window back in its property (if HUMA's is still there).</summary>
    private void GiveBack()
    {
        if (_window is null || _tray == IntPtr.Zero || !IsWindow(_tray)) return;
        if (GetProp(_tray, Property) == _window.Handle && _explorer != IntPtr.Zero && IsWindow(_explorer))
            SetProp(_tray, Property, _explorer);
    }

    private static bool Ours(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid == Environment.ProcessId;
    }

    /// <summary>A window of <paramref name="cls"/> among <paramref name="parent"/>'s, up to <paramref name="depth"/> levels down.</summary>
    private static IntPtr FindChild(IntPtr parent, string cls, int depth)
    {
        var direct = FindWindowEx(parent, IntPtr.Zero, cls, null);
        if (direct != IntPtr.Zero || depth <= 1) return direct;
        for (var child = FindWindowEx(parent, IntPtr.Zero, null, null); child != IntPtr.Zero; child = FindWindowEx(parent, child, null, null))
            if (FindChild(child, cls, depth - 1) is var found && found != IntPtr.Zero) return found;
        return IntPtr.Zero;
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
        {
            // Explorer started again: a new taskbar, with its own property, once it's ready.
            // One look however many arrive (anyone can send it).
            if (_retake is null)
            {
                _retake = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _retake.Tick += (_, _) =>
                {
                    _retake.Stop();
                    // Still HUMA's: on Explorer's taskbar, or on HUMA's own while there's no Explorer.
                    var explorer = TrayService.ExplorerTray();
                    if (Receiving && IsWindow(_tray) && (Ours(_tray) ? explorer == IntPtr.Zero : explorer == _tray)) return;
                    _explorer = IntPtr.Zero;
                    Take();
                };
            }
            if (!_retake.IsEnabled) _retake.Start();
            return IntPtr.Zero;
        }
        if (msg < FirstMessage || msg > LastMessage) return IntPtr.Zero;
        handled = true;
        if (msg is ThumbBarAddButtons or ThumbBarUpdateButtons)
        {
            try
            {
                return ThumbButtons(msg, wParam, lParam);
            }
            catch (Exception ex)
            {
                Log.Error("Reading a program's preview buttons failed", ex);
                return IntPtr.Zero;
            }
        }
        try
        {
            Read(msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            // Once a minute at most: any program can send these.
            if (Environment.TickCount64 - _lastError > 60_000)
            {
                _lastError = Environment.TickCount64;
                Log.Error("Reading a program's message to the taskbar failed", ex);
            }
        }
        // Explorer gets it as it was meant: sent (the program waits for the answer) or posted.
        if (_explorer == IntPtr.Zero || !IsWindow(_explorer)) return IntPtr.Zero;
        if (InSendMessage())
        {
            SendMessageTimeout(_explorer, (uint)msg, wParam, lParam, SMTO_ABORTIFHUNG, 1000, out var result);
            return result;
        }
        PostMessage(_explorer, msg, wParam, lParam);
        return IntPtr.Zero;
    }

    /// <summary>
    /// The buttons arrive in shared memory: the handle is the program's, valid in its process, and
    /// <c>SHLockShared</c> with its process ID borrows it for the moment. The program frees it once
    /// the message returns, so the message goes on to Explorer unchanged, and Explorer reads it the
    /// same way. Nothing here closes it.
    /// </summary>
    private IntPtr ThumbButtons(int msg, IntPtr window, IntPtr shared)
    {
        GetWindowThreadProcessId(window, out var pid);
        byte[]? bytes = null;
        var view = Readable(shared, pid) ? SHLockShared(shared, pid) : IntPtr.Zero;
        if (view != IntPtr.Zero)
        {
            try
            {
                // No more than the block holds, whatever its count says.
                var size = VirtualQuery(view, out var info, (UIntPtr)Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()) != UIntPtr.Zero
                    ? (long)info.RegionSize - (long)view + (long)info.BaseAddress : 0;
                bytes = new byte[(int)Math.Clamp(size, 0, 4 + MostButtons * ButtonSize)];
                Marshal.Copy(view, bytes, 0, bytes.Length);
            }
            finally
            {
                SHUnlockShared(view);
            }
        }
        if (bytes is not null && IsWindow(window) && ReadButtons(bytes) is { } raw)
        {
            _buttons[window] = Merge(_buttons.GetValueOrDefault(window) ?? [], raw, msg == ThumbBarAddButtons, icon => IconImages.FromHandle(icon, 32));
            Forget();
            Changed?.Invoke(window);
        }
        var result = IntPtr.Zero;
        if (_explorer != IntPtr.Zero && IsWindow(_explorer)) SendMessageTimeout(_explorer, (uint)msg, window, shared, SMTO_ABORTIFHUNG, 1000, out result);
        return result;
    }

    /// <summary>
    /// Whether the memory a program names can be read without ending HDE: as the app bars' (see
    /// TrayService.RealMemory), a global atom, or a handle of the sender's to memory that's really there
    /// (not only set aside, nor a file's). Never with HDE's own process ID.
    /// </summary>
    private static bool Readable(IntPtr shared, uint pid)
    {
        if ((long)shared is >= 0xC000 and <= 0xFFFF && GlobalGetAtomNameW((ushort)shared, new char[256], 256) > 0) return true;
        if (shared == IntPtr.Zero || pid == 0 || pid == Environment.ProcessId) return false;
        var process = OpenProcess(0x40 /* PROCESS_DUP_HANDLE */, false, pid);
        if (process == IntPtr.Zero) return false;
        var copied = DuplicateHandle(process, shared, GetCurrentProcess(), out var mine, 0, false, 0x2 /* DUPLICATE_SAME_ACCESS */);
        CloseHandle(process);
        if (!copied) return false;
        try { return TrayService.RealMemory(mine); }
        finally { CloseHandle(mine); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GlobalGetAtomNameW(ushort atom, char[] name, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool DuplicateHandle(IntPtr fromProcess, IntPtr handle, IntPtr toProcess, out IntPtr copy, uint access, bool inherit, uint options);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private void Read(int msg, IntPtr wParam, IntPtr lParam)
    {
        var window = wParam;
        // About a window that's there (as Explorer, which shows reports only on its buttons).
        if (msg is SetProgressState or SetProgressValue or SetOverlayIcon && !IsWindow(window)) return;
        switch (msg)
        {
            case SetProgressState:
                var state = (TaskbarProgressState)(int)lParam;
                if (!Enum.IsDefined(state)) return;
                if (state == TaskbarProgressState.None) _progress.Remove(window);
                else _progress[window] = new TaskbarProgress(state, _progress.GetValueOrDefault(window)?.Value ?? 0);
                break;
            case SetProgressValue:
                // How far, out of 65535. Setting a value shows Normal progress unless another state was set.
                var value = Math.Clamp((long)lParam / 65535.0, 0, 1);
                var was = _progress.GetValueOrDefault(window);
                _progress[window] = new TaskbarProgress(was is null || was.State == TaskbarProgressState.Indeterminate ? TaskbarProgressState.Normal : was.State, value);
                break;
            case SetOverlayIcon:
                // The program may free its icon once this returns: a copy is made now.
                if (lParam == IntPtr.Zero) _badges.Remove(window);
                else
                {
                    // Badges are drawn small: 64 pixels is plenty at any scale.
                    if (IconImages.FromHandle(lParam, 64) is not { } image) return;
                    _badges[window] = image;
                }
                break;
            default:
                return;
        }
        Forget();
        Changed?.Invoke(window);
    }

    /// <summary>Drops what closed windows left.</summary>
    private void Forget()
    {
        if (_progress.Count + _badges.Count + _buttons.Count < 32) return;
        foreach (var gone in _buttons.Keys.Where(w => !IsWindow(w)).ToList()) _buttons.Remove(gone);
        foreach (var gone in _progress.Keys.Where(w => !IsWindow(w)).ToList()) _progress.Remove(gone);
        foreach (var gone in _badges.Keys.Where(w => !IsWindow(w)).ToList()) _badges.Remove(gone);
    }

    public void Dispose()
    {
        _retake?.Stop();
        GiveBack();
        if (_current == this) _current = null;
        if (_window is null) return;
        _window.RemoveHook(OnMessage);
        _window.Dispose();
        _window = null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr h, string name);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("shlwapi.dll", EntryPoint = "#8")] private static extern IntPtr SHLockShared(IntPtr shared, uint processId);
    [DllImport("shlwapi.dll", EntryPoint = "#9")] private static extern bool SHUnlockShared(IntPtr view);
    [DllImport("kernel32.dll")] private static extern UIntPtr VirtualQuery(IntPtr address, out MEMORY_BASIC_INFORMATION info, UIntPtr size);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public IntPtr RegionSize;
        public uint State, Protect, Type;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr h, string name, IntPtr value);
}
