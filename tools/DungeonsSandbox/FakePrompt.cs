// Stands in for Huma.exe in the Sandbox tests (HDE's own prompt needs a person at the screen), whether
// the launcher or the guard started it: Huma.exe --dungeon-ask "<program>" [--again <seconds>] answers with the first line of
// C:\Shared\answers.txt (taken away), as the secret line the guard expects; nothing if there's none.
// Every time it's asked is written to C:\Shared\asked.txt. Compiled with .NET Framework's csc.
using System;
using System.IO;
using System.Linq;
using System.Text;

static class FakePrompt
{
    static int Main(string[] args)
    {
        const string answers = @"C:\Shared\answers.txt";
        File.AppendAllText(@"C:\Shared\asked.txt", string.Join(" ", args) + " by " + Environment.UserName + "\r\n");
        if (args.Length < 2 || args[0] != "--dungeon-ask" || !File.Exists(answers)) return 1;
        var lines = File.ReadAllLines(answers);
        if (lines.Length == 0) return 1;
        File.WriteAllLines(answers, lines.Skip(1));
        Console.Out.Write("secret\t" + B64("password") + "\t" + B64(lines[0]) + "\n");
        return 0;
    }

    static string B64(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)); }
}
