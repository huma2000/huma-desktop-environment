using System.ComponentModel;
using P = Huma.Core.DungeonProtocol;

namespace MagicDungeons.Services;

/// <summary>What the guard says about the vault and this account.</summary>
internal sealed record GuardStatus(bool Vault, bool Hello);

/// <summary>A guard's answer to a secret: ok, wrong (and the wait), or why not.</summary>
internal sealed record Answer(string Verb, int Wait = 0, string? Why = null)
{
    public bool Ok => Verb == P.Ok;
}

/// <summary>Magic dungeons' guard as the settings page uses it (replaced in tests). Every call may wait on the pipe: off the UI thread.</summary>
internal interface IDungeonGuard
{
    /// <summary>The service is there (Windows' own record of it).</summary>
    bool Installed { get; }
    /// <summary>Null: the guard didn't answer.</summary>
    GuardStatus? Status();
    /// <summary>What's locked, each with its state; null if the guard didn't answer.</summary>
    IReadOnlyList<(string Program, string State)>? List();
    /// <summary>The vault made: the recovery code, or why not.</summary>
    (string? Code, string? Why) Setup(string everyday, string master);
    /// <summary>A new everyday password, by the master password or recovery code, or by Hello's signature (<paramref name="byHello"/>).</summary>
    Answer Reset(string secret, string everyday, bool byHello);
    /// <summary>What this account's Windows Hello signs; null if it has none.</summary>
    byte[]? HelloSalt();
    void RemoveHello();
    /// <summary>Locking or setting free begun: the pipe, once the guard asks for the password; or why not.</summary>
    (Stream? Pipe, string? Why) Begin(string verb, string program);
    /// <summary>The administrator helper's job (<see cref="AdminProtocol.DungeonsOn"/> or off): its exit code. Throws 1223 if Windows' prompt said no.</summary>
    Task<int> AsAdministratorAsync(string job);
}

/// <summary>The installed guard, over its pipe.</summary>
internal sealed class DungeonGuard : IDungeonGuard
{
    public bool Installed => P.InstalledGuard() is not null;

    private static T? Ask<T>(Func<Stream, T?> talk) where T : class
    {
        try
        {
            using var pipe = P.Connect();
            return talk(pipe);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("Magic dungeons' guard didn't answer", ex);
            return null;
        }
    }

    public GuardStatus? Status() => Ask(pipe =>
    {
        P.Write(pipe, P.Status);
        return P.Read(pipe) is (P.Ok, [var vault, var hello]) ? new GuardStatus(vault == P.Yes, hello == P.Yes) : null;
    });

    public IReadOnlyList<(string Program, string State)>? List() => Ask<IReadOnlyList<(string, string)>>(pipe =>
    {
        P.Write(pipe, P.List);
        if (P.Read(pipe) is not (P.Ok, var fields)) return null!;
        var list = new List<(string, string)>();
        for (var i = 0; i + 1 < fields.Length; i += 2) list.Add((fields[i], fields[i + 1]));
        return list;
    });

    public (string? Code, string? Why) Setup(string everyday, string master) => Ask(pipe =>
    {
        P.Write(pipe, P.Setup, everyday, master);
        return P.Read(pipe) switch
        {
            (P.Ok, [var code]) => Tuple.Create<string?, string?>(code, null),
            (P.No, [var why]) => Tuple.Create<string?, string?>(null, why),
            _ => Tuple.Create<string?, string?>(null, Loc.Get("DungeonNoGuard")),
        };
    }) is { } answer ? (answer.Item1, answer.Item2) : (null, Loc.Get("DungeonNoGuard"));

    public Answer Reset(string secret, string everyday, bool byHello) => Ask(pipe =>
    {
        if (byHello) P.Write(pipe, P.Reset, secret, everyday, P.Hello);
        else P.Write(pipe, P.Reset, secret, everyday);
        return Read(pipe);
    }) ?? new Answer(P.No, Why: Loc.Get("DungeonNoGuard"));

    private static Answer Read(Stream pipe) => P.Read(pipe) switch
    {
        (P.Ok, _) => new Answer(P.Ok),
        (P.Wrong, [var wait]) => new Answer(P.Wrong, int.TryParse(wait, out var s) ? s : 0),
        (P.No, [var why]) => new Answer(P.No, Why: why),
        _ => new Answer(P.No, Why: Loc.Get("DungeonNoGuard")),
    };

    public byte[]? HelloSalt() => Ask(pipe =>
    {
        P.Write(pipe, P.HelloSalt);
        try { return P.Read(pipe) is (P.Ok, [var salt]) ? Convert.FromBase64String(salt) : null; }
        catch (FormatException) { return null; }
    });

    public void RemoveHello() => Ask<object>(pipe =>
    {
        P.Write(pipe, P.HelloRemove);
        P.Read(pipe);
        return new object();
    });

    public (Stream? Pipe, string? Why) Begin(string verb, string program)
    {
        try
        {
            var pipe = P.Connect();
            P.Write(pipe, verb, program);
            switch (P.Read(pipe))
            {
                case (P.Ask, _):
                    return (pipe, null);
                case (P.No, [var why]):
                    pipe.Dispose();
                    return (null, why);
                default:
                    pipe.Dispose();
                    return (null, Loc.Get("DungeonNoGuard"));
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("Magic dungeons' guard didn't answer", ex);
            return (null, Loc.Get("DungeonNoGuard"));
        }
    }

    public Task<int> AsAdministratorAsync(string job) => AdminHelper.RunAsync(job);
}
