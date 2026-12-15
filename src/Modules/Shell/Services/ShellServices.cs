using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Shell.Services;

/// <summary>
/// The system's own tray icons when HDE is the shell (v0.34): volume, battery, <i>Safely remove
/// hardware</i>, Bluetooth and Windows Security are Explorer's "shell service objects", small
/// components Explorer starts at sign-in, listed under
/// <c>HKLM\…\Explorer\ShellServiceObjects</c>. Their icons are ordinary <c>Shell_NotifyIcon</c>
/// calls, so started by HDE they land in its notification area.
/// <para>
/// They run in a process of their own (<c>Huma.exe --shell-services &lt;pid&gt;</c>), so one that
/// expects Explorer and fails takes nothing of HDE with it. That process ends with HDE. Only the
/// ones known to make tray icons are started, and only without Explorer: beside it, they'd add
/// second copies of Explorer's own icons.
/// </para>
/// </summary>
internal static class ShellServices
{
    public const string Argument = "--shell-services";
    private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellServiceObjects";

    /// <summary>The components started: those that put the system's icons in the tray (their DLL's name).</summary>
    public static readonly string[] Allowed = ["SndVolSSO.dll", "pwsso.dll", "stobject.dll", "bthprops.cpl", "hcproviders.dll"];

    private static readonly Guid CGID_ShellServiceObject = new("000214D2-0000-0000-C000-000000000046");
    private const uint SSOCMDID_OPEN = 2, SSOCMDID_CLOSE = 3;

    private static Process? _helper;

    /// <summary>Starts the helper process (from HDE as the shell, with no Explorer); once.</summary>
    public static void Start()
    {
        if (_helper is { HasExited: false } || Environment.ProcessPath is not { } exe) return;
        try
        {
            _helper = Process.Start(new ProcessStartInfo(exe, $"{Argument} {Environment.ProcessId}") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Error("Starting the system's tray icons failed", ex);
        }
    }

    /// <summary>Whether a component, by its DLL's path, is one HDE starts.</summary>
    public static bool IsAllowed(string? server) =>
        server is not null && Allowed.Contains(System.IO.Path.GetFileName(Environment.ExpandEnvironmentVariables(server.Trim('"'))), StringComparer.OrdinalIgnoreCase);

    /// <summary>The helper: starts the allowed components, keeps them running until HDE ends, then closes them.</summary>
    public static int Run(string[] args)
    {
        var at = Array.IndexOf(args, Argument);
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out var hdePid)) return 2;
        Process hde;
        try { hde = Process.GetProcessById(hdePid); }
        catch (ArgumentException) { return 0; }
        if (FindWindow("Shell_TrayWnd", null) is var tray && tray != IntPtr.Zero && Explorers(tray)) return 0; // Explorer is there: its own

        CoInitializeEx(IntPtr.Zero, 2 /* COINIT_APARTMENTTHREADED */);
        var started = new List<(string Name, IOleCommandTarget Target)>();
        foreach (var (clsid, server) in Listed())
        {
            if (!IsAllowed(server)) continue;
            try
            {
                var type = Type.GetTypeFromCLSID(clsid, throwOnError: true)!;
                if (Activator.CreateInstance(type) is not IOleCommandTarget target) continue;
                var group = CGID_ShellServiceObject;
                var hr = target.Exec(ref group, SSOCMDID_OPEN, 0, IntPtr.Zero, IntPtr.Zero);
                if (hr < 0) Log.Error($"The system component {System.IO.Path.GetFileName(server)} didn't start (0x{hr:X8})");
                started.Add((System.IO.Path.GetFileName(server!), target));
            }
            catch (Exception ex)
            {
                Log.Error($"Starting the system component {System.IO.Path.GetFileName(server)} failed", ex);
            }
        }

        // Their icons and timers need messages; HDE ending ends this too.
        using var ended = hde;
        var handle = ended.Handle;
        while (true)
        {
            var woke = MsgWaitForMultipleObjects(1, [handle], false, 0xFFFFFFFF, 0x04FF /* QS_ALLINPUT */);
            if (woke == 0) break; // HDE ended
            while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, 1 /* PM_REMOVE */))
            {
                if (msg.message == 0x12 /* WM_QUIT */) goto done;
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        done:
        foreach (var (name, target) in started)
        {
            try
            {
                var group = CGID_ShellServiceObject;
                target.Exec(ref group, SSOCMDID_CLOSE, 0, IntPtr.Zero, IntPtr.Zero);
                Marshal.ReleaseComObject(target);
            }
            catch (Exception ex)
            {
                Log.Error($"Closing the system component {name} failed", ex);
            }
        }
        return 0;
    }

    /// <summary>The components Explorer would start: their class IDs and DLLs.</summary>
    private static IEnumerable<(Guid Clsid, string? Server)> Listed()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        if (key is null) yield break;
        foreach (var name in key.GetSubKeyNames())
        {
            if (!Guid.TryParse(name, out var clsid)) continue;
            using var server = Registry.ClassesRoot.OpenSubKey($@"CLSID\{name}\InProcServer32");
            yield return (clsid, server?.GetValue(null) as string);
        }
    }

    private static bool Explorers(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [ComImport, Guid("b722bccb-4e68-101b-a2bc-00aa00404770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleCommandTarget
    {
        [PreserveSig] int QueryStatus(ref Guid group, uint count, IntPtr commands, IntPtr text);
        [PreserveSig] int Exec(ref Guid group, uint id, uint options, IntPtr input, IntPtr output);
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

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint model);
    [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint ms, uint mask);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
