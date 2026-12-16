using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Huma.AdminHelper;

public static class Program
{
    public static int Main(string[] args)
    {
        // Libraries come from Windows' own folder only, whatever the current folder or PATH.
        SetDefaultDllDirectories(0x800 /* LOAD_LIBRARY_SEARCH_SYSTEM32 */);
        return Jobs.Run(args);
    }

    [DllImport("kernel32.dll")] private static extern bool SetDefaultDllDirectories(uint flags);
}
