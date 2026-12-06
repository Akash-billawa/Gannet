using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security;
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

    public static Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> CreateValidatedConnectCallback(
        UrlGuard urlGuard, UrlValidationContext context)
        => (connectContext, ct) => ConnectAsync(connectContext, ct, urlGuard, context);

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

        return await ConnectFirstSuccessAsync(validated, async (address, token) =>
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(address, endpoint.Port, token).ConfigureAwait(false);
                return (Stream)new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }, ct).ConfigureAwait(false);
    }

    internal static async ValueTask<Stream> ConnectFirstSuccessAsync(
        IReadOnlyList<IPAddress> addresses,
        Func<IPAddress, CancellationToken, ValueTask<Stream>> connect,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        ArgumentNullException.ThrowIfNull(connect);
        if (addresses.Count == 0)
            throw new SocketException((int)SocketError.HostNotFound);

        ct.ThrowIfCancellationRequested();

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<Task<Stream>>(addresses.Count);
        foreach (var address in addresses)
        {
            pending.Add(AttemptAsync(connect, address, linkedCts.Token));
        }

        Exception? lastException = null;
        while (pending.Count > 0)
        {
            var completed = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(completed);

            if (completed.IsCompletedSuccessfully)
            {
                linkedCts.Cancel();
                foreach (var loser in pending)
                {
                    ObserveAndDisposeLoser(loser);
                }
                return await completed.ConfigureAwait(false);
            }

            if (completed.IsCanceled)
            {
                if (ct.IsCancellationRequested)
                {
                    foreach (var loser in pending)
                    {
                        ObserveAndDisposeLoser(loser);
                    }
                    ct.ThrowIfCancellationRequested();
                }

                lastException = new OperationCanceledException();
                continue;
            }

            if (completed.Exception is not null)
            {
                lastException = completed.Exception.InnerException ?? completed.Exception;
            }
        }

        ct.ThrowIfCancellationRequested();
        if (lastException is not null)
        {
            ExceptionDispatchInfo.Capture(lastException).Throw();
        }
        throw new SocketException((int)SocketError.HostNotFound);
    }

    private static async Task<Stream> AttemptAsync(
        Func<IPAddress, CancellationToken, ValueTask<Stream>> connect,
        IPAddress address,
        CancellationToken ct) =>
        await connect(address, ct).ConfigureAwait(false);

    private static void ObserveAndDisposeLoser(Task<Stream> loser)
    {
        _ = loser.ContinueWith(
            static t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    t.Result?.Dispose();
                }
                else
                {
                    _ = t.Exception;
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
