using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using NetworkAccess = Huma.Core.NetworkAccess;

namespace Huma.Tests;

/// <summary>HDE goes on the network for a few named things, through one door, and nothing else can.</summary>
public class NetworkTests
{
    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Huma.sln"))) root = root.Parent;
        Assert.NotNull(root);
        return root!.FullName;
    }

    private static IEnumerable<string> Sources(string pattern) => Directory.EnumerateFiles(Path.Combine(Root(), "src"), pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"));

    [Theory]
    [InlineData(NetworkUse.Updates, "https://api.github.com/repos/x", null, true)]
    [InlineData(NetworkUse.Updates, "https://release-assets.githubusercontent.com/x", "https://github.com/x", true)]
    [InlineData(NetworkUse.Updates, "https://release-assets.githubusercontent.com/x", null, false)] // only sent there by GitHub
    [InlineData(NetworkUse.Updates, "https://evilgithubusercontent.com/x", "https://github.com/x", false)]
    [InlineData(NetworkUse.Updates, "http://api.github.com/repos/x", null, false)]
    [InlineData(NetworkUse.Updates, "https://api.github.com:8443/x", null, false)]
    [InlineData(NetworkUse.Updates, "https://api.github.com@evil.example/x", null, false)]
    [InlineData(NetworkUse.Updates, "https://api.github.com.evil.example/x", null, false)]
    [InlineData(NetworkUse.Updates, "https://www.ecb.europa.eu/x", null, false)] // another use's
    [InlineData(NetworkUse.CurrencyRates, "https://www.ecb.europa.eu/x", null, true)]
    [InlineData(NetworkUse.CurrencyRates, "https://example.com/", "https://www.ecb.europa.eu/x", false)]
    [InlineData(NetworkUse.Weather, "https://api.open-meteo.com/v1/forecast", null, true)]
    [InlineData(NetworkUse.Weather, "https://geocoding-api.open-meteo.com/v1/search", null, true)]
    [InlineData(NetworkUse.Weather, "https://open-meteo.com.example/", null, false)]
    [InlineData(NetworkUse.Calendar, "https://calendar.example/me.ics", null, true)]
    [InlineData(NetworkUse.Calendar, "http://calendar.example/me.ics", "https://calendar.example/me.ics", false)] // not back to plain http
    [InlineData(NetworkUse.Calendar, "http://127.0.0.1:631/", "http://calendar.example/me.ics", false)] // nor into this PC
    [InlineData(NetworkUse.Calendar, "ftp://calendar.example/me.ics", null, false)]
    [InlineData(NetworkUse.Calendar, "file:///C:/me.ics", null, false)]
    public void Each_use_asks_its_own_computers_only(NetworkUse use, string address, string? from, bool allowed) =>
        Assert.Equal(allowed, NetworkAccess.Allowed(use, new Uri(address), from is null ? null : new Uri(from)));

    private sealed class Answers(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request.RequestUri!.Host);
            return Task.FromResult(answer(request.RequestUri));
        }
    }

    private static HttpResponseMessage To(string address) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(address) } };

    [Fact]
    public async Task Redirects_are_followed_only_where_the_use_may_go()
    {
        var download = new Answers(u => u.Host == "github.com" ? To("https://release-assets.githubusercontent.com/a.msi") : new(HttpStatusCode.OK) { Content = new StringContent("msi") });
        using (var http = new HttpClient(new NetworkAccess.Guard(NetworkUse.Updates, download))) Assert.Equal("msi", await http.GetStringAsync("https://github.com/a.msi"));
        Assert.Equal(["github.com", "release-assets.githubusercontent.com"], download.Asked);

        var away = new Answers(_ => To("https://evil.example/"));
        using (var http = new HttpClient(new NetworkAccess.Guard(NetworkUse.CurrencyRates, away)))
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("https://www.ecb.europa.eu/x"));
        Assert.Equal(["www.ecb.europa.eu"], away.Asked); // the other one never heard of it

        var circle = new Answers(u => To(u.AbsoluteUri));
        using (var http = new HttpClient(new NetworkAccess.Guard(NetworkUse.Weather, circle)))
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("https://api.open-meteo.com/"));
        Assert.Equal(6, circle.Asked.Count);
    }

    [Fact]
    public async Task Nothing_is_sent_but_the_question()
    {
        var answers = new Answers(_ => new(HttpStatusCode.OK));
        using var http = new HttpClient(new NetworkAccess.Guard(NetworkUse.Updates, answers));
        await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync("https://api.github.com/x", new StringContent("data")));
        Assert.Empty(answers.Asked);
    }

    [Fact]
    public void Once_locked_nothing_else_in_the_process_gets_out()
    {
        NetworkAccess.Lock();
        NetworkAccess.Lock(); // again: nothing happens
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var heard = 0;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await server.AcceptTcpClientAsync();
                Interlocked.Increment(ref heard);
            }
        });
        var at = $"127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/x";
        var thread = new Thread(() =>
        {
            Try(() => new HttpClient { Timeout = TimeSpan.FromSeconds(3) }.GetStringAsync("http://" + at).GetAwaiter().GetResult());
            Try(() => new HttpClient { Timeout = TimeSpan.FromSeconds(3) }.GetStringAsync("https://" + at).GetAwaiter().GetResult());
            foreach (var scheme in new[] { "http://", "https://", "ftp://" })
            {
                // Where WPF takes an address: a picture, a frame, a dictionary, a colour's profile, a font.
                Try(() => { var picture = new BitmapImage(new Uri(scheme + at)); GC.KeepAlive(picture.PixelWidth); });
                Try(() => BitmapFrame.Create(new Uri(scheme + at)));
                Try(() => new ResourceDictionary { Source = new Uri(scheme + at) });
                Try(() => ColorConverter.ConvertFromString($"ContextColor {scheme}{at} 1,1,1,1"));
                Try(() => new Typeface(new FontFamily(new Uri(scheme + at), "./#Any"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out _));
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        Thread.Sleep(200); // WPF fetches pictures on a thread of its own
        Assert.Equal(0, heard);

        static void Try(Action get)
        {
            try { get(); }
            catch (Exception) { /* refused: that's the point */ }
        }
    }

    [Fact]
    public void Only_one_source_can_reach_the_network()
    {
        var ways = new Regex(@"\b(new\s+(HttpClient|SocketsHttpHandler|HttpClientHandler|WinHttpHandler|ClientWebSocket|TcpClient|UdpClient|Socket|Ping|SmtpClient|WebClient)\b|WebRequest\.Create|Dns\.(Get|Resolve)|Windows\.Web\b|Windows\.Networking\.(Sockets|BackgroundTransfer)|WebView2?\b|WebBrowser\b|TelemetryClient|ILoggerFactory)|DllImport\(""(winhttp|wininet|urlmon|ws2_32|dnsapi)|LibraryImport\(""(winhttp|wininet|urlmon|ws2_32|dnsapi)", RegexOptions.IgnoreCase);
        const string asks = "[DllImport(\"wininet.dll\")] private static extern bool InternetGetConnectedState"; // whether there is a connection: Windows knows, nothing is sent
        var found = Sources("*.cs").Where(f => Path.GetFileName(f) != "NetworkAccess.cs" && ways.IsMatch(File.ReadAllText(f).Replace(asks, ""))).Select(Path.GetFileName).ToList();
        Assert.Empty(found);
        Assert.Contains("NetworkAccess.Lock();", File.ReadAllText(Path.Combine(Root(), "src", "Huma", "Program.cs")));
    }

    [Fact]
    public void Nothing_collects_usage_data()
    {
        // The packages shipped, all known: none of them telemetry. A new one has to be looked at and added here.
        var known = new[] { "Microsoft.CommandPalette.Extensions", "Microsoft.Windows.CsWinRT", "Shmuelie.WinRTServer", "System.Data.OleDb" };
        foreach (var project in Sources("*.csproj"))
            foreach (var package in XDocument.Load(project).Descendants("PackageReference"))
                Assert.Contains((string?)package.Attribute("Include") ?? "", known);
        // The framework's own usage events are off in every program.
        foreach (var program in Sources("*.csproj").Where(p => File.ReadAllText(p).Contains("Exe</OutputType>")))
            Assert.Contains("<EventSourceSupport>false</EventSourceSupport>", File.ReadAllText(program));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/icon.png")]
    [InlineData(@"\\server\share\icon.png")]
    [InlineData("//server/share/icon.png")]
    [InlineData("file://server/share/icon.png")]
    [InlineData(@"\\?\C:\Windows\explorer.exe")]
    [InlineData(@"\??\UNC\server\share\icon.png")]
    [InlineData(@"\??\C:\Windows\explorer.exe")]
    [InlineData("icon.png")]
    public void Files_others_name_are_only_looked_for_on_this_pc(string? path) => Assert.Null(LocalFile.Find(path));

    [Fact]
    public void Media_that_would_go_online_is_not_played()
    {
        static byte[] Text(string s) => System.Text.Encoding.UTF8.GetBytes(s);
        Assert.True(LocalFile.MediaGoesOnline(Text("<asx version=\"3\"><entry><ref href=\"http://example.com/a\"/></entry></asx>")));
        Assert.True(LocalFile.MediaGoesOnline(Text("#EXTM3U\r\nhttp://example.com/a.mp3\r\n")));
        Assert.True(LocalFile.MediaGoesOnline(System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("<asx>")).ToArray()));
        Assert.True(LocalFile.MediaGoesOnline([0x30, 0x26, 0xB2, 0x75, 0, 0, .. new Guid("298AE614-2622-4C17-B935-DAE07EE9289C").ToByteArray()]));
        Assert.False(LocalFile.MediaGoesOnline([0, 0, 0, 0x18, .. Text("ftypmp42")]));
        Assert.False(LocalFile.MediaGoesOnline([.. Text("ID3"), 3, 0, 0]));
        Assert.False(LocalFile.MediaGoesOnline([0xFF, 0xFB, 0x90, 0x64, 0, 0]));
        Assert.False(LocalFile.MediaGoesOnline([.. Text("RIFF"), 0x24, 0x08, 0, 0, .. Text("WAVEfmt ")]));
        Assert.False(LocalFile.MediaGoesOnline(default(ReadOnlySpan<byte>)));
    }
}
