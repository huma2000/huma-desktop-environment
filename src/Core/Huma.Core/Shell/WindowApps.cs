using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Huma.Core.Native;

/// <summary>
/// Which app a window belongs to, as the taskbar groups them, and the window's icon. Also what a
/// taskbar does to a window: bring it to the front, minimize it, close it.
/// </summary>
public static class WindowApps
{
    private const int WM_GETICON = 0x7F, WM_SYSCOMMAND = 0x112;
    private const int ICON_SMALL = 0, ICON_BIG = 1, ICON_SMALL2 = 2;
    private const int GCLP_HICON = -14, GCLP_HICONSM = -34;
    private const uint SMTO_ABORTIFHUNG = 0x2, SMTO_BLOCK = 0x1;
    private const int SC_MINIMIZE = 0xF020, SC_CLOSE = 0xF060;
    private const int SW_RESTORE = 9;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const ushort VT_LPWSTR = 31;
    private const int MaxCachedIcons = 200;

    private static Guid IID_IPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static PropertyKey PKEY_AppUserModel_ID = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    private static readonly Dictionary<(IntPtr Window, IntPtr Icon, int Pixels), (ImageSource Image, int Native)> IconCache = new();
    private static readonly Queue<(IntPtr, IntPtr, int)> IconOrder = new();
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, int> AppIcons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The app ID a window gives itself (its AppUserModelID), or its program gives all its windows,
    /// or the one of the packaged app its process is; null if none: windows of such programs are
    /// grouped by program file.
    /// </summary>
    public static string? AppId(IntPtr hwnd, int processId)
    {
        try
        {
            if (WindowAppId(hwnd) is { Length: > 0 } own) return own;
        }
        catch (Exception)
        {
            // Some windows' property stores fail: the process tells instead.
        }
        if (Resolved(hwnd) is { Explicit: true, Id: var id }) return id;
        return PackageAppId(processId);
    }

    /// <summary>
    /// The app ID the taskbar uses for a window, chosen by the program or made up by Windows (from
    /// the program's path or its Start menu shortcut); null if Windows won't tell.
    /// </summary>
    public static string? TaskbarAppId(IntPtr hwnd) => Resolved(hwnd)?.Id;

    [ThreadStatic] private static IApplicationResolver? _resolver;
    [ThreadStatic] private static bool _noResolver;

