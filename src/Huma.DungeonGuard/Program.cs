using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Huma.DungeonGuard;

public static class Program
{
    public static int Main(string[] args)
    {
        // Libraries come from Windows' own folder only, whatever the current folder or PATH.
        SetDefaultDllDirectories(0x800 /* LOAD_LIBRARY_SEARCH_SYSTEM32 */);
        if (args.Length > 0) return Client.Run(args);
        // Besides ProgramFolder, which follows no link: Windows itself refuses, for this process, any
        // junction an ordinary user made (Windows 11 22H2 and later; nothing changes where it can't).
        var enforce = 0x1; // PROCESS_MITIGATION_REDIRECTION_TRUST_POLICY.EnforceRedirectionTrust
        SetProcessMitigationPolicy(16 /* ProcessRedirectionTrustPolicy */, ref enforce, sizeof(int));

        Store? store = null;
        Guard? guard = null;
        Server? server = null;
        var asService = ServiceHost.Run(
            () =>
            {
                store = Store.ForService();
                var keys = new Keys(store);
                guard = new Guard(store, () => Vault.Load(store), keys);
                if (Vault.Exists(store)) guard.RecoverAll();
                guard.WatchFiles();
                server = new Server(store, guard, keys);
                server.Start();
                store.Note("started");
            },
            () =>
            {
                server?.Stop();
                if (store is not null && Vault.Exists(store)) guard?.Stop();
                store?.Note("stopped");
            },
            session => guard?.Locked(session));
        return asService ? 0 : Client.Run(args);
    }

    [DllImport("kernel32.dll")] private static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll")] private static extern bool SetProcessMitigationPolicy(int policy, ref int value, int size);
}
