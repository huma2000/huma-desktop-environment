using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using Huma.Core;

namespace Huma.AdminHelper;

/// <summary>
/// One job per start (<see cref="AdminProtocol"/>). What to do comes over the pipe of the HDE that
/// started the helper, and only from it: the process at the other end must be the one named, and
/// must run the Huma.exe this helper was installed with.
/// </summary>
internal static class Jobs
{
    public static int Run(string[] args, Func<uint, bool>? isHde = null)
    {
        if (args is [AdminProtocol.Forget])
        {
            DungeonsJob.Forget(); // Magic dungeons' vault, once nothing is locked
            return CertificateJob.Forget();
        }
        if (args is [AdminProtocol.DungeonsOn]) return DungeonsJob.TurnOn();
        if (args is [AdminProtocol.DungeonsOff]) return DungeonsJob.TurnOff();
        if (args is [AdminProtocol.DungeonsKeep]) return DungeonsJob.Keep();
        if (args is not [AdminProtocol.Windows or AdminProtocol.Trust, var name, var number]
            || !uint.TryParse(number, out var hde)
            || !name.StartsWith(AdminProtocol.PipePrefix, StringComparison.Ordinal)
            || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return AdminProtocol.BadArguments;
        try
        {
            // Anonymous: whoever made the pipe can't use this program's rights.
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.None, TokenImpersonationLevel.Anonymous);
            pipe.Connect(10000);
            if (!AdminProtocol.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != hde || !(isHde ?? IsHde)(hde)) return AdminProtocol.NotHde;
            if (args[0] == AdminProtocol.Trust) return CertificateJob.Trust(ReadLine(pipe));
            WindowJob.Run(() => ReadLine(pipe));
            return AdminProtocol.Done;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return AdminProtocol.Failed;
        }
    }

    /// <summary>The process runs the Huma.exe in the folder above this program's.</summary>
    private static bool IsHde(uint pid)
    {
        if (AdminProtocol.PathOf((uint)Environment.ProcessId) is not { } me || AdminProtocol.PathOf(pid) is not { } other) return false;
        return Path.GetDirectoryName(Path.GetDirectoryName(me)) is { } folder
            && string.Equals(other, Path.Combine(folder, AdminProtocol.Hde), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The next line; null when HDE let go of the pipe, or the line is longer than any HDE sends.</summary>
    internal static string? ReadLine(Stream pipe)
    {
        var line = new StringBuilder();
        while (line.Length <= AdminProtocol.LongestLine)
        {
            var next = pipe.ReadByte();
            if (next < 0) return null;
            if (next == '\n') return line.ToString();
            line.Append((char)next);
        }
        return null;
    }
}
