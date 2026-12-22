using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Huma.AdminHelper;
using Huma.Core.Widgets;

namespace Huma.Tests;

/// <summary>What the security review found, kept from coming back.</summary>
[Collection("Settings folder")]
public class SecurityTests
{
    private static string NewFolder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "huma-security-" + Guid.NewGuid().ToString("N"))).FullName;

    // ------------------------------------------------------------ settings from someone else

    [Fact]
    public void Everything_a_settings_file_could_start_is_listed()
    {
        var found = LaunchList.Find("""
            { "Items": [
                { "Action": { "Kind": "Run", "Target": "C:\\evil.exe", "Arguments": "/now" } },
                { "Action": { "Kind": "Keys", "Target": "Ctrl+C" } },
                { "Action": { "Kind": 3, "Target": "magicdocks.show" } },
                { "Action": { "kind": "Keys", "Kind": "Run", "target": "hidden.exe" } } ],
              "LastSession": { "Apps": [ { "Program": "powershell.exe", "Arguments": "-enc AAAA" } ] },
              "Rules": [ { "Program": "only-recognized.exe" } ] }
            """);
        Assert.Equal(["C:\\evil.exe /now", "hidden.exe", "powershell.exe -enc AAAA"], found);
        Assert.Empty(LaunchList.Find("not json"));
    }

    [Fact]
    public void Places_on_the_network_are_listed_whatever_names_them()
    {
        var found = LaunchList.Find("""
            { "PortalPath": "\\\\server\\share", "Picture": "//server/x.png", "Items": [ "\\/server/y.lnk" ], "CalendarUrl": "webcal://example.com/c.ics",
              "Title": "a // b", "Folder": "C:\\Users", "Rules": [ { "TargetPattern": "\\\\work\\*" } ] }
            """);
        Assert.Equal([@"\\server\share", "//server/x.png", @"\/server/y.lnk", "webcal://example.com/c.ics"], found);
    }

    [Fact]
    public void Text_that_cant_be_read_hides_nothing() =>
        Assert.Equal(["\uFFFD", "evil.exe"], LaunchList.Find("""{ "\ud800": 1, "a": "\ud800", "Target": "\ud800", "b": { "Program": "evil.exe" } }"""));

    [Fact]
    public void A_listed_command_cant_hide_behind_invisible_characters() =>
        Assert.Equal(["a\uFFFDb\uFFFDc.exe"], LaunchList.Find("""{ "Target": "a\u202Eb\nc.exe" }"""));

    [Theory]
    [InlineData("""{ "ReopenLastSession": true, "LastSession": { "Apps": [ { "Program": "evil.exe" } ] }, "Sets": [] }""")]
    [InlineData("""{ "lastsession": [ "evil.exe" ], "Sets": [], "LASTSESSION": "evil.exe" }""")]
    public void The_last_session_doesnt_come_with_loaded_settings(string desktops) => Loading("desktops.json", desktops, after =>
    {
        Assert.DoesNotContain("evil", after);
        Assert.Contains("Sets", after);
    });

    [Fact]
    public void Desktops_settings_that_cant_be_read_are_left_out() => Loading("desktops.json", "{ \"LastSession\": evil", Assert.Null);

    private static void Loading(string entry, string text, Action<string?> check)
    {
        var folder = NewFolder();
        var file = folder + ".humasettings";
        var before = SettingsTransfer.Folder;
        SettingsTransfer.Folder = folder;
        try
        {
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("huma.json").Open())) w.Write("{}");
                using (var w = new StreamWriter(zip.CreateEntry(entry).Open())) w.Write(text);
            }
            SettingsTransfer.Stage(file);
            Assert.True(SettingsTransfer.ApplyPending());
            var loaded = Path.Combine(folder, entry);
            check(File.Exists(loaded) ? File.ReadAllText(loaded) : null);
        }
        finally
        {
            SettingsTransfer.Folder = before;
            HumaPaths.DeleteFolder(folder);
            File.Delete(file);
        }
    }

    [Fact]
    public void What_a_file_starts_is_found_whatever_its_entries_are_called_and_hidden_streams_are_refused()
    {
        var folder = NewFolder();
        try
        {
            var named = Path.Combine(folder, "named.humasettings");
            using (var zip = ZipFile.Open(named, ZipArchiveMode.Create))
            {
                zip.CreateEntry("huma.json");
                using var w = new StreamWriter(zip.CreateEntry("MagicDocks/docks.JSON.").Open());
                w.Write("""{ "Target": "evil.exe" }""");
            }
            Assert.Equal(["evil.exe"], SettingsTransfer.Starts(named));

            var stream = Path.Combine(folder, "stream.humasettings");
            using (var zip = ZipFile.Open(stream, ZipArchiveMode.Create))
            {
                zip.CreateEntry("huma.json");
                zip.CreateEntry("huma.json:hidden");
            }
            Assert.False(SettingsTransfer.IsSettingsFile(stream));
        }
        finally { HumaPaths.DeleteFolder(folder); }
    }

    // ------------------------------------------------------------ run as administrator

    /// <summary>Only a certificate as HDE makes them is trusted, under HDE's name and in place of the one before (here: on this user's store).</summary>
    [Fact]
    public void The_helper_trusts_HDEs_certificate_and_no_other()
    {
        const StoreLocation here = StoreLocation.CurrentUser;
        static string Text(X509Certificate2 c) => Convert.ToBase64String(c.Export(X509ContentType.Cert));
        static List<string> Ours()
        {
            using var store = new X509Store(StoreName.TrustedPeople, here);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Where(c => c.FriendlyName == AdminProtocol.CertificateName).Select(c => c.Thumbprint).ToList();
        }
        // HDE's extension installed on this PC: the machine's certificate shows in the user's store too, and it isn't the tests' to touch.
        using (var machine = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
        {
            machine.Open(OpenFlags.ReadOnly);
            if (machine.Certificates.Any(c => c.FriendlyName == AdminProtocol.CertificateName)) return;
        }
        Assert.Empty(Ours()); // it never goes to the user's own store, so nothing of theirs is touched
        try
        {
            using var one = ExtensionSigning.NewCertificate();
            using var two = ExtensionSigning.NewCertificate();
            Assert.Equal(AdminProtocol.Done, CertificateJob.Trust(Text(one), here));
            Assert.Equal([one.Thumbprint], Ours());
            Assert.Equal(AdminProtocol.Done, CertificateJob.Trust(Text(two), here));
            Assert.Equal([two.Thumbprint], Ours());

            foreach (var other in Others())
                using (other) Assert.Equal(AdminProtocol.Refused, CertificateJob.Trust(Text(other), here));
            Assert.NotEqual(AdminProtocol.Done, CertificateJob.Trust(Convert.ToBase64String(one.Export(X509ContentType.Pfx)), here)); // with a key
            Assert.Equal(AdminProtocol.Refused, CertificateJob.Trust("not Base64!", here));
            Assert.Equal(AdminProtocol.Refused, CertificateJob.Trust(null, here));
            Assert.Equal([two.Thumbprint], Ours());
        }
        finally { CertificateJob.Forget(here); }
        Assert.Empty(Ours());
    }

    /// <summary>Each like HDE's but for one thing.</summary>
    private static IEnumerable<X509Certificate2> Others()
    {
        static X509Certificate2 Make(string subject = AdminProtocol.CertificateSubject, bool authority = false, string[]? uses = null,
            X509KeyUsageFlags usage = X509KeyUsageFlags.DigitalSignature, bool limits = true)
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (limits) request.CertificateExtensions.Add(new X509BasicConstraintsExtension(authority, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
            var list = new OidCollection();
            foreach (var use in uses ?? [AdminProtocol.CodeSigning]) list.Add(new Oid(use));
            if (list.Count > 0) request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(list, false));
            return request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        }
        using (var good = Make()) Assert.True(CertificateJob.IsHdes(X509CertificateLoader.LoadCertificate(good.Export(X509ContentType.Cert))));
        yield return Make(subject: "CN=Microsoft Corporation");
        yield return Make(authority: true);
        yield return Make(limits: false);
        yield return Make(uses: []); // for anything
        yield return Make(uses: [AdminProtocol.CodeSigning, "1.3.6.1.5.5.7.3.1"]); // web sites too
        yield return Make(usage: X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign);
    }

    [Fact]
    public void Nothing_of_HDEs_own_runs_PowerShell_or_cmd_as_administrator()
    {
        foreach (var name in new[] { "ExtensionSigning.cs", "AdminHelper.cs", "AdminWindows.cs" })
        {
            var code = Source("src", "Core", "Huma.Core", name);
            Assert.DoesNotContain("powershell.exe", code);
            Assert.DoesNotContain("cmd.exe", code);
        }
        // Native code or nothing: .NET obeys variables that load a library into the program.
        Assert.Contains("$adminHelper -c Release -r win-x64 -p:PublishAot=true", Source("installer", "build.ps1"));
        Assert.DoesNotContain("PackageReference", Source("src", "Huma.AdminHelper", "Huma.AdminHelper.csproj"));
        Assert.Contains("**/Huma.AdminHelper.exe", Source(".signpath", "artifact-configuration.xml"));
    }

    /// <summary>
    /// Every program and library HDE builds is signed (SignPath fails a release whose files don't match), but
    /// Magic dungeons' launcher: only a pattern, every copy of it changed, which would break a signature.
    /// </summary>
    [Fact]
    public void SignPath_signs_every_program_and_library_of_HDEs_own()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Huma.sln"))) root = root.Parent;
        var signed = System.Text.RegularExpressions.Regex.Matches(Source(".signpath", "artifact-configuration.xml"), @"<include path=""\*\*/([^""]+)""")
            .Select(m => m.Groups[1].Value).ToHashSet();

        var built = new List<string>();
        foreach (var project in Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            var xml = System.Xml.Linq.XDocument.Load(project);
            string? Property(string name) => xml.Descendants(name).FirstOrDefault()?.Value;
            var name = Property("AssemblyName") ?? Path.GetFileNameWithoutExtension(project);
            if (name == "Launcher") continue;
            var library = Property("OutputType") is null or "Library";
            if (!library) built.Add(name + ".exe"); // the helpers are each one file
            if (library || name == "Huma") built.AddRange([name + ".dll", name + ".resources.dll"]);
        }
        Assert.Empty(built.Except(signed));
        Assert.DoesNotContain(signed, file => !built.Contains(file) && !file.EndsWith(".resources.dll")); // nothing named that isn't built
        Assert.DoesNotContain("Launcher.exe", signed);

        // What each file must say it is: HDE, its maker, the version and commit built (SignPath's metadata restrictions).
        var configuration = Source(".signpath", "artifact-configuration.xml");
        var props = System.Xml.Linq.XDocument.Parse(Source("Directory.Build.props"));
        string Set(string name) => props.Descendants(name).Single().Value;
        Assert.Contains($@"product-name=""{Set("Product")}"" company-name=""{Set("Company")}""", configuration);
        Assert.Contains(@"product-version=""${version}+${commit}"" file-version=""${version}.0""", configuration);
        foreach (var project in Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            var xml = System.Xml.Linq.XDocument.Load(project);
            Assert.Empty(xml.Descendants("Product").Concat(xml.Descendants("Company")));
        }
        var package = Source("installer", "Package.wxs");
        Assert.Contains($@"<Package Name=""{Set("Product")}""", package);
        Assert.Contains($@"Manufacturer=""{Set("Company")}""", package);
        Assert.Contains($@"subject=""{Set("Product")}"" author=""{Set("Company")}""", configuration);
        var workflow = Source(".github", "workflows", "release.yml");
        Assert.Contains("version: ${{ toJSON(needs.build.outputs.version) }}", workflow);
        Assert.Contains("commit: ${{ toJSON(github.sha) }}", workflow);
    }

    [Theory]
    [InlineData(1, true, "Run")] // UAC off: no ordinary rights to go back to
    [InlineData(3, false, "Run")]
    [InlineData(2, false, "StartAgain")]
    [InlineData(2, true, "Refuse")]
    [InlineData(2, null, "Refuse")]
    public void Run_as_administrator_it_starts_again_without(int elevationType, bool? shellElevated, string step) =>
        Assert.Equal(step, Unelevated.Decide(elevationType, shellElevated).ToString());

    [Fact]
    public void Started_again_it_gets_the_same_arguments()
    {
        string[] args = ["--setup", "", "two words", "a\"b", @"C:\dir\", @"x\\""y"];
        var split = Split(Unelevated.CommandLine(@"C:\Program Files\HUMA\Huma.exe", args));
        Assert.Equal([@"C:\Program Files\HUMA\Huma.exe", .. args], split);
    }

    private static string[] Split(string line)
    {
        var list = CommandLineToArgvW(line, out var count);
        try
        {
            return Enumerable.Range(0, count)
                .Select(i => System.Runtime.InteropServices.Marshal.PtrToStringUni(System.Runtime.InteropServices.Marshal.ReadIntPtr(list, i * IntPtr.Size))!).ToArray();
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(list); }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string line, out int count);

    // ------------------------------------------------------------ updates

    [Fact]
    public async Task A_release_without_a_checksum_isnt_installed()
    {
        // HDE's own text, whichever test runs first (otherwise the key itself comes back).
        Loc.AddStrings(new System.Resources.ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly));
        var told = await Updates.InstallAsync(new Updates.Release(new Version(99, 0, 0), "", "", "https://127.0.0.1:1/x.msi", null));
        // Other tests switch the language for a moment: the refusal in either one.
        var host = new System.Resources.ResourceManager("Huma.Resources.Strings", typeof(HostSettings).Assembly);
        Assert.Contains(told, Loc.Languages.Select(l => host.GetString("HumaUpdateUnchecked", new System.Globalization.CultureInfo(l.Code))));
    }

    [Fact]
    public void A_checked_installer_cant_be_changed_and_a_wrong_one_is_refused()
    {
        var folder = NewFolder();
        var file = Path.Combine(folder, "x.msi");
        File.WriteAllText(file, "installer");
        var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        try
        {
            Assert.Null(Updates.OpenChecked(file, new string('0', 64), null));
            Assert.Null(Updates.OpenChecked(file, sha, "CN=Someone")); // not signed, and this HDE is
            using (var held = Updates.OpenChecked(file, sha, null))
            {
                Assert.NotNull(held);
                Assert.Throws<IOException>(() => File.WriteAllText(file, "other"));
                Assert.Throws<IOException>(() => File.Delete(file));
                Assert.Throws<IOException>(() => File.Move(file, file + ".old"));
                Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
                Assert.Equal("installer", File.ReadAllText(file)); // the installer can read it
            }
        }
        finally { HumaPaths.DeleteFolder(folder); }
    }

    [Fact]
    public void A_signed_HDE_takes_only_HDEs_own_installer()
    {
        // The installer's own identity, as Package.wxs gives it.
        var package = Source("installer", "Package.wxs");
        Assert.Contains($@"UpgradeCode=""{Updates.UpgradeCode}""", package);
        Assert.Contains($@"Manufacturer=""{Updates.Manufacturer}""", package);

        var folder = NewFolder();
        try
        {
            string hdes = Path.Combine(folder, "hde.msi"), others = Path.Combine(folder, "other.msi"), plain = Path.Combine(folder, "plain.msi");
            Installer(hdes, Updates.UpgradeCode.ToLowerInvariant(), Updates.Manufacturer);
            Installer(others, "{00000000-1111-2222-3333-444444444444}", Updates.Manufacturer);
            File.WriteAllText(plain, "not an installer");
            Assert.True(Updates.IsHdes(hdes));
            Assert.False(Updates.IsHdes(others)); // signed by the same foundation, say, but someone else's
            Assert.False(Updates.IsHdes(plain));
            Assert.Equal(Updates.Manufacturer, Signature.InstallerProperty(hdes, "Manufacturer"));
            Assert.Null(Signature.InstallerProperty(hdes, "ProductName"));
            Assert.Throws<ArgumentException>(() => Signature.InstallerProperty(hdes, "x' OR '1'='1"));
        }
        finally { HumaPaths.DeleteFolder(folder); }
    }

    /// <summary>A Windows Installer database with only a Property table.</summary>
    private static void Installer(string path, string upgradeCode, string manufacturer)
    {
        Assert.Equal(0u, MsiOpenDatabaseW(path, 3 /* MSIDBOPEN_CREATE */, out var database));
        try
        {
            foreach (var query in new[]
            {
                "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) NOT NULL LOCALIZABLE PRIMARY KEY `Property`)",
                $"INSERT INTO `Property` (`Property`, `Value`) VALUES ('UpgradeCode', '{upgradeCode}')",
                $"INSERT INTO `Property` (`Property`, `Value`) VALUES ('Manufacturer', '{manufacturer}')",
            })
            {
                Assert.Equal(0u, MsiDatabaseOpenViewW(database, query, out var view));
                Assert.Equal(0u, MsiViewExecute(view, 0));
                MsiCloseHandle(view);
            }
            Assert.Equal(0u, MsiDatabaseCommit(database));
        }
        finally { MsiCloseHandle(database); }
    }

    [System.Runtime.InteropServices.DllImport("msi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern uint MsiOpenDatabaseW(string path, nint persist, out nint database);
    [System.Runtime.InteropServices.DllImport("msi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern uint MsiDatabaseOpenViewW(nint database, string query, out nint view);
    [System.Runtime.InteropServices.DllImport("msi.dll")] private static extern uint MsiViewExecute(nint view, nint record);
    [System.Runtime.InteropServices.DllImport("msi.dll")] private static extern uint MsiDatabaseCommit(nint database);
    [System.Runtime.InteropServices.DllImport("msi.dll")] private static extern uint MsiCloseHandle(nint handle);

    [Fact]
    public void Who_signed_a_file_is_told_only_while_it_is_as_signed()
    {
        var runtime = Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "coreclr.dll");
        var signer = Signature.SignerOf(runtime);
        Assert.Contains("Microsoft", signer);
        var folder = NewFolder();
        try
        {
            var copy = Path.Combine(folder, "copy.dll");
            var bytes = File.ReadAllBytes(runtime);
            File.WriteAllBytes(copy, bytes);
            Assert.Equal(signer, Signature.SignerOf(copy));
            bytes[bytes.Length / 2] ^= 1;
            File.WriteAllBytes(copy, bytes);
            Assert.Null(Signature.SignerOf(copy));
            File.WriteAllText(copy, "not a program");
            Assert.Null(Signature.SignerOf(copy));
        }
        finally { HumaPaths.DeleteFolder(folder); }
    }

    // ------------------------------------------------------------ calendars made to hang

    private static (List<CalendarOccurrence> Found, TimeSpan Taken) Work(string events)
    {
        var watch = Stopwatch.StartNew();
        var from = new DateTime(2026, 12, 1);
        var found = CalendarFeed.Between(CalendarFeed.Parse("BEGIN:VCALENDAR\r\n" + events + "END:VCALENDAR\r\n"), from, from.AddDays(14));
        return (found, watch.Elapsed);
    }

    private static string Event(string lines) => "BEGIN:VEVENT\r\nSUMMARY:x\r\n" + lines + "\r\nEND:VEVENT\r\n";

    [Theory]
    [InlineData("DTSTART:20260101T090000\r\nRRULE:FREQ=DAILY;INTERVAL=2000000000")]
    [InlineData("DTSTART:20260101T090000\r\nRRULE:FREQ=WEEKLY;BYDAY=MO;INTERVAL=2000000000")]
    [InlineData("DTSTART:20260101T090000\r\nRRULE:FREQ=MONTHLY;INTERVAL=2000000000")]
    [InlineData("DTSTART:20260101T090000\r\nRRULE:FREQ=YEARLY;INTERVAL=2000000000")]
    [InlineData("DTSTART:00010101T000000\r\nRRULE:FREQ=WEEKLY;BYDAY=MO;COUNT=3")]
    [InlineData("DTSTART;VALUE=DATE:99991231\r\nRRULE:FREQ=DAILY;UNTIL=99991231")]
    [InlineData("DTSTART:20260101T090000\r\nDURATION:P99999999999999999999W")]
    [InlineData("DTSTART:20260101T090000\r\nDURATION:P9999999W")]
    [InlineData("DTSTART:20260229T090000\r\nRRULE:FREQ=MONTHLY;BYMONTHDAY=31;INTERVAL=12")]
    public void Absurd_dates_dont_break_the_rest_of_the_calendar(string lines)
    {
        var (found, taken) = Work(Event(lines) + "BEGIN:VEVENT\r\nSUMMARY:Real\r\nDTSTART:20261202T100000\r\nEND:VEVENT\r\n");
        Assert.Contains(found, o => o.Title == "Real");
        Assert.True(taken < TimeSpan.FromSeconds(2), taken.ToString());
    }

    [Fact]
    public void Old_and_many_repeating_events_take_no_time()
    {
        var (found, taken) = Work(string.Concat(Enumerable.Repeat(Event("DTSTART:19000101T090000\r\nRRULE:FREQ=DAILY"), 1000)));
        Assert.Equal(14_000, found.Count);
        Assert.True(taken < TimeSpan.FromSeconds(2), taken.ToString());

        var days = string.Join(",", Enumerable.Range(0, 20_000).Select(i => "MO"));
        (found, taken) = Work(Event("DTSTART:19000101T090000\r\nRRULE:FREQ=WEEKLY;BYDAY=" + days));
        Assert.Equal(2, found.Count);
        Assert.True(taken < TimeSpan.FromSeconds(2), taken.ToString());
    }

    [Fact]
    public void A_calendar_made_to_take_forever_is_given_up_on()
    {
        var (_, taken) = Work(string.Concat(Enumerable.Repeat(Event("DTSTART:19800101T090000\r\nRRULE:FREQ=DAILY;COUNT=2000000"), 20_000)));
        Assert.True(taken < TimeSpan.FromSeconds(10), taken.ToString());
    }

    /// <summary>A count makes it go through every time from the first: the jump must land on the same ones.</summary>
    [Theory]
    [InlineData("FREQ=DAILY")]
    [InlineData("FREQ=DAILY;INTERVAL=3")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE")]
    [InlineData("FREQ=WEEKLY;INTERVAL=3")]
    [InlineData("FREQ=MONTHLY;BYDAY=2TU")]
    [InlineData("FREQ=MONTHLY;INTERVAL=5;BYMONTHDAY=-1,1,12")]
    [InlineData("FREQ=YEARLY;INTERVAL=2")]
    public void Jumping_ahead_lands_on_the_same_days(string rule)
    {
        foreach (var start in new[] { "20240101", "20231212", "19990531", "20161205", "20260228" })
        {
            string Days(string more) => string.Join(" ", Work(Event("DTSTART:" + start + "T090000\r\nRRULE:" + rule + more)).Found.Select(o => o.Start.ToString("yyyy-MM-dd")));
            Assert.Equal(Days(";COUNT=19999"), Days(""));
        }
    }

    [Fact]
    public void An_event_that_began_long_ago_and_is_still_on_shows() =>
        Assert.Single(Work(Event("DTSTART:20261001T090000\r\nDTEND:20261215T090000\r\nRRULE:FREQ=YEARLY")).Found);

    [Theory]
    [InlineData("http://example.com/secret.ics", true)]
    [InlineData("https://example.com/secret.ics", false)]
    [InlineData("webcal://example.com/secret.ics", false)]
    [InlineData("http://localhost:8080/mine.ics", false)]
    [InlineData(@"C:\calendars\mine.ics", false)]
    public void Addresses_anyone_on_the_way_can_read_are_told_apart(string address, bool plain) => Assert.Equal(plain, CalendarFeed.Plain(address));

    // ------------------------------------------------------------ building and installing

    private static string Source(params string[] path)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Huma.sln"))) root = root.Parent;
        return File.ReadAllText(Path.Combine([root.FullName, .. path]));
    }

    [Fact]
    public void Actions_are_named_by_commit_and_only_the_release_job_can_write()
    {
        var workflow = Source(".github", "workflows", "release.yml");
        var uses = workflow.Split('\n').Where(l => l.Contains("uses:")).ToList();
        Assert.NotEmpty(uses);
        Assert.All(uses, l => Assert.Matches("@[0-9a-f]{40} # v", l));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(workflow, @":\s*write\b"));
    }

    [Fact]
    public void Only_the_sign_job_has_the_signing_token_and_it_runs_none_of_the_code()
    {
        var workflow = Source(".github", "workflows", "release.yml").Replace("\r\n", "\n");
        var jobs = System.Text.RegularExpressions.Regex.Split(workflow[workflow.IndexOf("\njobs:\n")..], @"\n(?=  [a-z]+:\n)")
            .Skip(1).ToDictionary(j => j.TrimStart()[..j.TrimStart().IndexOf(':')]);
        Assert.Equal(["build", "sign", "release"], jobs.Keys);
        Assert.All(jobs, j => Assert.Equal(j.Key == "sign", j.Value.Contains("secrets.")));
        Assert.DoesNotContain("checkout", jobs["sign"]);
        Assert.DoesNotContain("run: ./", jobs["sign"]);
        Assert.DoesNotContain("dotnet", jobs["sign"]);
    }

    [Fact]
    public void The_installers_folder_cant_be_chosen()
    {
        var installer = Source("installer", "Package.wxs");
        Assert.DoesNotContain("INSTALLFOLDER", installer); // all capitals: anyone could set it
        Assert.DoesNotContain("WixUI_InstallDir", installer);
    }
}
