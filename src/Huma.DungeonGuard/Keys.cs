using System.Security.Cryptography;
using P = Huma.Core.DungeonProtocol;

namespace Huma.DungeonGuard;

/// <summary>
/// Every secret given to the guard is tried here, whoever asks (a launcher, HDE, a start stopped
/// while its program was open), so wrong ones slow everyone down the same way.
/// </summary>
internal sealed class Keys(Store store)
{
    public Throttle Throttle { get; } = new();

    /// <summary>
    /// The private key if <paramref name="secret"/> opens the vault for <paramref name="user"/>: a typed
    /// password (the everyday one or the master one) or what their Windows Hello signed. Else null, and
    /// how many seconds to wait before the next try (also when it's asked too soon, without trying).
    /// <paramref name="typed"/>: which typed ones are taken (the everyday and the master one, unless said).
    /// </summary>
    public (RSA? Key, int Wait) Try(string user, string kind, string secret, string[]? typed = null)
    {
        if (Throttle.Wait is var wait and > 0) return (null, wait);
        var vault = Vault.Load(store);
        RSA? key;
        if (kind == P.Hello)
        {
            try { key = vault.OpenHello(user, Convert.FromBase64String(secret)); }
            catch (FormatException) { key = null; }
        }
        else key = vault.Open(secret, typed ?? [P.Password, P.Master]);
        Throttle.Tried(key is not null);
        if (key is null) store.Note($"a wrong {(kind == P.Hello ? "Windows Hello" : "password")} from {user}");
        return (key, Throttle.Wait);
    }

    /// <summary>A check by the master password or the recovery code (<paramref name="then"/> tries it), counted with the rest: whether it was right, and the wait.</summary>
    public (bool Right, int Wait) TryMaster(string user, Func<Vault, bool> then)
    {
        if (Throttle.Wait is var wait and > 0) return (false, wait);
        var right = then(Vault.Load(store));
        Throttle.Tried(right);
        if (!right) store.Note($"a wrong master password or code from {user}");
        return (right, Throttle.Wait);
    }
}

/// <summary>
/// Wrong secrets make the next try wait: none for the first three, then 1, 2, 4… up to 30 seconds,
/// for everyone (the guard is the only way to the vault, so it's the only place to slow guessing).
/// </summary>
internal sealed class Throttle
{
    private int _wrong;
    private DateTime _until = DateTime.MinValue;
    public Func<DateTime> Now = () => DateTime.UtcNow;

    /// <summary>Seconds still to wait before the next try.</summary>
    public int Wait { get { lock (this) return Math.Max(0, (int)Math.Ceiling((_until - Now()).TotalSeconds)); } }

    public void Tried(bool right)
    {
        lock (this)
        {
            if (right)
            {
                _wrong = 0;
                _until = DateTime.MinValue;
                return;
            }
            _wrong++;
            if (_wrong > 3) _until = Now().AddSeconds(Math.Min(30, 1 << Math.Min(_wrong - 4, 5)));
        }
    }
}
