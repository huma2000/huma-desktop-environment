using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Huma.Core;

namespace Huma.AdminHelper;

/// <summary>
/// The certificate HDE made to sign its Command Palette extension on this PC, trusted for installing
/// apps (Trusted People, never as a root). Nothing but such a certificate is let in.
/// </summary>
internal static class CertificateJob
{
    /// <summary>Trusts the certificate (Base64), in place of any HDE put there before.</summary>
    public static int Trust(string? text, StoreLocation where = StoreLocation.LocalMachine)
    {
        if (text is null) return AdminProtocol.Refused;
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(text));
            if (!IsHdes(certificate)) return AdminProtocol.Refused;
            certificate.FriendlyName = AdminProtocol.CertificateName;
            using var store = new X509Store(StoreName.TrustedPeople, where);
            store.Open(OpenFlags.ReadWrite);
            store.Add(certificate);
            Remove(store, except: certificate.Thumbprint);
            return AdminProtocol.Done;
        }
        catch (FormatException)
        {
            return AdminProtocol.Refused;
        }
        catch (CryptographicException)
        {
            return AdminProtocol.Failed;
        }
    }

    /// <summary>Removes every certificate HDE put there (uninstalling).</summary>
    public static int Forget(StoreLocation where = StoreLocation.LocalMachine)
    {
        try
        {
            using var store = new X509Store(StoreName.TrustedPeople, where);
            store.Open(OpenFlags.ReadWrite);
            Remove(store, except: null);
            return AdminProtocol.Done;
        }
        catch (CryptographicException)
        {
            return AdminProtocol.Failed;
        }
    }

    private static void Remove(X509Store store, string? except)
    {
        foreach (var old in store.Certificates)
            if (old.FriendlyName == AdminProtocol.CertificateName && old.Subject == AdminProtocol.CertificateSubject && old.Thumbprint != except) store.Remove(old);
    }

    /// <summary>As HDE makes them: its name, issued by itself, RSA, for signing code and nothing else, and not for vouching for others.</summary>
    internal static bool IsHdes(X509Certificate2 certificate) =>
        certificate.Subject == AdminProtocol.CertificateSubject
        && certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData)
        && !certificate.HasPrivateKey
        && certificate.GetKeyAlgorithm() == "1.2.840.113549.1.1.1" // RSA
        && certificate.Extensions.OfType<X509BasicConstraintsExtension>().ToList() is [{ CertificateAuthority: false }]
        && certificate.Extensions.OfType<X509KeyUsageExtension>().ToList() is [{ KeyUsages: X509KeyUsageFlags.DigitalSignature }]
        && certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().ToList() is [{ EnhancedKeyUsages: { Count: 1 } usages }]
        && usages[0].Value == AdminProtocol.CodeSigning;
}
