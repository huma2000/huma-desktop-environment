using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Huma.Core;

/// <summary>
/// Signs the Command Palette extension's package on this PC, for copies of HDE that don't ship it
/// signed. Windows installs a package only when it's signed by a certificate the PC trusts (or, from
/// loose files, with developer mode on). So: a certificate is made in memory for this one package,
/// the package is signed with it, the certificate (without its key) is trusted on this PC for
/// installing apps (Trusted People, never as a root), and the key is thrown away. Nothing else can
/// ever be signed with that certificate. Trusting it is the one step that asks for permission.
/// </summary>
internal static class ExtensionSigning
{
    /// <summary>Must be the package manifest's Publisher (Package/AppxManifest.xml).</summary>
    public const string Subject = "CN=Jardines";

    /// <summary>How HDE's certificates are told apart in the store (the installer removes them by it too).</summary>
    public const string FriendlyName = "HUMA Desktop Environment - Command Palette extension";

    /// <summary>A new certificate for signing one package: RSA (as Windows wants), code signing only, its key in memory.</summary>
    public static X509Certificate2 NewCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
        // No time stamp (that needs the network), so it stays valid for as long as the package is kept.
        return request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(50));
    }

    /// <summary>Signs the package at <paramref name="path"/> with a new certificate; returns the certificate, without its key.</summary>
    public static byte[] SignWithNewCertificate(string path)
    {
        using var certificate = NewCertificate();
        var hr = Sign(path, certificate);
        if (hr != 0) throw Marshal.GetExceptionForHR(hr) ?? new Win32Exception(hr);
        return certificate.Export(X509ContentType.Cert);
    }

    /// <summary>
    /// Trusts the certificate on this PC for installing apps, in place of any HDE put there before.
    /// Asks for permission (Windows PowerShell, elevated). The result is the error text, or null.
    /// </summary>
    public static async Task<string?> TrustAsync(byte[] certificate)
    {
        // Only Base64 goes into the command: no file names, nothing that could end a string.
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            try {
                $c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (,[Convert]::FromBase64String('{{Convert.ToBase64String(certificate)}}'))
                $c.FriendlyName = '{{FriendlyName}}'
                $s = New-Object System.Security.Cryptography.X509Certificates.X509Store 'TrustedPeople', 'LocalMachine'
                $s.Open('ReadWrite')
                foreach ($o in @($s.Certificates)) { if ($o.FriendlyName -eq $c.FriendlyName -and $o.Thumbprint -ne $c.Thumbprint) { $s.Remove($o) } }
                $s.Add($c)
                $s.Close()
                exit 0
            } catch { exit 1 }
            """;
        try
        {
            var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand "
                    + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
            };
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            if (process.ExitCode == 0) return null;
            Log.Error($"Trusting the extension's certificate failed ({process.ExitCode})");
            return Loc.Get("HumaPaletteTrustFailed");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // the permission prompt was declined
        {
            return Loc.Get("HumaPaletteNoPermission");
        }
        catch (Exception ex)
        {
            Log.Error("Trusting the extension's certificate failed", ex);
            return ex.Message;
        }
    }

    /// <summary>Whether this PC trusts a certificate HDE made for the extension.</summary>
    public static bool Trusted()
    {
        try
        {
            using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            return store.Certificates.Any(c => c.FriendlyName == FriendlyName);
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------ SignerSignEx2 (what signtool uses)
    // A package (.msix) needs APPX_SIP_CLIENT_DATA as its SIP data, which Windows PowerShell's
    // Set-AuthenticodeSignature doesn't give, so the signing call is made here.

    [StructLayout(LayoutKind.Sequential)] private unsafe struct SignerFileInfo { public uint cbSize; public char* fileName; public IntPtr file; }
    [StructLayout(LayoutKind.Sequential)] private unsafe struct SignerSubjectInfo { public uint cbSize; public uint* index; public uint choice; public SignerFileInfo* fileInfo; }
    [StructLayout(LayoutKind.Sequential)] private unsafe struct SignerCertStoreInfo { public uint cbSize; public IntPtr signingCert; public uint policy; public IntPtr store; }
    [StructLayout(LayoutKind.Sequential)] private unsafe struct SignerCert { public uint cbSize; public uint choice; public SignerCertStoreInfo* storeInfo; public IntPtr hwnd; }
    [StructLayout(LayoutKind.Sequential)] private unsafe struct SignerSignatureInfo { public uint cbSize; public uint algorithm; public uint attributeChoice; public IntPtr attributes; public IntPtr authenticated; public IntPtr unauthenticated; }
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct SignerSignEx2Params
    {
        public uint flags; public SignerSubjectInfo* subject; public SignerCert* cert; public SignerSignatureInfo* signature;
        public IntPtr provider; public uint timestampFlags; public IntPtr timestampOid; public IntPtr timestampUrl;
        public IntPtr attributes; public IntPtr sipData; public IntPtr* context; public IntPtr policy; public IntPtr reserved;
    }
    [StructLayout(LayoutKind.Sequential)] private unsafe struct AppxSipClientData { public SignerSignEx2Params* parameters; public IntPtr appxSipState; }

    private const uint SubjectFile = 1, CertStore = 2, CertPolicyChain = 2, Sha256 = 0x800C;

    [DllImport("mssign32.dll")]
    private static extern unsafe int SignerSignEx2(uint flags, SignerSubjectInfo* subject, SignerCert* cert, SignerSignatureInfo* signature,
        IntPtr provider, uint timestampFlags, IntPtr timestampOid, IntPtr timestampUrl, IntPtr attributes, void* sipData,
        IntPtr* context, IntPtr policy, IntPtr reserved);

    [DllImport("mssign32.dll")]
    private static extern int SignerFreeSignerContext(IntPtr context);

    private static unsafe int Sign(string path, X509Certificate2 certificate)
    {
        fixed (char* name = path)
        {
            uint index = 0;
            var file = new SignerFileInfo { cbSize = (uint)sizeof(SignerFileInfo), fileName = name };
            var subject = new SignerSubjectInfo { cbSize = (uint)sizeof(SignerSubjectInfo), index = &index, choice = SubjectFile, fileInfo = &file };
            var storeInfo = new SignerCertStoreInfo { cbSize = (uint)sizeof(SignerCertStoreInfo), signingCert = certificate.Handle, policy = CertPolicyChain };
            var cert = new SignerCert { cbSize = (uint)sizeof(SignerCert), choice = CertStore, storeInfo = &storeInfo };
            var signature = new SignerSignatureInfo { cbSize = (uint)sizeof(SignerSignatureInfo), algorithm = Sha256 };
            var context = IntPtr.Zero;
            var parameters = new SignerSignEx2Params { subject = &subject, cert = &cert, signature = &signature, context = &context };
            var sip = new AppxSipClientData { parameters = &parameters };
            try
            {
                return SignerSignEx2(0, &subject, &cert, &signature, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, &sip, &context, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                if (sip.appxSipState != IntPtr.Zero) Marshal.Release(sip.appxSipState);
                if (context != IntPtr.Zero) SignerFreeSignerContext(context);
            }
        }
    }
}
