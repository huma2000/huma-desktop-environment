using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Huma.Core;

/// <summary>
/// Starts HDE's administrator helper (src/Huma.AdminHelper) for one job, with a pipe to it. Its own
/// small program, compiled to native code, and not Huma.exe: a program run as administrator gets
/// the user's environment variables, which any of the user's programs can set, and some of them
/// make .NET load a library from wherever they say. Native code has no such variables.
/// </summary>
internal static class AdminHelper
{
    public static string Program => Path.Combine(AppContext.BaseDirectory, AdminProtocol.Folder, AdminProtocol.Program);

    /// <summary>
    /// A job that takes nothing from HDE (<see cref="AdminProtocol.DungeonsOn"/>, <see cref="AdminProtocol.DungeonsOff"/>):
    /// Windows asks, the helper runs, and its exit code is the result. A
    /// <see cref="System.ComponentModel.Win32Exception"/> with 1223: Windows' prompt said no.
    /// </summary>
    public static async Task<int> RunAsync(string job)
    {
        using var helper = Process.Start(new ProcessStartInfo(Program)
        {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory, ArgumentList = { job },
        })!;
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await helper.WaitForExitAsync(wait.Token);
        return helper.ExitCode;
    }

    /// <summary>
    /// Windows asks, then the helper runs and is connected; the caller disposes both. Null: something
    /// else opened the pipe. A <see cref="System.ComponentModel.Win32Exception"/> with 1223: Windows' prompt said no.
    /// </summary>
    public static async Task<(NamedPipeServerStream Pipe, Process Helper)?> StartAsync(string job)
    {
        var name = $"{AdminProtocol.PipePrefix}{Environment.ProcessId}-{Guid.NewGuid():N}";
        var security = new PipeSecurity();
        using (var me = WindowsIdentity.GetCurrent())
            security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, AdminProtocol.LongestLine, security);
        Process? helper = null;
        try
        {
            helper = Process.Start(new ProcessStartInfo(Program)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory,
                ArgumentList = { job, name, Environment.ProcessId.ToString() },
            })!;
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await pipe.WaitForConnectionAsync(wait.Token);
            if (AdminProtocol.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) && client == helper.Id) return (pipe, helper);
            Log.Error("Something else than the helper HDE started opened its pipe; it was closed");
        }
        catch
        {
            helper?.Dispose();
            pipe.Dispose();
            throw;
        }
        helper.Dispose();
        pipe.Dispose();
        return null;
    }
}
