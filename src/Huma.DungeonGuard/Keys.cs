using System.Security.Cryptography;
using System.Text.Json;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// Every secret given to the guard is tried here, whoever asks (a launcher, HDE, a start stopped
/// while its program was open), so an account's wrong ones slow it down the same way wherever they come from.
/// </summary>
internal sealed class Keys(Store store)
{
    public Throttle Throttle { get; } = new(Path.Combine(store.Root, "throttle.json"));

    /// <summary>
    /// One try at a time for each account, from asking whether it may try to counting the answer: else
    /// guesses sent over many connections at once would all be let through before any was counted.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _turns = new(StringComparer.OrdinalIgnoreCase);

    private object Turn(string user) => _turns.GetOrAdd(user, _ => new object());

    /// <summary>
    /// The private key if <paramref name="secret"/> opens the vault for <paramref name="user"/>: a typed
    /// password (the everyday one or the master one) or what their Windows Hello signed. Else null, and
    /// how many seconds to wait before the next try (also when it's asked too soon, without trying).
    /// <paramref name="typed"/>: which typed ones are taken (the everyday and the master one, unless said).
    /// </summary>
    public (RSA? Key, int Wait) Try(string user, string kind, string secret, string[]? typed = null)
    {
        lock (Turn(user)) return TryNow(user, kind, secret, typed);
    }

    private (RSA? Key, int Wait) TryNow(string user, string kind, string secret, string[]? typed)
    {
        if (Throttle.Wait(user) is var wait and > 0) return (null, wait);
        var vault = Vault.Load(store);
        RSA? key;
        if (kind == P.Hello)
        {
            try { key = vault.OpenHello(user, Convert.FromBase64String(secret)); }
            catch (FormatException) { key = null; }
        }
        else key = vault.Open(secret, typed ?? [P.Password, P.Master]);
        Throttle.Tried(user, key is not null);
        if (key is null) store.Note($"a wrong {(kind == P.Hello ? "Windows Hello" : "password")} from {user}");
        return (key, Throttle.Wait(user));
    }

    /// <summary>A check by the master password or the recovery code (<paramref name="then"/> tries it), counted with the rest: whether it was right, and the wait.</summary>
    public (bool Right, int Wait) TryMaster(string user, Func<Vault, bool> then)
    {
        lock (Turn(user))
        {
            if (Throttle.Wait(user) is var wait and > 0) return (false, wait);
            var right = then(Vault.Load(store));
            Throttle.Tried(user, right);
            if (!right) store.Note($"a wrong master password or code from {user}");
            return (right, Throttle.Wait(user));
        }
    }
}

/// <summary>
/// Wrong secrets make that account's next try wait: none for the first three, then 1, 2, 4… seconds,
/// up to a quarter of an hour. Counted for each account (so one can't keep the others out), kept in
/// the store (a restart doesn't start again), and forgotten after a day without a wrong one. The
/// guard is the only way to the vault, so it's the only place to slow guessing.
/// </summary>
internal sealed class Throttle(string? path = null)
{
    /// <summary>The longest wait, in seconds.</summary>
    public const int Longest = 15 * 60;

    /// <summary>A day without a wrong secret and an account's count starts again.</summary>
    public static readonly TimeSpan Forgotten = TimeSpan.FromDays(1);

    public sealed record Count(int Wrong, DateTime Until, DateTime Last);

    public Func<DateTime> Now = () => DateTime.UtcNow;
    private Dictionary<string, Count>? _counts;

    /// <summary>Seconds <paramref name="user"/> must still wait before the next try.</summary>
    public int Wait(string user)
    {
        lock (this)
            return Counts().TryGetValue(user, out var count) ? Math.Max(0, (int)Math.Ceiling((count.Until - Now()).TotalSeconds)) : 0;
    }

    public void Tried(string user, bool right)
    {
        lock (this)
        {
            var counts = Counts();
            if (right)
            {
                if (counts.Remove(user)) Save();
                return;
            }
            var now = Now();
            var wrong = (counts.TryGetValue(user, out var was) && now - was.Last < Forgotten ? was.Wrong : 0) + 1;
            var until = wrong > 3 ? now.AddSeconds(Math.Min(Longest, 1L << Math.Min(wrong - 4, 20))) : DateTime.MinValue;
            counts[user] = new Count(wrong, until, now);
            foreach (var old in counts.Where(c => now - c.Value.Last >= Forgotten).Select(c => c.Key).ToList()) counts.Remove(old);
            Save();
        }
    }

    private Dictionary<string, Count> Counts()
    {
        if (_counts is not null) return _counts;
        try
        {
            _counts = path is not null && File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), StoreJson.Default.DictionaryStringCount) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { _counts = null; } // a damaged file: counted from now on
        return _counts ??= new(StringComparer.OrdinalIgnoreCase);
    }

    private void Save()
    {
        if (path is null || _counts is null) return;
        try { Store.WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(_counts, StoreJson.Default.DictionaryStringCount)); }
        catch (IOException) { /* kept in memory all the same */ }
    }
}
