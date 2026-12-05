using System.Net;
using System.Net.Security;
using System.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.3 hardened HTTP handler factory (REQ-SEC-001, THR-004). TLS 1.2+,
/// strict OS chain validation, no auto-redirect, no handler-level cookies, and
/// a ConnectCallback that validates every DNS answer before opening a socket.
/// </summary>
public static class TlsPolicyFactory
{
    public static SocketsHttpHandler CreateHardenedHandler(
        UrlGuard urlGuard,
        UrlValidationContext context,
        IWebProxy? proxy = null,
        ResourceLimitsPolicy? limits = null)
    {
        ArgumentNullException.ThrowIfNull(urlGuard);
        var effective = limits ?? ResourceLimitsPolicy.Default;

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            MaxResponseHeadersLength = Math.Max(1, effective.MaxHttpResponseHeadersBytes / 1024),
            Proxy = proxy,
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.Online
            }
        };

        // No RemoteCertificateValidationCallback is ever attached: SslPolicyErrors.None is mandatory.
        if (proxy is null)
        {
            handler.ConnectCallback = (connectContext, ct) => ConnectAsync(connectContext, ct, urlGuard, context);
        }
        return handler;
    }

    private static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext connectContext,
        CancellationToken ct,
        UrlGuard urlGuard,
        UrlValidationContext context)
    {
        var endpoint = connectContext.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct).ConfigureAwait(false);
        var validated = new List<IPAddress>(addresses.Length);
        foreach (var address in addresses)
        {
            var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            if (!urlGuard.ValidateResolvedAddress(normalized, context))
                throw new SecurityException($"DNS answer {normalized} rejected by SSRF guard.");
            validated.Add(normalized);
        }
        if (validated.Count == 0) throw new SecurityException("No DNS answers were available.");

        var socket = new Socket(validated[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(validated[0], endpoint.Port, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
