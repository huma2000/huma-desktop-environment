using System.IO;
using System.Runtime.InteropServices;

namespace Dungeons;

internal static class Program
{
    private static int Main(string[] args)
    {
        Directory.CreateDirectory(Vault.Home);
        switch (args.FirstOrDefault())
        {
            case "setup" when args.Length == 3:
                File.WriteAllText(Path.Combine(Vault.Home, "tool.txt"), Environment.ProcessPath);
                Console.WriteLine("Recovery code: " + Vault.Create(args[1], args[2]).Recovery);
                return 0;
            case "lock":
                new Cell(args[1]).Lock(Vault.Load());
                return 0;
            case "recover":
                Console.WriteLine("it was " + new Cell(args[1]).Recover(Vault.Load()));
                return 0;
            case "state":
                Console.WriteLine(new Cell(args[1]).State());
                return 0;
            case "reset":
                return Vault.Load().Reset(args[1], args[2]) ? 0 : 1;
            case "open": // without running it: for the tests of crashes
            case "free":
                using (var key = Vault.Load().Open(args[2], Vault.Password))
                {
                    if (key is null) return 1;
                    if (args[0] == "open") new Cell(args[1]).Open(key);
                    else new Cell(args[1]).Free(key);
                }
                return 0;
            case "run": // from a launcher: run "<program>" <its arguments, untouched>
                var line = Marshal.PtrToStringUni(Native.GetCommandLineW())!;
                var after = line.IndexOf(args[1], StringComparison.Ordinal) + args[1].Length + 1; // and its closing quote
                return Runner.Run(args[1], after < line.Length ? line[after..].TrimStart() : "");
            case "guard": // as SYSTEM, in the Sandbox tests
                return Guard.Run(args[1], int.Parse(args[2]));
            case "hello":
                return Hello.Test().GetAwaiter().GetResult();
            case "test":
                return Tests.Run(args[1], args[2..]);
            default:
                Console.WriteLine("setup <password> <master> | lock|state|recover <exe> | free <exe> <password> | reset <master or code> <password> | hello | test <folder> | guard <exe> <ms>");
                return 2;
        }
    }
}
