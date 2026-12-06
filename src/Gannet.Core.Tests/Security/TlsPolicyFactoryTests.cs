using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class TlsPolicyFactoryTests
{
    [Fact]
    public void HardenedHandler_HasStrictTlsSettings()
    {
        using var handler = TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
            new UrlValidationContext(UrlSourceKind.UserTypedDirect));
        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, handler.SslOptions.EnabledSslProtocols);
        Assert.Equal(X509RevocationMode.Online, handler.SslOptions.CertificateRevocationCheckMode);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Equal(64, handler.MaxResponseHeadersLength);
        Assert.Null(handler.SslOptions.RemoteCertificateValidationCallback);
    }

    [Fact]
    public void ConnectCallbackGuard_RejectsLoopbackUnderServerRedirect()
    {
        var guard = new UrlGuard();
        Assert.False(guard.ValidateResolvedAddress(IPAddress.Loopback,
            new UrlValidationContext(UrlSourceKind.ServerRedirect)));
        Assert.False(guard.ValidateResolvedAddress(IPAddress.IPv6Loopback,
            new UrlValidationContext(UrlSourceKind.BrowserCaptured)));
    }

    [Fact]
    public async Task SelfSignedTlsServer_IsRejected()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsServerAsync(certificate, false, SslProtocols.Tls12 | SslProtocols.Tls13, false);
            }
            catch { }
        });

        try
        {
            using var handler = TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
                new UrlValidationContext(UrlSourceKind.UserTypedDirect));
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => http.GetAsync($"https://localhost:{port}/"));
            Assert.True(ex is HttpRequestException or AuthenticationException, $"Unexpected exception: {ex.GetType()}");
        }
        finally
        {
            listener.Stop();
            await server;
        }
    }

    [Fact]
    public async Task FirstAddressFails_SecondSucceeds_ReturnsSecondStream()
    {
        var first = IPAddress.Parse("10.0.0.1");
        var addresses = new[] { first, IPAddress.Loopback };
        var attempted = new List<IPAddress>();

        using var stream = await TlsPolicyFactory.ConnectFirstSuccessAsync(
            addresses,
            (address, _) =>
            {
                lock (attempted)
                {
                    attempted.Add(address);
                }

                if (!address.Equals(IPAddress.Loopback))
                    throw new SocketException((int)SocketError.HostUnreachable);

                return new ValueTask<Stream>(new MemoryStream(new byte[] { 1, 2, 3 }));
            },
            CancellationToken.None);

        byte[] bytes;
        if (stream is MemoryStream ms)
        {
            bytes = ms.ToArray();
        }
        else
        {
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            bytes = copy.ToArray();
        }

        Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
        Assert.Equal(2, attempted.Count);
        Assert.Contains(first, attempted);
        Assert.Contains(IPAddress.Loopback, attempted);
    }

    [Fact]
    public async Task AllFail_ThrowsSocketException()
    {
        var addresses = new[] { IPAddress.Parse("10.0.0.1"), IPAddress.Parse("10.0.0.2") };

        await Assert.ThrowsAnyAsync<SocketException>(async () =>
            await TlsPolicyFactory.ConnectFirstSuccessAsync(
                addresses,
                (_, _) => throw new SocketException((int)SocketError.HostUnreachable),
                CancellationToken.None));
    }

    [Fact]
    public async Task EmptyAddresses_Throws()
    {
        await Assert.ThrowsAnyAsync<SocketException>(async () =>
            await TlsPolicyFactory.ConnectFirstSuccessAsync(
                Array.Empty<IPAddress>(),
                (_, _) => new ValueTask<Stream>(new MemoryStream()),
                CancellationToken.None));
    }
}