    /// <summary>
    /// Asks Windows' own resolver, the one the taskbar uses (not documented: if it isn't there or
    /// fails, null). It also knows the IDs programs set for all their windows at once, which a
    /// window's own properties don't show.
    /// </summary>
    private static (string Id, bool Explicit)? Resolved(IntPtr hwnd)
    {
        if (_noResolver) return null;
        try
        {
            _resolver ??= (IApplicationResolver)new ApplicationResolver();
            if (_resolver.GetAppIDForWindow(hwnd, out var text, out _, out var isExplicit, out _) != 0 || text == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUni(text) is { Length: > 0 } id ? (id, isExplicit != 0) : null;
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        }
        catch (Exception)
        {
            _noResolver = true; // not on this Windows: the other ways only
            return null;
        }
    }

    [ComImport, Guid("660b90c8-73a9-4b58-8cae-355b7f55341b")]
    private class ApplicationResolver { }

    /// <summary>Windows 8 and later's IApplicationResolver, as far as needed.</summary>
    [ComImport, Guid("DE25675A-72DE-44b4-9373-05170450C140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationResolver
    {
        [PreserveSig] int GetAppIDForShortcut(IntPtr item, out IntPtr id);
        [PreserveSig] int GetAppIDForShortcutObject(IntPtr link, IntPtr item, out IntPtr id);
        [PreserveSig] int GetAppIDForWindow(IntPtr hwnd, out IntPtr id, out int pinningPrevented, out int isExplicit, out int embeddedShortcutValid);
    }

    private static string? WindowAppId(IntPtr hwnd)
    {
        if (SHGetPropertyStoreForWindow(hwnd, ref IID_IPropertyStore, out var store) != 0 || store is null) return null;
        try
        {
            if (store.GetValue(ref PKEY_AppUserModel_ID, out var value) != 0) return null;
            try
            {
                return value.vt == VT_LPWSTR && value.pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.pointer) : null;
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

    /// <summary>The app ID of the packaged app a process is; null if it isn't one.</summary>
    internal static string? PackageAppId(int processId)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var length = 0;
            if (GetApplicationUserModelId(process, ref length, null) != 122 /* ERROR_INSUFFICIENT_BUFFER */ || length <= 0) return null;
            var text = new StringBuilder(length);
            return GetApplicationUserModelId(process, ref length, text) == 0 ? text.ToString() : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>
    /// What a shortcut (.lnk) starts: the app ID it gives its windows, if it sets one, and its
    /// target file. Either may be null; both are if it can't be read.
    /// </summary>
    public static (string? AppId, string? Target) Shortcut(string path)
    {
        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(path, 0 /* STGM_READ */);
            string? target = null;
            var buffer = new StringBuilder(1024);
            if (((IShellLinkW)link).GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0) == 0 && buffer.Length > 0) target = buffer.ToString();
            string? appId = null;
            if (((IPropertyStore)link).GetValue(ref PKEY_AppUserModel_ID, out var value) == 0)
            {
                try
                {
                    if (value.vt == VT_LPWSTR && value.pointer != IntPtr.Zero) appId = Marshal.PtrToStringUni(value.pointer);
                }
                finally
                {
                    PropVariantClear(ref value);
                }
            }
            return (string.IsNullOrWhiteSpace(appId) ? null : appId, target);
        }
        catch (Exception)
        {
            return (null, null); // broken, or not a shortcut
        }
        finally
        {
            if (link is not null) Marshal.ReleaseComObject(link);
        }
    }

    /// <summary>Where Windows keeps an app by its ID (its icon and name come from there).</summary>
    public static string AppsFolderPath(string appId) => @"shell:AppsFolder\" + appId;

    /// <summary>
    /// An app's name: a packaged or registered app's from the Start menu's list of apps; otherwise
    /// the program's description ("Notepad"), or its file name. Read once per app.
    /// </summary>
    public static string Name(string? appId, string? program)
    {
        var key = appId ?? program ?? "";
        if (Names.TryGetValue(key, out var known)) return known;
        string? name = null;
        if (appId is not null)
        {
            try
            {
                var (display, _, icon) = ShellInfo.Describe(AppsFolderPath(appId));
                if (icon >= 0 && !string.Equals(display, appId, StringComparison.OrdinalIgnoreCase)) name = display;
            }
            catch (Exception) { /* not in the list of apps */ }
        }
        if (name is null && program is not null)
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(program).FileDescription;
                name = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            }
            catch (Exception) { /* can't be read */ }
            name ??= Path.GetFileNameWithoutExtension(program);
        }
        return Names[key] = name ?? appId ?? "";
    }

    /// <summary>
    /// The icon to show for a window at <paramref name="sizeDip"/> on a screen at
    /// <paramref name="scale"/>, as the taskbar picks it: its app's, if the app is registered with
    /// Windows (packaged apps, File Explorer…); otherwise the window's own if it's big enough, the
    /// program's (sharper) if not, and the window's own scaled up if there's nothing else. UI thread only.
    /// </summary>
    public static ImageSource? Icon(IntPtr hwnd, string? appId, string? program, int sizeDip, double scale)
    {
        if (appId is not null && AppIconIndex(appId) is var index and >= 0 && ShellInfo.Icon(index, sizeDip, scale) is { } app) return app;
        var pixels = Math.Max(16, (int)Math.Ceiling(sizeDip * Math.Max(1, scale)));
        var own = OwnIcon(hwnd, pixels);
        if (own is { } o && o.Native >= pixels) return o.Image;
        // Programs that host other apps' windows have the wrong icon for them.
        if (!IsHost(program) && program is not null && ShellIcon(program, sizeDip, scale) is { } file) return file;
        return own?.Image;
    }

    /// <summary>Whether a program shows other apps' windows (Explorer, the host of Store apps): its own icon and file say nothing about them.</summary>
    public static bool IsHost(string? program) =>
        program is not null && Path.GetFileName(program).ToLowerInvariant() is "applicationframehost.exe" or "explorer.exe";

    /// <summary>Whether Windows knows an app by this ID (it's in the Start menu's list of apps).</summary>
    public static bool IsRegistered(string appId) => AppIconIndex(appId) >= 0;

    /// <summary>A registered app's icon in the system image list (-1: not registered), looked up once per app.</summary>
    private static int AppIconIndex(string appId)
    {
        if (AppIcons.TryGetValue(appId, out var known)) return known;
        var index = -1;
        try { index = ShellInfo.Describe(AppsFolderPath(appId)).IconIndex; }
        catch (Exception) { /* not registered */ }
        return AppIcons[appId] = index;
    }

    private static ImageSource? ShellIcon(string path, int sizeDip, double scale)
    {
        try
        {
            return ShellInfo.Icon(ShellInfo.Describe(path).IconIndex, sizeDip, scale);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The window's own icon (as it gives it, or its class's), and its size before scaling.</summary>
    private static (ImageSource Image, int Native)? OwnIcon(IntPtr hwnd, int pixels)
    {
        var icon = SendGetIcon(hwnd, pixels > 16 ? ICON_BIG : ICON_SMALL2);
        if (icon == IntPtr.Zero) icon = GetClassLongPtr(hwnd, GCLP_HICON);
        if (icon == IntPtr.Zero) icon = SendGetIcon(hwnd, ICON_SMALL2);
        if (icon == IntPtr.Zero) icon = SendGetIcon(hwnd, ICON_SMALL);
        if (icon == IntPtr.Zero) icon = GetClassLongPtr(hwnd, GCLP_HICONSM);
        if (icon == IntPtr.Zero) return null;

        var key = (hwnd, icon, pixels);
        if (IconCache.TryGetValue(key, out var known)) return known;
        try
        {
            // The icon belongs to the window: it's copied, never destroyed here. Its size is read
            // from the handle, not by making a picture of it (up to 256 pixels) only to measure that.
            var native = IconImages.Size(icon).Width;
            if (native <= 0) return null;
            var made = (ShellInfo.Copy(icon, pixels, native), native);
            IconCache[key] = made;
            IconOrder.Enqueue(key);
            while (IconOrder.Count > MaxCachedIcons) IconCache.Remove(IconOrder.Dequeue());
            return made;
        }
        catch (Exception)
        {
            return null; // closed meanwhile, or not an icon
        }
    }

    private static IntPtr SendGetIcon(IntPtr hwnd, int which) =>
        SendMessageTimeout(hwnd, WM_GETICON, (IntPtr)which, IntPtr.Zero, SMTO_ABORTIFHUNG | SMTO_BLOCK, 100, out var icon) != IntPtr.Zero ? icon : IntPtr.Zero;

    /// <summary>Brings a window to the front, restoring it if it's minimized.</summary>
    public static void Activate(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
        SetForegroundWindow(hwnd);
    }

    private const int SC_RESTORE = 0xF120, SC_MAXIMIZE = 0xF030, SC_MOVE = 0xF010;

    /// <summary>Restores a minimized or maximized window, and brings it forward.</summary>
    public static void Restore(IntPtr hwnd)
    {
        PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_RESTORE, IntPtr.Zero);
        SetForegroundWindow(hwnd);
    }

    /// <summary>
    /// Restores a minimized or maximized window before this returns, so a place given to it next is its
    /// normal place (a posted restore, handled later, would put back the one it had before).
    /// </summary>
    public static void RestoreNow(IntPtr hwnd)
    {
        if (IsZoomed(hwnd) || IsIconic(hwnd)) WindowFrames.RestoreWithin(hwnd);
        SetForegroundWindow(hwnd);
    }

    /// <summary>Maximizes a window, and brings it forward.</summary>
    public static void Maximize(IntPtr hwnd)
    {
        PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_MAXIMIZE, IntPtr.Zero);
        SetForegroundWindow(hwnd);
    }

