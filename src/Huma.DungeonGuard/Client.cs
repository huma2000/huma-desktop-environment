using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// The guard's command line, for administrators and tests until HDE's own settings do it: it asks
/// the running guard, as whoever runs it. Passwords are read from the input, one a line, never from
/// the command line (which any program can read).
/// </summary>
internal static class Client
{
    private const string Usage = """
        Magic dungeons (HUMA Desktop Environment). The guard runs as a service; this asks it.
          setup              the password, then the master password, from the input: prints the recovery code
          lock <program>     the password from the input
          free <program>     the password from the input
          reset              the master password or recovery code, then the new password, from the input
          state <program>
          list
        """;

    public static int Run(string[] args)
    {
        try
        {
            return args switch
            {
                ["setup"] => Ask(P.Setup, [Line(), Line()], answer => Console.WriteLine("Recovery code (keep it somewhere safe): " + answer[0])),
                ["lock" or "free", var program] => Ask(args[0] == "lock" ? P.Lock : P.Free, [Path.GetFullPath(program)], _ => Console.WriteLine("Done"), Line()),
                ["reset"] => Ask(P.Reset, [Line(), Line()], _ => Console.WriteLine("Done")),
                ["state", var program] => Ask(P.State, [Path.GetFullPath(program)], answer => Console.WriteLine(answer[0])),
                ["list"] => Ask(P.List, [], answer =>
                {
                    for (var i = 0; i + 1 < answer.Length; i += 2) Console.WriteLine($"{answer[i + 1],-10} {answer[i]}");
                }),
                _ => Fail(Usage, 2),
            };
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail(ex.Message, 4);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            return Fail("Magic dungeons' guard isn't running (" + ex.Message + ")", 3);
        }
    }

    private static string Line() => Console.ReadLine() ?? "";

    private static int Ask(string verb, string[] fields, Action<string[]> done, string? secret = null)
    {
        using var pipe = P.Connect();
        P.Write(pipe, verb, fields);
        while (true)
        {
            switch (P.Read(pipe))
            {
                case (P.Ok, var answer):
                    done(answer);
                    return 0;
                case (P.Ask, _) when secret is not null:
                    P.Write(pipe, P.Secret, P.Password, secret);
                    secret = null; // asked again only if it was wrong
                    break;
                case (P.Wrong, var wait):
                    return Fail($"That isn't it{(wait is [var s] && s != "0" ? $" (wait {s} seconds before trying again)" : "")}", 1);
                case (P.No, var why):
                    return Fail(why.FirstOrDefault() ?? "Refused", 1);
                default:
                    return Fail("No answer", 3);
            }
        }
    }

    private static int Fail(string what, int code)
    {
        Console.Error.WriteLine(what);
        return code;
    }
}
