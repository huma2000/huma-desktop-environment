// A program to lock in the tests (compiled with .NET Framework's csc): what it does is in its arguments.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;

static class Target
{
#if V2
    const string Version = "version two";
#else
    const string Version = "version one";
#endif

    static int Main(string[] a)
    {
        if (a.Length == 0 || a[0] == "version") { Console.WriteLine(Version); return 7; }
        if (a[0] == "echo")
        {
            for (int i = 1; i < a.Length; i++) Console.WriteLine("[" + a[i] + "]");
            Console.WriteLine("in:" + Console.In.ReadToEnd().Trim());
            Console.WriteLine("cwd:" + Environment.CurrentDirectory);
            return 3;
        }
        if (a[0] == "work") // work <file> <ms> [child]: a byte every few ms; with child, it starts itself again
        {
            if (a.Length > 3) Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "work \"" + a[1] + ".child\" " + a[2]) { UseShellExecute = false });
            Stopwatch w = Stopwatch.StartNew();
            using (FileStream f = new FileStream(a[1], FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                while (w.ElapsedMilliseconds < int.Parse(a[2])) { f.WriteByte(1); f.Flush(); Thread.Sleep(5); }
            return 0;
        }
        return 1;
    }
}
