using System.Net;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>
/// One HttpClient for every HTTP download, rebuilt only when the proxy or
/// user agent changes. No automatic decompression: byte ranges are ranges of
/// what is on the wire, and a gzip'd body would make them meaningless.
/// </summary>
public sealed class HttpClientFactory : IDisposable
{
    private HttpClient? _client;
    private string _key = string.Empty;
    private readonly object _gate = new();

    public HttpClient Get(Settings settings)
    {
        var key = settings.Proxy + "|" + settings.UserAgent;
        lock (_gate)
        {
            if (_client is not null && key == _key) return _client;
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.None,
                MaxConnectionsPerServer = 64,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectTimeout = TimeSpan.FromSeconds(20),
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 20,
            };
            if (!string.IsNullOrWhiteSpace(settings.Proxy) && Uri.TryCreate(settings.Proxy.Trim(), UriKind.Absolute, out var proxy))
            {
                handler.Proxy = new WebProxy(proxy);
                handler.UseProxy = true;
            }
            var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.TryParseAdd(settings.UserAgent);
            // The old client may still be serving a running download; it is
            // left to the GC rather than disposed out from under it.
            _client = client;
            _key = key;
            return client;
        }
    }

    public void Dispose() => _client?.Dispose();
}
