using System.IO;
using System.Net;
using System.Net.Http;

namespace Huma.Core;

/// <summary>What HDE goes on the network for. There is nothing else: see <see cref="NetworkAccess"/>.</summary>
public enum NetworkUse
{
    /// <summary>The newest release on GitHub, and its installer when the user asks to install it.</summary>
    Updates,
    /// <summary>The European Central Bank's daily rates, when a currency conversion is typed.</summary>
    CurrencyRates,
    /// <summary>Open-Meteo, for the place given to a weather widget.</summary>
    Weather,
    /// <summary>The calendar address the user gave a calendar widget.</summary>
    Calendar,
}

/// <summary>
/// HDE's only way out to the network. Each use has the few computers it may ask, checked before every
/// request and again on every redirect; requests carry no cookies, sign-ins or tracing headers.
/// <see cref="Lock"/> shuts the ways that aren't this one, for the whole process: WPF fetches whatever
/// address it finds where a picture, a font or a colour is expected, and a file somebody else made
/// (a theme, a notification) could hold one. A test keeps every other source away from the network.
/// </summary>
public static class NetworkAccess
{
    private const int MostRedirects = 5;
    private static readonly object Gate = new();
    private static IWebProxy? _systemProxy; // Windows' own proxy settings, once Lock has put Shut in their place

    /// <summary>Only <see cref="Client"/> gets out from now on. Called before anything else runs; calling it again does nothing.</summary>
    public static void Lock()
    {
        lock (Gate)
        {
            if (_systemProxy is not null) return;
            _systemProxy = HttpClient.DefaultProxy;
            HttpClient.DefaultProxy = new Shut();
            foreach (var scheme in new[] { "http://", "https://", "ftp://" }) WebRequest.RegisterPrefix(scheme, new Refuse());
        }
    }

    /// <summary>A client for one use, which can't ask any other computer than that use's.</summary>
    public static HttpClient Client(NetworkUse use, TimeSpan timeout, long mostBytes = 1 << 20)
    {
        IWebProxy proxy;
        lock (Gate) proxy = _systemProxy ?? HttpClient.DefaultProxy;
        var inner = new SocketsHttpHandler
        {
            Proxy = proxy,
            AllowAutoRedirect = false, // Guard follows them, looking at each
            UseCookies = false,
            ActivityHeadersPropagator = null,
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20), // asked every half hour at most: no connection kept
        };
        var http = new HttpClient(new Guard(use, inner)) { Timeout = timeout, MaxResponseContentBufferSize = mostBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HDE");
        return http;
    }

    /// <summary>Whether <paramref name="use"/> may ask <paramref name="address"/>; <paramref name="from"/>: the address that redirected there.</summary>
    internal static bool Allowed(NetworkUse use, Uri address, Uri? from = null)
    {
        if (!address.IsAbsoluteUri || address.UserInfo.Length > 0) return false;
        var host = address.IdnHost;
        if (use == NetworkUse.Calendar)
        {
            // Any computer, since the user chose it; but being sent on never loses the encryption, or leads into this PC.
            if (address.Scheme is not ("https" or "http")) return false;
            return from is null || ((address.Scheme == "https" || from.Scheme == "http") && (!address.IsLoopback || from.IsLoopback));
        }
        if (address.Scheme != "https" || !address.IsDefaultPort) return false;
        return use switch
        {
            NetworkUse.Updates => Is("api.github.com") || Is("github.com") || (from is not null && host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)),
            NetworkUse.CurrencyRates => Is("www.ecb.europa.eu"),
            NetworkUse.Weather => Is("api.open-meteo.com") || Is("geocoding-api.open-meteo.com"),
            _ => false,
        };

        bool Is(string name) => host.Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Looks at every request before it leaves, and follows redirects itself.</summary>
    internal sealed class Guard(NetworkUse use, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancel) => throw new NotSupportedException();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            // Nothing is ever sent but the question itself.
            if (request.Method != HttpMethod.Get || request.Content is not null) throw new HttpRequestException("HDE only asks; it sends nothing");
            var address = request.RequestUri ?? throw new HttpRequestException("No address");
            Uri? from = null;
            for (var hop = 0; ; hop++)
            {
                if (!Allowed(use, address, from)) throw new HttpRequestException($"HDE doesn't connect to {address.IdnHost} for this"); // the host only: the rest may be the user's secret
                using var next = new HttpRequestMessage(HttpMethod.Get, address);
                foreach (var header in request.Headers) next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                var response = await base.SendAsync(next, cancel).ConfigureAwait(false);
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } location) return response;
                response.Dispose();
                if (hop == MostRedirects) throw new HttpRequestException("Sent on too many times");
                (from, address) = (address, new Uri(address, location));
            }
        }
    }

    /// <summary>Every other HTTP client's "proxy": one there's no way to reach, so nothing is even looked up.</summary>
    private sealed class Shut : IWebProxy
    {
        private static readonly Uri Nowhere = new("shut://hde");
        public ICredentials? Credentials { get; set; }
        public Uri GetProxy(Uri destination) => Nowhere;
        public bool IsBypassed(Uri host) => false;
    }

    /// <summary>What WPF asks for a web address with: refused before a request exists.</summary>
    private sealed class Refuse : IWebRequestCreate
    {
        public WebRequest Create(Uri uri) => throw new IOException("HDE doesn't load anything from the network here");
    }
}