    /// <summary>Brings a window forward and starts moving it with the arrow keys (Enter ends it), as its system menu's Move.</summary>
    public static void Move(IntPtr hwnd)
    {
        Activate(hwnd);
        PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_MOVE, IntPtr.Zero);
    }

    /// <summary>Whether a window is maximized.</summary>
    public static bool IsMaximized(IntPtr hwnd) => IsZoomed(hwnd);

    /// <summary>The size a window has when it isn't minimized or maximized (physical pixels); null if unknown.</summary>
    public static (double Width, double Height)? RestoredSize(IntPtr hwnd)
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (!GetWindowPlacement(hwnd, ref placement)) return null;
        var r = placement.Normal;
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length, Flags, ShowCommand;
        public NativeMethods.POINT Minimized, Maximized;
        public NativeMethods.RECT Normal;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);

    /// <summary>
    /// What starts another window of an app: the app by its ID if Windows knows it by that (store
    /// apps and the like), otherwise its program. Null if neither is known, or the program only shows
    /// other apps' windows (ApplicationFrameHost: started again, it opens nothing).
    /// </summary>
    public static string? StartTarget(string? appId, string? program) =>
        appId is not null && IsRegistered(appId) ? AppsFolderPath(appId)
        : program is not null && Path.GetFileName(program).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? null
        : program;

    /// <summary>Minimizes a window as its minimize button does (the program may do something else).</summary>
    public static void Minimize(IntPtr hwnd) => PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_MINIMIZE, IntPtr.Zero);

    /// <summary>Asks a window to close, as its close button does (it may ask to save first).</summary>
    public static void Close(IntPtr hwnd) => PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_CLOSE, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid format, uint id)
    {
        public Guid FormatId = format;
        public uint PropertyId = id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort reserved1, reserved2, reserved3;
        public IntPtr pointer;
        public IntPtr pointer2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid clsid);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    }

    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder? id);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}
