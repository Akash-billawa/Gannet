using System.Net;

namespace Gannet.Core.Engine;

/// <summary>
/// Shared HTTP protocol defaults for every production client. HTTP/2 is
/// preferred so concurrent range requests can multiplex over one connection,
/// but negotiation falls back to HTTP/1.1 for origins, proxies, and plain-HTTP
/// servers that do not offer h2. Range and Content-Range semantics are the
/// same on both versions, so the downloader does not branch on protocol version.
/// </summary>
public static class HttpProtocol
{
    /// <summary>Prefers h2 and keeps HTTP/1.1 as the fallback for older peers.</summary>
    public static HttpClient Configure(HttpClient client)
    {
        client.DefaultRequestVersion = HttpVersion.Version20;
        client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        return client;
    }

    /// <summary>
    /// Allows a second h2 connection when a server's advertised stream limit is
    /// lower than the number of segmented range requests in flight.
    /// </summary>
    public static SocketsHttpHandler Configure(SocketsHttpHandler handler)
    {
        handler.EnableMultipleHttp2Connections = true;
        handler.MaxConnectionsPerServer = int.MaxValue;
        return handler;
    }
}
