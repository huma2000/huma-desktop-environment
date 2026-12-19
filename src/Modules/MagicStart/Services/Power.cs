using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MagicStart.Services;

/// <summary>
/// Lock, sign out, switch user, sleep, hibernate, restart and shut down, as Windows' Start does
/// them. Signing out, restarting and shutting down are never forced: a program with unsaved work
/// gets Windows' own screen that asks first.
/// </summary>
internal static class Power
{
    private const uint EWX_LOGOFF = 0, EWX_REBOOT = 0x2, EWX_POWEROFF = 0x8, EWX_HYBRID_SHUTDOWN = 0x400000;
    /// <summary>"Planned: other" (so the event log doesn't call it unexpected).</summary>
    private const uint SHTDN_REASON_FLAG_PLANNED = 0x80000000;

    public static void Lock()
    {
        if (!LockWorkStation()) Log.Error($"Locking failed (error {Marshal.GetLastWin32Error()})");
    }

    public static void SignOut() => Exit(EWX_LOGOFF, needsPrivilege: false);

    /// <summary>To Windows' screen where another user signs in, this one staying signed in.</summary>
    public static void SwitchUser()
    {
        if (!WTSDisconnectSession(IntPtr.Zero, -1, false)) Log.Error($"Switching user failed (error {Marshal.GetLastWin32Error()})");
    }

    public static void Sleep() => Suspend(hibernate: false);

    public static void Hibernate() => Suspend(hibernate: true);

    /// <summary>Whether hibernating is on (it's often off; then it isn't offered).</summary>
    public static bool CanHibernate
    {
        get
        {
            try { return IsPwrHibernateAllowed(); }
            catch (Exception) { return false; }
        }
    }

    public static void Restart() => Exit(EWX_REBOOT, needsPrivilege: true);

    /// <summary>Shuts down, with fast startup when Windows has it on (as Windows' Start does).</summary>
    public static void ShutDown() => Exit(EWX_POWEROFF | (FastStartup() ? EWX_HYBRID_SHUTDOWN : 0), needsPrivilege: true);

    private static bool FastStartup()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
            return key?.GetValue("HiberbootEnabled") is int on && on == 1 && CanHibernate;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void Suspend(bool hibernate)
    {
        // Asked a moment later, so the menu is gone (and the click let go) before the screen goes dark.
        Task.Run(async () =>
        {
            await Task.Delay(300);
            if (!SetSuspendState(hibernate, false, false)) Log.Error($"{(hibernate ? "Hibernating" : "Sleeping")} failed (error {Marshal.GetLastWin32Error()})");
        });
    }

    private static void Exit(uint how, bool needsPrivilege)
    {
        try
        {
            if (needsPrivilege) EnableShutdownPrivilege();
            if (!ExitWindowsEx(how, SHTDN_REASON_FLAG_PLANNED)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            Log.Error("Signing out, restarting or shutting down failed", ex);
        }
    }

    /// <summary>Every user may shut down, but the right has to be switched on in the process first.</summary>
    private static void EnableShutdownPrivilege()
    {
        const uint TOKEN_ADJUST_PRIVILEGES = 0x20, TOKEN_QUERY = 0x8, SE_PRIVILEGE_ENABLED = 0x2;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out var token)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var luid)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var privileges = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = SE_PRIVILEGE_ENABLED };
            if (!AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public long Luid;
        public uint Attributes;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool ExitWindowsEx(uint flags, uint reason);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSDisconnectSession(IntPtr server, int session, bool wait);
    [DllImport("powrprof.dll", SetLastError = true)] private static extern bool SetSuspendState(bool hibernate, bool force, bool wakeupEventsDisabled);
    [DllImport("powrprof.dll")] private static extern bool IsPwrHibernateAllowed();
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, uint length, IntPtr previous, IntPtr returnLength);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
