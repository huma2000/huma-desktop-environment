using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Security.Principal;
using Windows.Security.Credentials;

namespace Dungeons;

/// <summary>
/// Windows Hello as a key, not as a yes or no that any program could fake: a key only Hello uses signs
/// the slot's random bytes, always with the same result (RSA, PKCS #1), and that's what opens the vault.
/// </summary>
internal static class Hello
{
    private const string Name = "MagicDungeonsPrototype";
    private static string Who => WindowsIdentity.GetCurrent().User!.Value;

    public static byte[]? Salt(Vault vault) => vault.Data.Slots.FirstOrDefault(s => s.Kind == Vault.Hello && s.Who == Who)?.Salt;

    public static async Task<RSA?> Open(Vault vault)
    {
        if (Salt(vault) is not { } salt) return null;
        var key = await KeyCredentialManager.OpenAsync(Name);
        return key.Status == KeyCredentialStatus.Success && await Sign(key.Credential, salt) is { } signature ? vault.OpenHello(Who, signature) : null;
    }

    private static async Task<byte[]?> Sign(KeyCredential key, byte[] what)
    {
        var signed = await key.RequestSignAsync(what.AsBuffer());
        Console.WriteLine($"  signing: {signed.Status}");
        return signed.Status == KeyCredentialStatus.Success ? signed.Result.ToArray() : null;
    }

    /// <summary>Makes a key, opens a vault with it, and removes the key. Windows asks up to three times.</summary>
    public static async Task<int> Test()
    {
        Console.WriteLine("supported: " + await KeyCredentialManager.IsSupportedAsync());
        var made = await KeyCredentialManager.RequestCreateAsync(Name, KeyCredentialCreationOption.ReplaceExisting);
        Console.WriteLine("key made: " + made.Status);
        if (made.Status != KeyCredentialStatus.Success) return 1;
        try
        {
            Console.WriteLine("proof that it's in the security chip (TPM): " + (await made.Credential.GetAttestationAsync()).Status);
            var salt = RandomNumberGenerator.GetBytes(32);
            if (await Sign(made.Credential, salt) is not { } first) return 1;
            var (vault, _) = Vault.Create("everyday", "the master one");
            Console.WriteLine("allowed by the everyday password (should be False): " + vault.AddHello("everyday", Who, salt, first));
            Console.WriteLine("allowed by the master password: " + vault.AddHello("the master one", Who, salt, first));
            using var opened = await Open(Vault.Load());
            Console.WriteLine("the vault opens with Hello: " + (opened is not null));
            return opened is null ? 1 : 0;
        }
        finally
        {
            await KeyCredentialManager.DeleteAsync(Name);
            Console.WriteLine("key removed");
        }
    }
}
