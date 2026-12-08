using Microsoft.CommandPalette.Extensions;
using Shmuelie.WinRTServer;
using Shmuelie.WinRTServer.CsWinRT;

namespace Jardines.CommandPalette;

/// <summary>
/// Started by the Command Palette (through COM, with -RegisterProcessAsComServer, as its package
/// manifest says). Serves one extension object and stays until the palette lets it go.
/// </summary>
public static class Program
{
    [MTAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "-RegisterProcessAsComServer") return; // nothing to do on its own

        // Shmuelie's server hands out CsWinRT's COM objects, which a native (AOT) build has too;
        // the toolkit's own server relies on the regular .NET runtime for that.
        var server = new ComServer();
        using var released = new ManualResetEvent(false);
        var extension = new JardinesExtension(released);
        server.RegisterClass<JardinesExtension, IExtension>(() => extension);
        server.Start();
        released.WaitOne();
        server.Stop();
        server.UnsafeDispose();
    }
}
