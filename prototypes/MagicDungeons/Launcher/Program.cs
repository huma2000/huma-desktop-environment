using System.Diagnostics;
using System.Runtime.InteropServices;

// Stands where a locked program was: hands its own path and the command line, untouched, to the
// dungeon's tool, waits for the program and ends with its exit code.
internal static class Program
{
    private static int Main()
    {
        var home = Environment.GetEnvironmentVariable("DUNGEON_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagicDungeonsPrototype");
        try
        {
            var tool = File.ReadAllText(Path.Combine(home, "tool.txt")).Trim();
            var start = new ProcessStartInfo(tool, $"run \"{Environment.ProcessPath}\" {Tail(Marshal.PtrToStringUni(GetCommandLineW())!)}") { UseShellExecute = false };
            using var run = Process.Start(start)!;
            run.WaitForExit();
            return run.ExitCode;
        }
        catch (Exception ex)
        {
            MessageBoxW(0, "This program is locked, and Magic dungeons couldn't be started to open it.\n\n" + ex.Message, "Magic dungeons", 0x10);
            return 1;
        }
    }

    /// <summary>What follows the program's name in a command line.</summary>
    private static string Tail(string line)
    {
        var i = 0;
        for (var quoted = false; i < line.Length && (quoted || line[i] is not (' ' or '\t')); i++)
            if (line[i] == '"') quoted = !quoted;
        return line[i..].TrimStart();
    }

    [DllImport("kernel32.dll")] private static extern nint GetCommandLineW();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint owner, string text, string title, uint type);
}
