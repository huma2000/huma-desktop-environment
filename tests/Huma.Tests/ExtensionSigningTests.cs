using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Huma.Core;

namespace Huma.Tests;

/// <summary>v0.36: the Command Palette extension signed on the user's PC (no paid certificate, no Store).</summary>
public class ExtensionSigningTests
{
    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Huma.sln"))) root = root.Parent;
        Assert.NotNull(root);
        return root!.FullName;
    }

    [Fact]
    public void The_certificate_signs_code_only_and_has_its_key_in_memory()
    {
        using var certificate = ExtensionSigning.NewCertificate();
        Assert.Equal(ExtensionSigning.Subject, certificate.Subject);
        Assert.Equal(certificate.Subject, certificate.Issuer);
        Assert.True(certificate.HasPrivateKey);
        Assert.NotNull(certificate.GetRSAPublicKey()); // Windows' app signing wants RSA, not elliptic curves
        var usage = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single();
        Assert.Equal(["1.3.6.1.5.5.7.3.3"], usage.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Select(o => o.Value));
        var basic = certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        Assert.False(basic.CertificateAuthority); // it can't vouch for any other certificate
        Assert.True(certificate.NotAfter > DateTime.Now.AddYears(40));
    }

    [Fact]
    public void Each_certificate_is_new()
    {
        using var one = ExtensionSigning.NewCertificate();
        using var two = ExtensionSigning.NewCertificate();
        Assert.NotEqual(one.Thumbprint, two.Thumbprint);
    }

    [Fact]
    public void The_exported_certificate_has_no_key()
    {
        using var certificate = ExtensionSigning.NewCertificate();
        using var exported = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
        Assert.False(exported.HasPrivateKey);
    }

    [Fact]
    public void The_package_names_the_certificate_as_its_publisher()
    {
        var manifest = XDocument.Load(Path.Combine(Root(), "src", "Huma.CommandPalette", "Package", "AppxManifest.xml"));
        XNamespace ns = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        Assert.Equal(ExtensionSigning.Subject, manifest.Root!.Element(ns + "Identity")!.Attribute("Publisher")!.Value);
    }

    [Fact]
    public void Uninstalling_removes_the_certificates_with_the_helper()
    {
        var installer = File.ReadAllText(Path.Combine(Root(), "installer", "Package.wxs"));
        Assert.Contains($"ExeCommand=\"{AdminProtocol.Forget}\"", installer);
        Assert.DoesNotContain("powershell.exe", installer);
    }
}
