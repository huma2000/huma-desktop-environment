using System.Runtime.InteropServices;

namespace Huma.DungeonGuard;

/// <summary>
/// Runs as a Windows service, through Windows' own functions (no packages: this is native code, as
/// the administrator helper is). Accepts stopping and shutting down, and is told when a Windows
/// session is locked.
/// </summary>
internal static unsafe class ServiceHost
{
    private static Action? _start, _stop;
    private static Action<int>? _locked;
    private static nint _handle;
    private static readonly nint Name = Marshal.StringToHGlobalUni(Huma.Core.DungeonProtocol.ServiceName);

    /// <summary>False when not started by Windows as a service (ERROR_FAILED_SERVICE_CONTROLLER_CONNECT).</summary>
    public static bool Run(Action start, Action stop, Action<int> locked)
    {
        (_start, _stop, _locked) = (start, stop, locked);
        var table = stackalloc nint[4];
        table[0] = Name;
        table[1] = (nint)(delegate* unmanaged<int, nint, void>)&ServiceMain;
        table[2] = table[3] = 0;
        return StartServiceCtrlDispatcherW(table);
    }

    [UnmanagedCallersOnly]
    private static void ServiceMain(int count, nint arguments)
    {
        _handle = RegisterServiceCtrlHandlerExW(Name, &Control, 0);
        if (_handle == 0) return;
        Report(2 /* start pending */);
        try { _start!(); }
        catch (Exception)
        {
            Report(1 /* stopped */, 1064 /* ERROR_EXCEPTION_IN_SERVICE */);
            return;
        }
        Report(4 /* running */);
    }

    [UnmanagedCallersOnly]
    private static int Control(int control, int type, nint data, nint context)
    {
        switch (control)
        {
            case 1 or 5: // stop, shutdown
                Report(3 /* stop pending */);
                try { _stop!(); }
                finally { Report(1 /* stopped */); }
                return 0;
            case 4: // interrogate
                return 0;
            case 14: // a session changed: WTSSESSION_NOTIFICATION is its size, then the session's number
                if (type == 7 /* WTS_SESSION_LOCK */ && data != 0)
                {
                    var session = ((int*)data)[1];
                    ThreadPool.QueueUserWorkItem(_ => { try { _locked!(session); } catch (Exception) { } }); // Windows waits for this to return
                }
                return 0;
            default:
                return 120; // ERROR_CALL_NOT_IMPLEMENTED
        }
    }

    private static void Report(int state, int exit = 0)
    {
        var status = stackalloc int[7];
        status[0] = 0x10; // its own process
        status[1] = state;
        status[2] = state == 4 ? 0x1 | 0x4 | 0x80 : 0; // accepts stop, shutdown and session changes while running
        status[3] = exit;
        status[4] = status[5] = 0;
        status[6] = state is 2 or 3 ? 30000 : 0; // what Windows waits for, starting or stopping
        SetServiceStatus(_handle, status);
    }

    [DllImport("advapi32.dll")] private static extern bool StartServiceCtrlDispatcherW(nint* table);
    [DllImport("advapi32.dll")] private static extern nint RegisterServiceCtrlHandlerExW(nint name, delegate* unmanaged<int, int, nint, nint, int> handler, nint context);
    [DllImport("advapi32.dll")] private static extern bool SetServiceStatus(nint handle, int* status);
}
