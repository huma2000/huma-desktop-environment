using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Huma.Core;
using P = Huma.Core.DungeonProtocol;

namespace Huma.AdminHelper;

/// <summary>
/// Magic dungeons for the whole PC: its guard made a service (run as SYSTEM, started on demand, which
/// every signed-in user may start), or the service removed. The guard is always the one installed
/// beside this helper, never a path from anyone. Removing it is refused while anything is locked:
/// without the guard, nothing locked could be opened again.
/// </summary>
internal static class DungeonsJob
{
    private const string DisplayName = "HUMA Magic dungeons";
    private const string Description = "Opens the programs locked by HUMA Desktop Environment's Magic dungeons, with their password or Windows Hello.";

    /// <summary>The guard as HDE installed it: in Dungeons\, beside this helper's folder.</summary>
    internal static string GuardPath(string helper) =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(helper))!, P.Folder, P.Guard);

    public static int TurnOn()
    {
        var guard = GuardPath(Environment.ProcessPath!);
        if (!File.Exists(guard)) return AdminProtocol.Failed;
        var manager = OpenSCManagerW(null, null, 0x2 | 0x1 /* create service, connect */);
        if (manager == 0) return AdminProtocol.Failed;
        try
        {
            var image = $"\"{guard}\"";
            var service = OpenServiceW(manager, P.ServiceName, AllAccess);
            if (service == 0)
                service = CreateServiceW(manager, P.ServiceName, DisplayName, AllAccess, 0x10 /* its own process */, 3 /* on demand */,
                    1 /* errors noted */, image, null, 0, null, null /* LocalSystem */, null);
            else if (!ChangeServiceConfigW(service, NoChange, 3, NoChange, image, null, 0, null, null, null, DisplayName))
                return Close(service, AdminProtocol.Failed); // an older install's: pointed at this one
            if (service == 0) return AdminProtocol.Failed;
            var text = Marshal.StringToHGlobalUni(Description);
            try { ChangeServiceConfig2W(service, 1 /* SERVICE_CONFIG_DESCRIPTION */, ref text); }
            finally { Marshal.FreeHGlobal(text); }
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(P.ServiceAccess, 1, out var access, 0)) return Close(service, AdminProtocol.Failed);
            try
            {
                return Close(service, SetServiceObjectSecurity(service, 0x4 /* DACL */, access) ? AdminProtocol.Done : AdminProtocol.Failed);
            }
            finally { LocalFree(access); }
        }
        finally { CloseServiceHandle(manager); }
    }

    public static int TurnOff()
    {
        if (P.InstalledGuard() is null) return AdminProtocol.Done;
        try
        {
            using var pipe = P.Connect(); // started if need be: only the guard can say what's locked
            P.Write(pipe, P.List);
            if (P.Read(pipe) is not (P.Ok, var locked)) return AdminProtocol.Failed;
            if (locked.Length > 0) return AdminProtocol.Refused;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
            return AdminProtocol.Failed;
        }
        return RemoveService();
    }

    /// <summary>
    /// At HDE's install or upgrade (deferred, as SYSTEM, its files in place): the guard made a service
    /// again if programs are still locked and it's gone. Upgrades up to 0.37.7 deleted it with the old
    /// version, leaving every locked program unable to open.
    /// </summary>
    public static int Keep(string? root = null)
    {
        if (P.InstalledGuard() is not null || !P.HasLocked(root ?? P.StoreFolder())) return AdminProtocol.Done;
        return TurnOn();
    }

    /// <summary>The guard's service stopped and deleted (none: done).</summary>
    private static int RemoveService()
    {
        var manager = OpenSCManagerW(null, null, 0x1);
        if (manager == 0) return AdminProtocol.Failed;
        try
        {
            var service = OpenServiceW(manager, P.ServiceName, 0x10000 | 0x20 | 0x4 /* delete, stop, query status */);
            if (service == 0) return AdminProtocol.Done;
            var status = new int[7];
            ControlService(service, 1 /* stop */, status);
            for (var waited = 0; waited < 100 && QueryServiceStatus(service, status) && status[1] != 1 /* stopped */; waited++) Thread.Sleep(100);
            return Close(service, DeleteService(service) || Marshal.GetLastWin32Error() == 1072 /* already marked */ ? AdminProtocol.Done : AdminProtocol.Failed);
        }
        finally { CloseServiceHandle(manager); }
    }

    /// <summary>
    /// At HDE's uninstall, and only then (deferred, as SYSTEM, the guard already stopped): the guard's
    /// service deleted (not by the installer, which would delete it at an upgrade too), and its own
    /// folder in SYSTEM's profile, the vault and its log, once nothing is locked. If anything still is
    /// (the installer asks to set them all free first), the folder stays: without the vault they'd be lost.
    /// </summary>
    public static void Forget(string? root = null, bool service = true)
    {
        if (service) RemoveService();
        root ??= P.StoreFolder(); // not this process's known folder: inside Windows Installer it's the user's
        try
        {
            if (!Directory.Exists(root) || P.HasLocked(root)) return;
            Directory.Delete(root, recursive: true);
            var parent = Path.GetDirectoryName(root)!;
            if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { /* kept: nothing's lost by that */ }
    }

    private static int Close(nint service, int result)
    {
        CloseServiceHandle(service);
        return result;
    }

    private const uint AllAccess = 0xF01FF, NoChange = 0xFFFFFFFF;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenServiceW(nint manager, string name, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateServiceW(nint manager, string name, string display, uint access, uint type, uint start, uint error,
        string image, string? group, nint tag, string? dependencies, string? account, string? password);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfigW(nint service, uint type, uint start, uint error, string? image, string? group, nint tag,
        string? dependencies, string? account, string? password, string? display);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern bool ChangeServiceConfig2W(nint service, uint level, ref nint info);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out nint descriptor, nint size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool SetServiceObjectSecurity(nint service, uint what, nint descriptor);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool ControlService(nint service, uint control, [Out] int[] status);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatus(nint service, [Out] int[] status);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DeleteService(nint service);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
