using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Huma.Core;

/// <summary>
/// For HUMA's pipes that serve only this user. Pipe names are shared by every user on the PC: another
/// user could make the first instance of the name, with a door open to everyone (the first instance
/// sets the security of all of them), and then reach what HUMA answers through it.
/// </summary>
public static class PipeCheck
{
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!;
    /// <summary>Who Windows makes the owner of what this program creates: this user, or Administrators when it runs as administrator.</summary>
    private static readonly SecurityIdentifier? MyOwner = WindowsIdentity.GetCurrent().Owner;

    /// <summary>Throws when this user doesn't own the pipe: someone else made the name first.</summary>
    public static void MustOwn(NamedPipeServerStream pipe)
    {
        if (!Mine(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier, Me, MyOwner))
            throw new UnauthorizedAccessException("Another user made the pipe first; not served");
    }

    internal static bool Mine(SecurityIdentifier? owner, SecurityIdentifier me, SecurityIdentifier? myOwner) =>
        owner is not null && (owner == me || owner == myOwner);

    /// <summary>The program connected runs as this user (false if that can't be told).</summary>
    public static bool ClientIsMe(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid)) return false;
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return false;
            try
            {
                using var identity = new WindowsIdentity(token);
                return identity.User == Me;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
