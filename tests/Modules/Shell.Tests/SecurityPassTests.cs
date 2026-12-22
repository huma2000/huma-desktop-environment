using Huma.Core;
using Huma.Core.Native;

namespace Shell.Tests;

/// <summary>Third security pass: what other apps put in notifications, and what reaches a command line.</summary>
public class SecurityPassTests
{
    [Theory]
    [InlineData("https://example.com/", true)]
    [InlineData("mailto:someone@example.com", true)]
    [InlineData("contoso-app:open?id=3", true)]
    [InlineData("file:///C:/Users/Public/run.exe", false)]
    [InlineData(@"C:\Windows\System32\cmd.exe", false)]
    [InlineData(@"\\attacker.invalid\share\run.exe", false)]
    [InlineData("file://attacker.invalid/share/run.exe", false)]
    [InlineData("//attacker.invalid/share", false)]
    [InlineData("ms-msdt:/id PCWDiagnostic", false)]
    [InlineData("search-ms:query=x&crumb=location:\\\\attacker.invalid\\s", false)]
    [InlineData("shell:startup", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ms-word:ofe|u|https://attacker.invalid/doc.docx", false)]
    [InlineData("MS-EXCEL:ofv|u|\\\\attacker.invalid\\s\\book.xlsx", false)]
    [InlineData("ldap://attacker.invalid/", false)]
    [InlineData("ms-settings:display", true)]
    [InlineData("not a link", false)]
    public void Notification_clicks_open_only_addresses_that_cant_start_programs(string address, bool opened) =>
        Assert.Equal(opened, ToastActivation.SafeAddress(address));

    [Fact]
    public void A_refused_address_opens_the_app_instead() =>
        Assert.Equal(ToastActivation.Way.Start, ToastActivation.WayFor("Contoso.App", "file:///C:/run.exe", "protocol", false));

    [Theory]
    [InlineData(@"\\attacker.invalid\share\a.png")]
    [InlineData("file://attacker.invalid/share/a.png")]
    [InlineData(@"\\?\UNC\attacker.invalid\share\a.png")]
    [InlineData(@"\\.\pipe\something")]
    [InlineData("//attacker.invalid/share/a.png")]
    [InlineData("relative\\a.png")]
    public void Notification_pictures_never_come_from_another_computer(string source) =>
        Assert.Null(LocalFile.Find(source));

    [Fact]
    public void Notification_xml_with_a_DTD_is_refused()
    {
        var xml = """<?xml version="1.0"?><!DOCTYPE toast [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">]><toast><visual><binding template="ToastGeneric"><text>&b;</text></binding></visual></toast>""";
        Assert.Null(ToastStore.Parse(1, "Contoso.App", xml, DateTime.UtcNow));
    }
}
